using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;
using MongoDB.Driver;
using MongoDB.Driver.GridFS;

namespace Docryx.DMS.Mongo;

/// <summary>
/// Stores content in MongoDB: the bytes go to GridFS (file id = generated content id),
/// the description goes to the content collection under the same id. Both are addressable
/// directly by the content id.
/// </summary>
public sealed class MongoContentStore(MongoContext context) : IContentStore
{
    /// <inheritdoc />
    public async Task UploadAsync(string contentId, string fileName, Stream data, CancellationToken ct = default)
    {
        try
        {
            await context.ContentBucket.UploadFromStreamAsync(contentId, fileName, data, cancellationToken: ct);
        }
        catch
        {
            // Remove chunks of an interrupted upload (e.g. size limit exceeded); ignore if none exist.
            try
            {
                await context.ContentBucket.DeleteAsync(contentId, CancellationToken.None);
            }
            catch (GridFSFileNotFoundException)
            {
            }

            throw;
        }
    }

    /// <inheritdoc />
    public Task InsertInfoAsync(ContentInfo info, CancellationToken ct = default) =>
        context.Contents.InsertOneAsync(info, cancellationToken: ct);

    /// <inheritdoc />
    public async Task<ContentInfo?> GetInfoAsync(string contentId, CancellationToken ct = default) =>
        await context.Contents.Find(c => c.Id == contentId).FirstOrDefaultAsync(ct);

    /// <inheritdoc />
    public async Task<Stream?> OpenReadAsync(string contentId, CancellationToken ct = default)
    {
        try
        {
            return await context.ContentBucket.OpenDownloadStreamAsync(contentId, cancellationToken: ct);
        }
        catch (GridFSFileNotFoundException)
        {
            return null;
        }
    }
}
