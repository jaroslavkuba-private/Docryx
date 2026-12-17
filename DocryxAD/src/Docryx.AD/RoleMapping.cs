namespace Docryx.AD;

/// <summary>
/// Maps role names coming from the identity source to Docryx permissions.
/// Role names are compared case-insensitively.
/// </summary>
public sealed class RoleMapping
{
    private readonly Dictionary<string, HashSet<string>> roles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Default mapping for the built-in Squidex app roles
    /// (Owner, Developer, Editor, Reader).
    /// </summary>
    public static RoleMapping SquidexDefaults()
    {
        var mapping = new RoleMapping();
        mapping.Map("Owner", DocryxPermissions.All);
        mapping.Map("Developer", DocryxPermissions.All);
        mapping.Map("Editor",
        [
            DocryxPermissions.DocumentsRead,
            DocryxPermissions.DocumentsWrite,
            DocryxPermissions.MetadataWrite,
            DocryxPermissions.ContentRead,
        ]);
        mapping.Map("Reader",
        [
            DocryxPermissions.DocumentsRead,
            DocryxPermissions.ContentRead,
        ]);
        return mapping;
    }

    /// <summary>Assigns (replaces) the permissions of a role.</summary>
    public RoleMapping Map(string role, IEnumerable<string> permissions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        roles[role] = new HashSet<string>(permissions, StringComparer.Ordinal);
        return this;
    }

    /// <summary>Returns the permissions of a role; unknown roles get no permissions.</summary>
    public IReadOnlySet<string> Resolve(string? role) =>
        role is not null && roles.TryGetValue(role, out var permissions)
            ? permissions
            : new HashSet<string>();
}
