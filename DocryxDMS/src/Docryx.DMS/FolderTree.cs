using Docryx.DMS.Model;

namespace Docryx.DMS;

/// <summary>Read-only view of the folder tree with lookup helpers.</summary>
public sealed class FolderTree
{
    private readonly Dictionary<string, Folder> byId;
    private readonly ILookup<string, Folder> byParent;

    /// <summary>Builds the tree; folders whose parent does not exist are treated as top-level.</summary>
    public FolderTree(IEnumerable<Folder> folders)
    {
        byId = folders.ToDictionary(f => f.Id, StringComparer.Ordinal);
        byParent = byId.Values
            .OrderBy(f => f.SortOrder).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToLookup(f => f.ParentId is { } p && byId.ContainsKey(p) ? p : string.Empty, StringComparer.Ordinal);
    }

    /// <summary>All folders.</summary>
    public IReadOnlyCollection<Folder> All => byId.Values;

    /// <summary>Finds a folder by id, or null.</summary>
    public Folder? Find(string? id) => id is not null && byId.TryGetValue(id, out var f) ? f : null;

    /// <summary>Direct subfolders of <paramref name="parentId"/> (null = top level), ordered.</summary>
    public IReadOnlyList<Folder> Children(string? parentId) => byParent[parentId ?? string.Empty].ToList();

    /// <summary>Path of a folder, e.g. <c>Accounting / 2026</c>; empty for null.</summary>
    public string PathOf(string? id, string separator = " / ")
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var f = Find(id); f is not null && seen.Add(f.Id); f = Find(f.ParentId))
        {
            names.Add(f.Name);
        }

        names.Reverse();
        return string.Join(separator, names);
    }
}

/// <summary>Raised when a folder id does not exist.</summary>
public sealed class FolderNotFoundException(string folderId) : ArgumentException($"Folder '{folderId}' was not found.")
{
    /// <summary>The missing folder id.</summary>
    public string FolderId { get; } = folderId;
}

/// <summary>Raised when deleting a folder that still has subfolders or documents.</summary>
public sealed class FolderNotEmptyException(string folderId)
    : InvalidOperationException($"Folder '{folderId}' is not empty.")
{
    /// <summary>The folder id.</summary>
    public string FolderId { get; } = folderId;
}

/// <summary>Raised when a sibling folder already has the name.</summary>
public sealed class FolderNameTakenException(string name) : ArgumentException($"A folder named '{name}' already exists here.")
{
    /// <summary>The name.</summary>
    public string Name { get; } = name;
}
