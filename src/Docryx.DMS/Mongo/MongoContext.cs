using Docryx.DMS.Model;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;

namespace Docryx.DMS.Mongo;

/// <summary>
/// Owns the MongoDB collections used by DocryxDMS and their class maps and indexes.
/// </summary>
public sealed class MongoContext
{
    private static readonly Lock MapGate = new();
    private static bool mapped;

    /// <summary>Creates the context and registers BSON mappings once per process.</summary>
    public MongoContext(IOptions<MongoOptions> options)
    {
        RegisterClassMaps();

        var o = options.Value;
        var database = new MongoClient(o.ConnectionString).GetDatabase(o.Database);
        Documents = database.GetCollection<DocumentHeader>(o.DocumentsCollection);
        Versions = database.GetCollection<DocumentVersion>(o.VersionsCollection);
        Contents = database.GetCollection<DocumentContent>(o.ContentsCollection);
    }

    /// <summary>Document headers.</summary>
    public IMongoCollection<DocumentHeader> Documents { get; }

    /// <summary>Version rows.</summary>
    public IMongoCollection<DocumentVersion> Versions { get; }

    /// <summary>Content rows.</summary>
    public IMongoCollection<DocumentContent> Contents { get; }

    /// <summary>Creates the indexes Docryx relies on. Safe to call repeatedly.</summary>
    public async Task EnsureIndexesAsync(CancellationToken ct = default)
    {
        await Versions.Indexes.CreateOneAsync(
            new CreateIndexModel<DocumentVersion>(
                Builders<DocumentVersion>.IndexKeys.Ascending(v => v.DocumentId).Ascending(v => v.Number),
                new CreateIndexOptions { Unique = true, Name = "documentId_number" }),
            cancellationToken: ct);

        await Contents.Indexes.CreateOneAsync(
            new CreateIndexModel<DocumentContent>(
                Builders<DocumentContent>.IndexKeys.Ascending(c => c.DocumentId),
                new CreateIndexOptions { Name = "documentId" }),
            cancellationToken: ct);

        await Documents.Indexes.CreateOneAsync(
            new CreateIndexModel<DocumentHeader>(
                Builders<DocumentHeader>.IndexKeys.Descending(d => d.ModifiedAt),
                new CreateIndexOptions { Name = "modifiedAt" }),
            cancellationToken: ct);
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
                m.SetIgnoreExtraElements(true);
            });

            BsonClassMap.RegisterClassMap<DocumentVersion>(m =>
            {
                m.AutoMap();
                m.MapIdMember(x => x.Id);
                m.MapMember(x => x.Change).SetSerializer(new EnumSerializer<VersionChange>(BsonType.String));
                m.MapMember(x => x.CreatedAt).SetSerializer(dateSerializer);
                m.SetIgnoreExtraElements(true);
            });

            BsonClassMap.RegisterClassMap<ContentInfo>(m =>
            {
                m.AutoMap();
                m.MapIdMember(x => x.Id);
                m.MapMember(x => x.CreatedAt).SetSerializer(dateSerializer);
                m.SetIgnoreExtraElements(true);
            });

            BsonClassMap.RegisterClassMap<DocumentContent>(m =>
            {
                m.AutoMap();
                m.SetIgnoreExtraElements(true);
            });

            mapped = true;
        }
    }
}
