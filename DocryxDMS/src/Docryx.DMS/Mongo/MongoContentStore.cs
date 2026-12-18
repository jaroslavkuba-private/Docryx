using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.GridFS;

namespace Docryx.DMS.Mongo;

/// <summary>
/// Stores content in MongoDB: text as a row <c>{ _id, Content }</c> of the content table named by
/// the data dictionary, binary content in the GridFS bucket of the same name (file id = content
/// id); see <see cref="ContentRows"/>. Without a table, the default bucket is used. The description
/// goes to the content collection under the same id. All are addressable by the content id.
/// </summary>
public sealed class MongoContentStore(MongoContext context) : IContentStore
{
    /// <inheritdoc />
    public async Task<(string Storage, string? Location)> UploadAsync(
        string contentId, string fileName, string mediaType, string? table, Stream data, CancellationToken ct = default)
    {
        if (table is not null && !ContentRows.IsValidTableName(table))
        {
            throw new ArgumentException($"'{table}' is not a valid content table name.", nameof(table));
        }

        if (table is not null && ContentRows.IsText(mediaType, fileName))
        {
            // Read at most one byte more than a row may hold to find out whether it fits.
            var buffer = new byte[ContentRows.MaxBytes + 1];
            var length = 0;
            int read;
            while (length < buffer.Length && (read = await data.ReadAsync(buffer.AsMemory(length), ct)) > 0)
            {
                length += read;
            }

            if (length <= ContentRows.MaxBytes && ContentRows.Encode(buffer[..length], mediaType) is { } value)
            {
                await context.Table(table).InsertOneAsync(
                    new BsonDocument { { "_id", contentId }, { ContentRows.ContentField, value } }, cancellationToken: ct);
                return (ContentRows.TableStorage, table);
            }

            // Too large for a row or not valid text: the bytes read so far and the rest go to the bucket.
            data = new ConcatenatedStream(new MemoryStream(buffer, 0, length, writable: false), data);
        }

        var bucket = context.Bucket(table);
        try
        {
            await bucket.UploadFromStreamAsync(contentId, fileName, data, cancellationToken: ct);
        }
        catch
        {
            // Remove chunks of an interrupted upload (e.g. size limit exceeded); ignore if none exist.
            try
            {
                await bucket.DeleteAsync(contentId, CancellationToken.None);
            }
            catch (GridFSFileNotFoundException)
            {
            }

            throw;
        }

        return (ContentRows.GridFsStorage, table);
    }

    /// <inheritdoc />
    public Task InsertInfoAsync(ContentInfo info, CancellationToken ct = default) =>
        context.Contents.InsertOneAsync(info, cancellationToken: ct);

    /// <inheritdoc />
    public async Task<ContentInfo?> GetInfoAsync(string contentId, CancellationToken ct = default) =>
        await context.Contents.Find(c => c.Id == contentId).FirstOrDefaultAsync(ct);

    /// <inheritdoc />
    public async Task<Stream?> OpenReadAsync(ContentInfo info, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (info.Storage == ContentRows.TableStorage && info.Location is { } table)
        {
            var row = await context.Table(table).Find(new BsonDocument("_id", info.Id)).FirstOrDefaultAsync(ct);
            return row?.GetValue(ContentRows.ContentField, null) is { } value
                ? new MemoryStream(ContentRows.Decode(value), writable: false)
                : null;
        }

        try
        {
            return await context.Bucket(info.Location).OpenDownloadStreamAsync(info.Id, cancellationToken: ct);
        }
        catch (GridFSFileNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Reads one stream after another (forward only).</summary>
    private sealed class ConcatenatedStream(Stream first, Stream second) : Stream
    {
        private bool firstDone;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!firstDone)
            {
                var n = await first.ReadAsync(buffer, cancellationToken);
                if (n > 0)
                {
                    return n;
                }

                firstDone = true;
            }

            return await second.ReadAsync(buffer, cancellationToken);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                first.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
