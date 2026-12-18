namespace Docryx.DMS.Model;

/// <summary>
/// What happened to a document. Every action, including deletion, is recorded as a new
/// metadata entry and a new version; nothing is ever updated in place or physically removed.
/// </summary>
public enum DocumentAction
{
    /// <summary>The document was created (first content and metadata).</summary>
    Created = 0,

    /// <summary>A new content was added; it replaces the previous content as current.</summary>
    ContentAdded = 1,

    /// <summary>Title, type or metadata values were changed.</summary>
    MetadataChanged = 2,

    /// <summary>The document was marked as deleted (soft delete; content and history stay).</summary>
    Deleted = 3,

    /// <summary>A deleted document was restored.</summary>
    Restored = 4,
}

/// <summary>
/// One immutable row of a document's version series. Numbers ascend 1, 2, 3, …;
/// every row references exactly one content and one metadata entry and records their hashes,
/// so tampering with either store can be detected (<see cref="DocumentService.VerifyAsync"/>).
/// </summary>
public sealed class DocumentVersion
{
    /// <summary>Generated row id.</summary>
    public required string Id { get; init; }

    /// <summary>Owning document.</summary>
    public required string DocumentId { get; init; }

    /// <summary>Position in the ascending series, starting at 1.</summary>
    public required long Number { get; init; }

    /// <summary>What happened in this version.</summary>
    public DocumentAction Action { get; init; }

    /// <summary>Current content after this version (immutable, stored in MongoDB/GridFS).</summary>
    public required string ContentId { get; init; }

    /// <summary>SHA-256 of the content bytes, copied here for verification.</summary>
    public required string ContentSha256 { get; init; }

    /// <summary>Metadata entry (Squidex) written for this version.</summary>
    public required string MetadataId { get; init; }

    /// <summary>Hash of the metadata entry, copied here so changes in Squidex can be detected.</summary>
    public required string MetadataHash { get; init; }

    /// <summary>Title after this version (denormalized from the metadata entry).</summary>
    public required string Title { get; init; }

    /// <summary>Document type code after this version (denormalized).</summary>
    public required string DocumentType { get; init; }

    /// <summary>Whether the document is deleted after this version.</summary>
    public bool IsDeleted { get; init; }

    /// <summary>Folder of the document (denormalized from the metadata entry), or null for the root.</summary>
    public string? FolderId { get; init; }

    /// <summary>Document number issued from a number series (e.g. <c>FAV2026_00005</c>), or null.</summary>
    public string? DocumentNumber { get; init; }

    /// <summary>Code of the number series the document number comes from, or null.</summary>
    public string? NumberSeries { get; init; }

    /// <summary>Keywords (denormalized from the metadata entry).</summary>
    public IReadOnlyList<string> Keywords { get; init; } = [];

    /// <summary>Rights on the document (denormalized from the metadata entry), used to filter lists.</summary>
    public IReadOnlyList<global::Docryx.AD.Access.AccessEntry> Access { get; init; } = [];

    /// <summary>Reason or comment entered by the actor.</summary>
    public string? Comment { get; init; }

    /// <summary>When the version was written (UTC).</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Who wrote the version (user id).</summary>
    public required string CreatedBy { get; init; }
}
