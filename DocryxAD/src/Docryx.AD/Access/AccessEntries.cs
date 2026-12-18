namespace Docryx.AD.Access;

/// <summary>Helpers for lists of document rights (<see cref="AccessEntry"/>).</summary>
public static class AccessEntries
{
    /// <summary>Sorts rights: users before roles, then by principal (case-insensitive).</summary>
    public static IReadOnlyList<AccessEntry> Sort(IEnumerable<AccessEntry> rights) =>
        rights.OrderBy(e => e.Kind).ThenBy(e => e.Principal, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Whether two lists contain the same rights regardless of order.</summary>
    public static bool SetEquals(IEnumerable<AccessEntry> a, IEnumerable<AccessEntry> b) => Sort(a).SequenceEqual(Sort(b));

    /// <summary>
    /// Stable text form of one right, <c>Kind:Principal:Level</c> (e.g. <c>Role:accounting:Edit</c>).
    /// Used for hashing metadata, so it must never change.
    /// </summary>
    public static string ToCanonical(AccessEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return $"{entry.Kind}:{entry.Principal}:{entry.Level}";
    }

    /// <summary>Parses <c>none</c>/<c>read</c>/<c>edit</c>/<c>delete</c> (case-insensitive); anything else is none.</summary>
    public static AccessLevel ParseLevel(string? value) =>
        Enum.TryParse<AccessLevel>(value?.Trim(), ignoreCase: true, out var level) ? level : AccessLevel.None;

    /// <summary>Parses <c>user</c>/<c>role</c> (case-insensitive); anything else is user.</summary>
    public static PrincipalKind ParseKind(string? value) =>
        Enum.TryParse<PrincipalKind>(value?.Trim(), ignoreCase: true, out var kind) ? kind : PrincipalKind.User;
}
