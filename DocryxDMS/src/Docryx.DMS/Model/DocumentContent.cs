namespace Docryx.DMS.Model;

/// <summary>
/// Describes a stored content blob. This is the row of the content collection;
/// the bytes themselves live in GridFS under the same id.
/// </summary>
public class ContentInfo
{
    /// <summary>Generated content id; the key for direct content access.</summary>
    public required string Id { get; init; }

    /// <summary>Document the content belongs to.</summary>
    public required string DocumentId { get; init; }

    /// <summary>Original file name.</summary>
    public required string FileName { get; init; }

    /// <summary>MIME type, e.g. <c>application/pdf</c>.</summary>
    public required string MediaType { get; init; }

    /// <summary>Size in bytes.</summary>
    public long Length { get; init; }

    /// <summary>Lower-case hex SHA-256 of the bytes (integrity check, de-duplication later).</summary>
    public required string Sha256 { get; init; }

    /// <summary>When the content was stored.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Who stored the content.</summary>
    public required string CreatedBy { get; init; }

    /// <summary>
    /// Content table (MongoDB collection named by the data dictionary) holding the row
    /// <c>{ _id, Content }</c>; null when the bytes are in the GridFS bucket.
    /// </summary>
    public string? Table { get; init; }
}

/// <summary>
/// Content description together with all its bytes loaded into memory.
/// Convenient for small files; use <see cref="ContentStream"/> for large ones.
/// </summary>
public sealed class DocumentContent : ContentInfo
{
    /// <summary>The raw bytes.</summary>
    public required byte[] Data { get; init; }
}

/// <summary>
/// Content description with an open, readable stream of the bytes. Dispose it when done.
/// </summary>
/// <param name="Info">The content description.</param>
/// <param name="Stream">Readable stream positioned at the first byte.</param>
public sealed record ContentStream(ContentInfo Info, Stream Stream) : IAsyncDisposable, IDisposable
{
    /// <inheritdoc />
    public ValueTask DisposeAsync() => Stream.DisposeAsync();

    /// <inheritdoc />
    public void Dispose() => Stream.Dispose();
}
