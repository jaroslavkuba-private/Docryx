namespace Docryx.DMS.Model;

/// <summary>What changed in a version compared to the previous one.</summary>
public enum VersionChange
{
    /// <summary>First version of the document (content and metadata).</summary>
    Created = 0,

    /// <summary>New content, metadata carried over.</summary>
    Content = 1,

    /// <summary>New metadata entry, content carried over.</summary>
    Metadata = 2,
}

/// <summary>
/// One immutable row of a document's version series. Numbers ascend 1, 2, 3, …
/// and every row references exactly one content and one metadata entry.
/// </summary>
public sealed class DocumentVersion
{
    /// <summary>Generated row id.</summary>
    public required string Id { get; init; }

    /// <summary>Owning document.</summary>
    public required string DocumentId { get; init; }

    /// <summary>Position in the ascending series, starting at 1.</summary>
    public required long Number { get; init; }

    /// <summary>Content stored in MongoDB for this version.</summary>
    public required string ContentId { get; init; }

    /// <summary>Metadata entry (Squidex) valid for this version.</summary>
    public required string MetadataId { get; init; }

    /// <summary>Kind of change that produced this row.</summary>
    public VersionChange Change { get; init; }

    /// <summary>Optional comment entered by the author.</summary>
    public string? Comment { get; init; }

    /// <summary>When the row was written.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Who wrote the row.</summary>
    public required string CreatedBy { get; init; }
}
