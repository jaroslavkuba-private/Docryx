namespace Docryx.DMS.Model;

/// <summary>
/// Describes a stored content blob without loading its bytes.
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
}

/// <summary>
/// A content blob including its bytes. Stored directly as a row of the MongoDB content collection.
/// </summary>
public sealed class DocumentContent : ContentInfo
{
    /// <summary>The raw bytes.</summary>
    public required byte[] Data { get; init; }
}
