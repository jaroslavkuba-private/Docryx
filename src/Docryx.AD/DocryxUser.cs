namespace Docryx.AD;

/// <summary>
/// An authenticated Docryx principal together with the permissions it was granted.
/// </summary>
/// <param name="Id">Stable identifier of the user (for Squidex: the client id).</param>
/// <param name="DisplayName">Human readable name shown in the UI and audit fields.</param>
/// <param name="Role">Role name as reported by the identity source.</param>
/// <param name="Permissions">Docryx permissions granted to the user.</param>
public sealed record DocryxUser(
    string Id,
    string DisplayName,
    string Role,
    IReadOnlySet<string> Permissions)
{
    /// <summary>Returns true when the user holds the given permission.</summary>
    public bool Has(string permission) => Permissions.Contains(permission);
}
