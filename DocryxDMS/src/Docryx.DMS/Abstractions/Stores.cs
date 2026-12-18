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

    /// <summary>Returns the id of the document with the given document number, or null.</summary>
    Task<string?> FindByNumberAsync(string documentNumber, CancellationToken ct = default);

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
    /// Writes the bytes of a new content under <paramref name="contentId"/>. With a content table:
    /// text as a row <c>{ _id, Content }</c> of <paramref name="table"/>, binary content into the
    /// GridFS bucket of the same name (see <see cref="ContentRows"/>); without one, into the default
    /// bucket. Returns where it went: storage (<c>table</c>/<c>gridfs</c>) and location (null for
    /// the default bucket). If writing fails, any partially written bytes are removed.
    /// </summary>
    Task<(string Storage, string? Location)> UploadAsync(
        string contentId, string fileName, string mediaType, string? table, Stream data, CancellationToken ct = default);

    /// <summary>Stores the description row of content previously written by <see cref="UploadAsync"/>.</summary>
    Task InsertInfoAsync(ContentInfo info, CancellationToken ct = default);

    /// <summary>Loads the content description, or null.</summary>
    Task<ContentInfo?> GetInfoAsync(string contentId, CancellationToken ct = default);

    /// <summary>
    /// Opens the content bytes for reading (from <see cref="ContentInfo.Storage"/> and
    /// <see cref="ContentInfo.Location"/>), or returns null if they do not exist.
    /// </summary>
    Task<Stream?> OpenReadAsync(ContentInfo info, CancellationToken ct = default);
}

/// <summary>
/// Append-only store of metadata entries. Entries are kept per data dictionary (one Squidex
/// schema per dictionary), so every call names the dictionary.
/// </summary>
public interface IMetadataStore
{
    /// <summary>
    /// Appends a new entry and returns its id: <see cref="MetadataEntry.Id"/> when set (a version
    /// that adds content uses the content id, so the content row and the entry share one id),
    /// otherwise a generated one. Existing entries are never modified or deleted.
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

/// <summary>
/// Stores the definitions of number series (Squidex schema <c>number-series</c>). Series are
/// created and changed from the app; they are never deleted, only deactivated.
/// </summary>
public interface INumberSeriesStore
{
    /// <summary>All series, including inactive ones.</summary>
    Task<IReadOnlyList<NumberSeries>> ListAsync(CancellationToken ct = default);

    /// <summary>Creates a series and returns it with its id.</summary>
    Task<NumberSeries> CreateAsync(NumberSeries series, CancellationToken ct = default);

    /// <summary>Replaces the definition of the series with <see cref="NumberSeries.Id"/>.</summary>
    Task UpdateAsync(NumberSeries series, CancellationToken ct = default);
}

/// <summary>
/// Counters of number series. Allocation must be atomic: two concurrent callers never get the
/// same value for the same series and period.
/// </summary>
public interface INumberCounterStore
{
    /// <summary>
    /// Allocates the next value of the counter (<paramref name="series"/>, <paramref name="period"/>):
    /// <c>max(last, startNumber - 1) + 1</c>. A new counter starts at <paramref name="startNumber"/>.
    /// </summary>
    Task<long> NextAsync(string series, string period, long startNumber, CancellationToken ct = default);

    /// <summary>The last allocated value of the counter, or null if it has not been used yet.</summary>
    Task<long?> GetLastAsync(string series, string period, CancellationToken ct = default);
}

/// <summary>Raised when a document that already has a number is to be numbered again.</summary>
public sealed class DocumentAlreadyNumberedException(string documentId, string number)
    : InvalidOperationException($"Document '{documentId}' already has the number '{number}'.")
{
    /// <summary>The existing number.</summary>
    public string Number { get; } = number;
}

/// <summary>Raised when a newly formatted number is already used by another document.</summary>
public sealed class DocumentNumberTakenException(string number, string documentId)
    : InvalidOperationException($"Document number '{number}' is already used by document '{documentId}'.")
{
    /// <summary>The duplicate number.</summary>
    public string Number { get; } = number;
}

/// <summary>What is wrong with a number series definition.</summary>
public enum InvalidNumberSeriesReason
{
    /// <summary>The code is empty, too long or has other characters than letters, digits, '-' and '_'.</summary>
    Code,

    /// <summary>Another series has the code.</summary>
    CodeTaken,

    /// <summary>No name was given.</summary>
    Name,

    /// <summary>The start number is below 1.</summary>
    StartNumber,

    /// <summary>No document type was given.</summary>
    DocumentTypes,
}

/// <summary>Raised when a number series definition is not valid.</summary>
public sealed class InvalidNumberSeriesException(InvalidNumberSeriesReason reason, string code)
    : ArgumentException($"Number series '{code}' is not valid: {reason}.")
{
    /// <summary>What is wrong.</summary>
    public InvalidNumberSeriesReason Reason { get; } = reason;

    /// <summary>Code of the series.</summary>
    public string Code { get; } = code;
}

/// <summary>Raised when a document type would get two active default series.</summary>
public sealed class NumberSeriesDefaultConflictException(string code, string otherCode, string documentType)
    : InvalidOperationException($"Document type '{documentType}' already has the default number series '{otherCode}'.")
{
    /// <summary>The series being saved.</summary>
    public string Code { get; } = code;

    /// <summary>The series that already is the default.</summary>
    public string OtherCode { get; } = otherCode;

    /// <summary>The shared document type.</summary>
    public string DocumentType { get; } = documentType;
}
