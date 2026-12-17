using Docryx.DMS.Model;

namespace Docryx.DMS;

/// <summary>
/// Validated, ordered view of a reference list (codes unique, case-insensitive).
/// </summary>
public sealed class ReferenceCatalog
{
    private readonly Dictionary<string, ReferenceItem> byCode = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Creates the catalog; throws when a code is empty or duplicated.</summary>
    public ReferenceCatalog(string listName, IEnumerable<ReferenceItem> items)
    {
        ListName = listName;
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Code))
            {
                throw new InvalidOperationException($"An entry of '{listName}' has an empty code.");
            }

            if (!byCode.TryAdd(item.Code.Trim(), item))
            {
                throw new InvalidOperationException($"Code '{item.Code}' is defined twice in '{listName}'.");
            }
        }

        All = byCode.Values.OrderBy(i => i.SortOrder).ThenBy(i => i.Code, StringComparer.Ordinal).ToList();
        Active = All.Where(i => i.IsActive).ToList();
    }

    /// <summary>Name of the list, used in error messages.</summary>
    public string ListName { get; }

    /// <summary>All entries, ordered.</summary>
    public IReadOnlyList<ReferenceItem> All { get; }

    /// <summary>Active entries, ordered.</summary>
    public IReadOnlyList<ReferenceItem> Active { get; }

    /// <summary>Finds an entry by code, or null.</summary>
    public ReferenceItem? Find(string? code) =>
        code is not null && byCode.TryGetValue(code.Trim(), out var item) ? item : null;

    /// <summary>Returns the active entry with the given code or throws <see cref="UnknownReferenceException"/>.</summary>
    public ReferenceItem RequireActive(string? code) =>
        Find(code) is { IsActive: true } item
            ? item
            : throw new UnknownReferenceException(ListName, code, Active.Select(i => i.Code));
}

/// <summary>Raised when a code is not an active entry of a reference list.</summary>
public sealed class UnknownReferenceException(string listName, string? code, IEnumerable<string> allowed)
    : ArgumentException($"'{code}' is not an active entry of '{listName}'. Allowed: {string.Join(", ", allowed)}.")
{
    /// <summary>The list that was checked.</summary>
    public string ListName { get; } = listName;

    /// <summary>The rejected code.</summary>
    public string? Code { get; } = code;
}
