using Docryx.DMS.Model;

namespace Docryx.DMS.Abstractions;

/// <summary>
/// Persists document headers and their version series.
/// </summary>
public interface IDocumentRepository
{
    /// <summary>Inserts a new header (with no versions yet).</summary>
    Task InsertAsync(DocumentHeader header, CancellationToken ct = default);

    /// <summary>
    /// Atomically reserves the next number of the document's ascending version series.
    /// </summary>
    /// <exception cref="DocumentNotFoundException">The document does not exist.</exception>
    Task<long> AllocateVersionAsync(string documentId, CancellationToken ct = default);

    /// <summary>Appends an immutable version row. Fails if the number is already taken.</summary>
    Task AppendVersionAsync(DocumentVersion version, CancellationToken ct = default);

    /// <summary>
    /// Moves the header's current pointer to <paramref name="version"/>, but only forward:
    /// if a higher version is already current, nothing happens.
    /// </summary>
    Task MoveCurrentAsync(DocumentVersion version, CancellationToken ct = default);

    /// <summary>Loads a header or returns null.</summary>
    Task<DocumentHeader?> GetAsync(string documentId, CancellationToken ct = default);

    /// <summary>Lists headers, newest modification first; deleted documents only when asked.</summary>
    Task<IReadOnlyList<DocumentHeader>> ListAsync(DocumentQuery query, CancellationToken ct = default);

    /// <summary>Counts documents (including deleted ones) directly in a folder.</summary>
    Task<long> CountInFolderAsync(string folderId, CancellationToken ct = default);

    /// <summary>Distinct keywords of documents that are not deleted, sorted.</summary>
    Task<IReadOnlyList<string>> GetKeywordsAsync(CancellationToken ct = default);

    /// <summary>Loads one row of the version series or returns null.</summary>
    Task<DocumentVersion?> GetVersionAsync(string documentId, long number, CancellationToken ct = default);

    /// <summary>Loads the whole version series in ascending order.</summary>
    Task<IReadOnlyList<DocumentVersion>> GetVersionsAsync(string documentId, CancellationToken ct = default);
}

/// <summary>
/// Stores document content keyed by a generated id and allows direct access to it.
/// Content is immutable: it is written once and never changed.
/// </summary>
public interface IContentStore
{
    /// <summary>
    /// Writes the bytes of a new content under <paramref name="contentId"/>.
    /// If writing fails, any partially written bytes are removed.
    /// </summary>
    Task UploadAsync(string contentId, string fileName, Stream data, CancellationToken ct = default);

    /// <summary>Stores the description row of content previously written by <see cref="UploadAsync"/>.</summary>
    Task InsertInfoAsync(ContentInfo info, CancellationToken ct = default);

    /// <summary>Loads the content description, or null.</summary>
    Task<ContentInfo?> GetInfoAsync(string contentId, CancellationToken ct = default);

    /// <summary>Opens the content bytes for reading, or returns null if they do not exist.</summary>
    Task<Stream?> OpenReadAsync(string contentId, CancellationToken ct = default);
}

/// <summary>
/// Append-only store of metadata entries. Entries are kept per data dictionary (one Squidex
/// schema per dictionary), so every call names the dictionary.
/// </summary>
public interface IMetadataStore
{
    /// <summary>
    /// Appends a new entry and returns its id. The <see cref="MetadataEntry.Id"/> of the
    /// argument is ignored. Existing entries are never modified or deleted.
    /// </summary>
    Task<string> AppendAsync(string dictionary, MetadataEntry entry, CancellationToken ct = default);

    /// <summary>Loads an entry or returns null.</summary>
    Task<MetadataEntry?> GetAsync(string dictionary, string entryId, CancellationToken ct = default);

    /// <summary>Loads all entries of a document, ordered by version number.</summary>
    Task<IReadOnlyList<MetadataEntry>> GetHistoryAsync(string dictionary, string documentId, CancellationToken ct = default);
}

/// <summary>Raised when a document id does not exist.</summary>
public sealed class DocumentNotFoundException(string documentId)
    : Exception($"Document '{documentId}' was not found.")
{
    /// <summary>The missing document id.</summary>
    public string DocumentId { get; } = documentId;
}

/// <summary>Raised when a change is attempted on a deleted document.</summary>
public sealed class DocumentDeletedException(string documentId)
    : InvalidOperationException($"Document '{documentId}' is deleted. Restore it first.")
{
    /// <summary>The deleted document id.</summary>
    public string DocumentId { get; } = documentId;
}

/// <summary>
/// Stores the folder tree. Folders are structure only: which folder a document is in is part of
/// the document's metadata, so moving a document is recorded in its history.
/// </summary>
public interface IFolderStore
{
    /// <summary>All folders (the tree is built from <see cref="Folder.ParentId"/>).</summary>
    Task<IReadOnlyList<Folder>> ListAsync(CancellationToken ct = default);

    /// <summary>Creates a folder and returns it with its id.</summary>
    Task<Folder> CreateAsync(string name, string? parentId, int sortOrder, CancellationToken ct = default);

    /// <summary>Renames a folder.</summary>
    Task RenameAsync(string folderId, string name, CancellationToken ct = default);

    /// <summary>Deletes an empty folder.</summary>
    Task DeleteAsync(string folderId, CancellationToken ct = default);
}
