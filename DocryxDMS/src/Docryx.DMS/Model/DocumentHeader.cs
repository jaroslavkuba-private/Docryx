namespace Docryx.DMS.Model;

/// <summary>
/// The document record. It never contains content or metadata itself; instead it points
/// to the current row of the document's version series. Title, type and the deleted flag are
/// denormalized copies of the current metadata entry, kept for fast listing.
/// </summary>
public sealed class DocumentHeader
{
    /// <summary>Generated document id.</summary>
    public required string Id { get; init; }

    /// <summary>Human readable title.</summary>
    public required string Title { get; init; }

    /// <summary>Code of the document type from the fixed list (Squidex schema <c>document-types</c>), e.g. "contract".</summary>
    public required string DocumentType { get; init; }

    /// <summary>
    /// Data dictionary (Squidex schema) holding the document's metadata entries. Fixed when the
    /// document is created; null for documents created before dictionaries existed (default dictionary).
    /// </summary>
    public string? DataDictionary { get; init; }

    /// <summary>Whether the document is (soft) deleted in its current version.</summary>
    public bool IsDeleted { get; init; }

    /// <summary>Folder of the document (denormalized from the metadata entry), or null for the root.</summary>
    public string? FolderId { get; init; }

    /// <summary>Document number issued from a number series (e.g. <c>FAV2026_00005</c>), or null (denormalized).</summary>
    public string? DocumentNumber { get; init; }

    /// <summary>Code of the number series the document number comes from, or null.</summary>
    public string? NumberSeries { get; init; }

    /// <summary>Keywords (denormalized from the metadata entry).</summary>
    public IReadOnlyList<string> Keywords { get; init; } = [];

    /// <summary>
    /// Title and keywords folded for searching (lower case, no diacritics; see <see cref="SearchFolding"/>).
    /// Maintained by the repository.
    /// </summary>
    public string SearchKey { get; init; } = string.Empty;

    /// <summary>Rights on the document (denormalized from the metadata entry), used to filter lists.</summary>
    public IReadOnlyList<global::Docryx.AD.Access.AccessEntry> Access { get; init; } = [];

    /// <summary>Highest version number allocated so far (used to generate the ascending series).</summary>
    public long LastVersion { get; init; }

    /// <summary>Pointer to the current row of the version series (0 = no version yet).</summary>
    public long CurrentVersion { get; init; }

    /// <summary>Content id of the current version (denormalized for fast direct access).</summary>
    public string? CurrentContentId { get; init; }

    /// <summary>Metadata entry id of the current version (denormalized).</summary>
    public string? CurrentMetadataId { get; init; }

    /// <summary>When the document was created.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Who created the document.</summary>
    public required string CreatedBy { get; init; }

    /// <summary>When the current pointer was last moved.</summary>
    public DateTimeOffset ModifiedAt { get; init; }

    /// <summary>Who moved the current pointer last.</summary>
    public required string ModifiedBy { get; init; }
}
