using Docryx.DMS.Model;
using Docryx.DMS.Mongo;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;

namespace Docryx.DMS.Tests;

/// <summary>
/// Verifies the BSON mapping without a running MongoDB (the client connects lazily).
/// </summary>
public class MongoMappingTests
{
    public MongoMappingTests() => _ = new MongoContext(Options.Create(new MongoOptions()));

    [Fact]
    public void Header_round_trips_and_uses_id_as_underscore_id()
    {
        var header = new DocumentHeader
        {
            Id = IdGenerator.NewId(),
            Title = "Contract",
            DocumentType = "contract",
            LastVersion = 3,
            CurrentVersion = 3,
            CurrentContentId = "c3",
            CurrentMetadataId = "m3",
            CreatedAt = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero),
            CreatedBy = "docryx:alice",
            ModifiedAt = new DateTimeOffset(2026, 12, 17, 11, 0, 0, TimeSpan.Zero),
            ModifiedBy = "docryx:bob",
        };

        var bson = header.ToBsonDocument();
        Assert.Equal(header.Id, bson["_id"].AsString);
        Assert.Equal(BsonType.DateTime, bson["CreatedAt"].BsonType);

        var back = BsonSerializer.Deserialize<DocumentHeader>(bson);
        Assert.Equal(header.CurrentVersion, back.CurrentVersion);
        Assert.Equal(header.ModifiedAt, back.ModifiedAt);
    }

    [Fact]
    public void Version_change_is_stored_as_string()
    {
        var version = new DocumentVersion
        {
            Id = "v", DocumentId = "d", Number = 2, ContentId = "c", MetadataId = "m",
            Action = DocumentAction.MetadataChanged, CreatedBy = "u", ContentSha256 = "s", MetadataHash = "h",
            Title = "t", DocumentType = "contract",
        };

        Assert.Equal("MetadataChanged", version.ToBsonDocument()["Action"].AsString);
    }

    [Fact]
    public void Content_info_round_trips_without_bytes()
    {
        var info = new ContentInfo
        {
            Id = "c1", DocumentId = "d", FileName = "a.pdf", MediaType = "application/pdf",
            Length = 3, Sha256 = "x", CreatedBy = "u",
        };

        var bson = info.ToBsonDocument();
        Assert.Equal("c1", bson["_id"].AsString);

        var back = BsonSerializer.Deserialize<ContentInfo>(bson);
        Assert.Equal(info.FileName, back.FileName);
        Assert.Equal(3, back.Length);
    }
}
