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

    /// <summary>Lists headers, newest modification first.</summary>
    Task<IReadOnlyList<DocumentHeader>> ListAsync(int skip = 0, int take = 100, CancellationToken ct = default);

    /// <summary>Loads one row of the version series or returns null.</summary>
    Task<DocumentVersion?> GetVersionAsync(string documentId, long number, CancellationToken ct = default);

    /// <summary>Loads the whole version series in ascending order.</summary>
    Task<IReadOnlyList<DocumentVersion>> GetVersionsAsync(string documentId, CancellationToken ct = default);
}

/// <summary>
/// Stores document content keyed by a generated id and allows direct access to it.
/// </summary>
public interface IContentStore
{
    /// <summary>Stores a new content row. Content rows are immutable.</summary>
    Task InsertAsync(DocumentContent content, CancellationToken ct = default);

    /// <summary>Loads content including its bytes, or null.</summary>
    Task<DocumentContent?> GetAsync(string contentId, CancellationToken ct = default);

    /// <summary>Loads content description without bytes, or null.</summary>
    Task<ContentInfo?> GetInfoAsync(string contentId, CancellationToken ct = default);
}

/// <summary>
/// Append-only store of metadata entries.
/// </summary>
public interface IMetadataStore
{
    /// <summary>
    /// Appends a new entry and returns its id. Existing entries are never modified.
    /// </summary>
    Task<string> AppendAsync(string documentId, IReadOnlyDictionary<string, string> values, string createdBy, CancellationToken ct = default);

    /// <summary>Loads an entry or returns null.</summary>
    Task<MetadataEntry?> GetAsync(string entryId, CancellationToken ct = default);

    /// <summary>Loads all entries of a document, oldest first.</summary>
    Task<IReadOnlyList<MetadataEntry>> GetHistoryAsync(string documentId, CancellationToken ct = default);
}

/// <summary>Raised when a document id does not exist.</summary>
public sealed class DocumentNotFoundException(string documentId)
    : Exception($"Document '{documentId}' was not found.")
{
    /// <summary>The missing document id.</summary>
    public string DocumentId { get; } = documentId;
}
