namespace Docryx.DMS.Model;

/// <summary>
/// An immutable, append-only metadata snapshot of a document. Entries are never updated
/// or deleted; a change produces a new entry that contains the full resulting set of values.
/// </summary>
public sealed class MetadataEntry
{
    /// <summary>Entry id (assigned by the metadata store, e.g. the Squidex content id).</summary>
    public required string Id { get; init; }

    /// <summary>Document the entry belongs to.</summary>
    public required string DocumentId { get; init; }

    /// <summary>Metadata values (key → value).</summary>
    public required IReadOnlyDictionary<string, string> Values { get; init; }

    /// <summary>When the entry was written.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Who wrote the entry.</summary>
    public required string CreatedBy { get; init; }
}
