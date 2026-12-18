namespace Docryx.DMS.Model;

/// <summary>A folder of the document tree (Squidex schema <c>folders</c>).</summary>
public sealed class Folder
{
    /// <summary>Folder id (the Squidex content id).</summary>
    public required string Id { get; init; }

    /// <summary>Folder name as typed by the user (not translated).</summary>
    public required string Name { get; init; }

    /// <summary>Parent folder id, or null for a top-level folder.</summary>
    public string? ParentId { get; init; }

    /// <summary>Position among siblings (ascending, then by name).</summary>
    public int SortOrder { get; init; }
}
