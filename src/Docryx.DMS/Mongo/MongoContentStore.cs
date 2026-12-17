using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;
using MongoDB.Driver;

namespace Docryx.DMS.Mongo;

/// <summary>
/// Stores content bytes directly as rows of the MongoDB content collection,
/// keyed by the generated content id (<c>_id</c>).
/// </summary>
public sealed class MongoContentStore(MongoContext context) : IContentStore
{
    /// <inheritdoc />
    public Task InsertAsync(DocumentContent content, CancellationToken ct = default) =>
        context.Contents.InsertOneAsync(content, cancellationToken: ct);

    /// <inheritdoc />
    public async Task<DocumentContent?> GetAsync(string contentId, CancellationToken ct = default) =>
        await context.Contents.Find(c => c.Id == contentId).FirstOrDefaultAsync(ct);

    /// <inheritdoc />
    public async Task<ContentInfo?> GetInfoAsync(string contentId, CancellationToken ct = default)
    {
        // Exclude the bytes so that listing/inspecting content stays cheap.
        var content = await context.Contents.Find(c => c.Id == contentId)
            .Project<DocumentContent>(Builders<DocumentContent>.Projection.Exclude(c => c.Data))
            .FirstOrDefaultAsync(ct);

        return content is null
            ? null
            : new ContentInfo
            {
                Id = content.Id,
                DocumentId = content.DocumentId,
                FileName = content.FileName,
                MediaType = content.MediaType,
                Length = content.Length,
                Sha256 = content.Sha256,
                CreatedAt = content.CreatedAt,
                CreatedBy = content.CreatedBy,
            };
    }
}
