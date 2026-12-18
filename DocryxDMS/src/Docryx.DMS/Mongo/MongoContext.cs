using Docryx.DMS.Model;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;
using MongoDB.Driver.GridFS;

namespace Docryx.DMS.Mongo;

/// <summary>
/// Owns the MongoDB collections used by DocryxDMS and their class maps and indexes.
/// </summary>
public sealed class MongoContext
{
    private static readonly Lock MapGate = new();
    private static bool mapped;
    private readonly IMongoDatabase database;

    /// <summary>Creates the context and registers BSON mappings once per process.</summary>
    public MongoContext(IOptions<MongoOptions> options)
    {
        RegisterClassMaps();

        var o = options.Value;
        database = new MongoClient(o.ConnectionString).GetDatabase(o.Database);
        Documents = database.GetCollection<DocumentHeader>(o.DocumentsCollection);
        Versions = database.GetCollection<DocumentVersion>(o.VersionsCollection);
        Contents = database.GetCollection<ContentInfo>(o.ContentsCollection);
        NumberCounters = database.GetCollection<BsonDocument>(o.NumberCountersCollection);
        ContentBucket = new GridFSBucket<string>(database, new GridFSBucketOptions { BucketName = o.ContentBucket });
    }

    /// <summary>Document headers.</summary>
    public IMongoCollection<DocumentHeader> Documents { get; }

    /// <summary>Version rows.</summary>
    public IMongoCollection<DocumentVersion> Versions { get; }

    /// <summary>Content description rows.</summary>
    public IMongoCollection<ContentInfo> Contents { get; }

    /// <summary>Counters of number series: <c>_id</c> = "series|period", <c>last</c> = last issued value.</summary>
    public IMongoCollection<BsonDocument> NumberCounters { get; }

    /// <summary>A content table: rows <c>{ _id, Content }</c> (see <see cref="ContentRows"/>).</summary>
    public IMongoCollection<BsonDocument> Table(string name) => database.GetCollection<BsonDocument>(name);

    /// <summary>
    /// The GridFS bucket <paramref name="name"/> (collections <c>name.files</c>, <c>name.chunks</c>),
    /// or <see cref="ContentBucket"/> when null.
    /// </summary>
    public IGridFSBucket<string> Bucket(string? name) =>
        name is null ? ContentBucket : new GridFSBucket<string>(database, new GridFSBucketOptions { BucketName = name });

    /// <summary>Default GridFS bucket with the content bytes; file id = content id.</summary>
    public IGridFSBucket<string> ContentBucket { get; }

    /// <summary>Creates the indexes Docryx relies on. Safe to call repeatedly.</summary>
    public async Task EnsureIndexesAsync(CancellationToken ct = default)
    {
        await Versions.Indexes.CreateOneAsync(
            new CreateIndexModel<DocumentVersion>(
                Builders<DocumentVersion>.IndexKeys.Ascending(v => v.DocumentId).Ascending(v => v.Number),
                new CreateIndexOptions { Unique = true, Name = "documentId_number" }),
            cancellationToken: ct);

        await Contents.Indexes.CreateOneAsync(
            new CreateIndexModel<ContentInfo>(
                Builders<ContentInfo>.IndexKeys.Ascending(c => c.DocumentId),
                new CreateIndexOptions { Name = "documentId" }),
            cancellationToken: ct);

        await Documents.Indexes.CreateOneAsync(
            new CreateIndexModel<DocumentHeader>(
                Builders<DocumentHeader>.IndexKeys.Descending(d => d.ModifiedAt),
                new CreateIndexOptions { Name = "modifiedAt" }),
            cancellationToken: ct);

        await Documents.Indexes.CreateManyAsync(
            [
                new CreateIndexModel<DocumentHeader>(
                    Builders<DocumentHeader>.IndexKeys.Ascending(d => d.FolderId).Descending(d => d.ModifiedAt),
                    new CreateIndexOptions { Name = "folder" }),
                new CreateIndexModel<DocumentHeader>(
                    Builders<DocumentHeader>.IndexKeys.Ascending(d => d.Keywords),
                    new CreateIndexOptions { Name = "tags" }),

                // A document number is unique; documents without a number are not indexed.
                new CreateIndexModel<DocumentHeader>(
                    Builders<DocumentHeader>.IndexKeys.Ascending(d => d.DocumentNumber),
                    new CreateIndexOptions<DocumentHeader>
                    {
                        Name = "documentNumber",
                        Unique = true,
                        PartialFilterExpression = Builders<DocumentHeader>.Filter.Type(d => d.DocumentNumber, BsonType.String),
                    }),
            ],
            ct);

        // Documents written before the search key existed get one now (search ignores case and diacritics).
        var missing = Builders<DocumentHeader>.Filter.Exists(d => d.SearchKey, false);
        using var cursor = await Documents.Find(missing).ToCursorAsync(ct);
        while (await cursor.MoveNextAsync(ct))
        {
            foreach (var header in cursor.Current)
            {
                await Documents.UpdateOneAsync(
                    Builders<DocumentHeader>.Filter.Eq(d => d.Id, header.Id),
                    Builders<DocumentHeader>.Update.Set(d => d.SearchKey, SearchFolding.Key(header.Title, header.Keywords)),
                    cancellationToken: ct);
            }
        }
    }

    private static void RegisterClassMaps()
    {
        lock (MapGate)
        {
            if (mapped)
            {
                return;
            }

            // Store timestamps as BSON dates and enums as readable strings.
            var dateSerializer = new DateTimeOffsetSerializer(BsonType.DateTime);

            BsonClassMap.RegisterClassMap<DocumentHeader>(m =>
            {
                m.AutoMap();
                m.MapIdMember(x => x.Id);
                m.MapMember(x => x.CreatedAt).SetSerializer(dateSerializer);
                m.MapMember(x => x.ModifiedAt).SetSerializer(dateSerializer);
                m.MapMember(x => x.Keywords).SetElementName("Tags"); // stored name kept from the first data
                m.SetIgnoreExtraElements(true);
            });

            BsonClassMap.RegisterClassMap<DocumentVersion>(m =>
            {
                m.AutoMap();
                m.MapIdMember(x => x.Id);
                m.MapMember(x => x.Action).SetSerializer(new EnumSerializer<DocumentAction>(BsonType.String));
                m.MapMember(x => x.CreatedAt).SetSerializer(dateSerializer);
                m.MapMember(x => x.Keywords).SetElementName("Tags");
                m.SetIgnoreExtraElements(true);
            });

            BsonClassMap.RegisterClassMap<ContentInfo>(m =>
            {
                m.AutoMap();
                m.MapIdMember(x => x.Id);
                m.MapMember(x => x.CreatedAt).SetSerializer(dateSerializer);
                m.SetIgnoreExtraElements(true);
            });

            mapped = true;
        }
    }
}
