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
/// <param name="FolderId">Folder of the document, or null for the root.</param>
/// <param name="Keywords">Keywords.</param>
/// <param name="NumberSeries">
/// Code of the number series that issues the document number. Null uses the default series of
/// the document type (if it has one); <see cref="string.Empty"/> creates the document without a number.
/// </param>
public sealed record NewDocument(
    string Title,
    string DocumentType,
    ContentUpload Content,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? Comment = null,
    string? FolderId = null,
    IReadOnlyList<string>? Keywords = null,
    IReadOnlyList<global::Docryx.AD.Access.AccessEntry>? Access = null,
    string? NumberSeries = null);

/// <summary>
/// A change of the document's metadata. Only the given parts change; everything else is
/// carried over from the current metadata entry.
/// </summary>
/// <param name="Title">New title, or null to keep it.</param>
/// <param name="DocumentType">New document type code, or null to keep it.</param>
/// <param name="Values">Values to add or overwrite (key → value); an empty value removes the key. Null keeps all.</param>
/// <param name="FolderId">Folder to move the document to; <see cref="string.Empty"/> moves it to the root; null keeps it.</param>
/// <param name="Keywords">The complete new set of keywords (free words for finding the document), or null to keep them.</param>
/// <param name="Access">The complete new list of rights on the document, or null to keep them. Needs the level Delete.</param>
public sealed record MetadataChange(
    string? Title = null,
    string? DocumentType = null,
    IReadOnlyDictionary<string, string>? Values = null,
    string? FolderId = null,
    IReadOnlyList<string>? Keywords = null,
    IReadOnlyList<global::Docryx.AD.Access.AccessEntry>? Access = null);

/// <summary>Filter of the document list.</summary>
/// <param name="IncludeDeleted">Whether deleted documents are listed.</param>
/// <param name="FolderId">Only documents directly in this folder; <see cref="string.Empty"/> = documents in no folder; null = all.</param>
/// <param name="Search">Only documents whose title or one of whose keywords contains this text (case-insensitive); null or empty = all.</param>
/// <param name="Skip">Paging offset.</param>
/// <param name="Take">Page size.</param>
public sealed record DocumentQuery(
    bool IncludeDeleted = false,
    string? FolderId = null,
    string? Search = null,
    int Skip = 0,
    int Take = 100);
