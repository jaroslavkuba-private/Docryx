namespace Docryx.DMS.Model;

/// <summary>Content uploaded by a user.</summary>
/// <param name="FileName">Original file name.</param>
/// <param name="MediaType">MIME type.</param>
/// <param name="Content">
/// Readable stream with the bytes. It is read once, from its current position to the end,
/// and is not disposed by Docryx (the caller owns it).
/// </param>
public sealed record ContentUpload(string FileName, string MediaType, Stream Content)
{
    /// <summary>Convenience factory for in-memory content.</summary>
    public static ContentUpload FromBytes(string fileName, string mediaType, byte[] data) =>
        new(fileName, mediaType, new MemoryStream(data, writable: false));
}

/// <summary>Input for creating a new document.</summary>
/// <param name="Title">Document title.</param>
/// <param name="DocumentType">Code of a document type from the fixed list (case-insensitive).</param>
/// <param name="Content">Initial content (version 1).</param>
/// <param name="Metadata">Initial metadata values.</param>
/// <param name="Comment">Optional comment for version 1.</param>
public sealed record NewDocument(
    string Title,
    string DocumentType,
    ContentUpload Content,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? Comment = null);

/// <summary>
/// A change of the document's metadata. Only the given parts change; everything else is
/// carried over from the current metadata entry.
/// </summary>
/// <param name="Title">New title, or null to keep it.</param>
/// <param name="DocumentType">New document type code, or null to keep it.</param>
/// <param name="Values">Values to add or overwrite (key → value), or null.</param>
public sealed record MetadataChange(
    string? Title = null,
    string? DocumentType = null,
    IReadOnlyDictionary<string, string>? Values = null);
