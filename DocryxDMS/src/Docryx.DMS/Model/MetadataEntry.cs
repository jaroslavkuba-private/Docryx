namespace Docryx.DMS.Model;

/// <summary>
/// Reference to an immutable content, with the facts needed to identify and verify it, and where it
/// is: <paramref name="Storage"/> <c>table</c> or <c>gridfs</c> and <paramref name="Location"/> =
/// collection or bucket name (both null for content stored before content tables existed).
/// </summary>
public sealed record ContentRef(
    string ContentId, string FileName, string MediaType, long Length, string Sha256, string? Storage = null, string? Location = null);

/// <summary>
/// One immutable, append-only metadata entry. Every change of a document, including deletion,
/// produces exactly one entry, which records <b>who</b> (actor), <b>when</b> (time),
/// <b>what</b> (action and changed fields) and the full resulting state of the document.
/// Entries are never updated or deleted.
/// </summary>
public sealed class MetadataEntry
{
    /// <summary>Entry id assigned by the metadata store (e.g. the Squidex content id). Empty before storing.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Document the entry belongs to.</summary>
    public required string DocumentId { get; init; }

    /// <summary>Number of the version this entry belongs to (ascending, starts at 1).</summary>
    public required long VersionNumber { get; init; }

    // --- who / when / what -------------------------------------------------------------

    /// <summary>What happened.</summary>
    public required DocumentAction Action { get; init; }

    /// <summary>When it happened (UTC, whole seconds).</summary>
    public required DateTimeOffset OccurredAt { get; init; }

    /// <summary>Id of the user who did it.</summary>
    public required string ActorId { get; init; }

    /// <summary>Display name of the user at that time.</summary>
    public required string ActorName { get; init; }

    /// <summary>Reason or comment (required for deletion and restore).</summary>
    public string? Reason { get; init; }

    /// <summary>
    /// Names of the fields changed compared to the previous entry: <c>title</c>, <c>documentType</c>,
    /// <c>content</c>, <c>isDeleted</c>, <c>documentNumber</c> and <c>values.&lt;key&gt;</c> for metadata values.
    /// </summary>
    public required IReadOnlyList<string> ChangedFields { get; init; }

    // --- resulting state ---------------------------------------------------------------

    /// <summary>Document title.</summary>
    public required string Title { get; init; }

    /// <summary>Document type code (Squidex <c>document-types</c>).</summary>
    public required string DocumentType { get; init; }

    /// <summary>The current content.</summary>
    public required ContentRef Content { get; init; }

    /// <summary>Business metadata values (key → value), keys preferably from <c>metadata-fields</c>.</summary>
    public required IReadOnlyDictionary<string, string> Values { get; init; }

    /// <summary>Whether the document is deleted.</summary>
    public bool IsDeleted { get; init; }

    /// <summary>Folder the document is in (id from the Squidex <c>folders</c> schema), or null for the root.</summary>
    public string? FolderId { get; init; }

    /// <summary>Free keywords for finding the document (stored in the Squidex field <c>tags</c>), sorted.</summary>
    public IReadOnlyList<string> Keywords { get; init; } = [];

    /// <summary>
    /// Document number issued from a number series, or null. Once issued it never changes and is
    /// copied into every later entry.
    /// </summary>
    public string? DocumentNumber { get; init; }

    /// <summary>Code of the number series (Squidex <c>number-series</c>) the number comes from.</summary>
    public string? NumberSeries { get; init; }
    /// <summary>Rights granted on this document to users or roles (empty = only role rules apply).</summary>
    public IReadOnlyList<global::Docryx.AD.Access.AccessEntry> Access { get; init; } = [];

    // --- base audit fields, common to all document types ------------------------------

    /// <summary>When the document was created (founded) – copied unchanged into every entry.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Who created the document (display name).</summary>
    public required string CreatedBy { get; init; }

    /// <summary>When the content or metadata were last edited (equals <see cref="CreatedAt"/> until the first edit).</summary>
    public required DateTimeOffset ModifiedAt { get; init; }

    /// <summary>Who last edited the content or metadata (display name).</summary>
    public required string ModifiedBy { get; init; }

    /// <summary>When the document was deleted; null while it is not deleted.</summary>
    public DateTimeOffset? DeletedAt { get; init; }

    /// <summary>Who deleted the document; null while it is not deleted.</summary>
    public string? DeletedBy { get; init; }

    /// <summary>SHA-256 of the entry's canonical form (see <see cref="MetadataHasher"/>).</summary>
    public required string Hash { get; init; }
}
