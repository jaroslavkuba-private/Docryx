namespace Docryx.AD.Access;

/// <summary>
/// Supplies Docryx roles and their assignment to users. The main implementation reads them
/// from the Squidex schemas <c>access-roles</c> and <c>access-users</c>.
/// </summary>
public interface IAccessPolicyProvider
{
    /// <summary>All roles (including inactive ones).</summary>
    Task<IReadOnlyList<AccessRole>> GetRolesAsync(CancellationToken ct = default);

    /// <summary>Role codes assigned to a user (empty when the user has no assignment).</summary>
    Task<IReadOnlyList<string>> GetUserRolesAsync(string principal, CancellationToken ct = default);
}

/// <summary>Roles and assignments from code or configuration (tests, offline demo).</summary>
public sealed class StaticAccessPolicyProvider(IEnumerable<AccessRole>? roles = null, IEnumerable<UserRoles>? users = null)
    : IAccessPolicyProvider
{
    private readonly IReadOnlyList<AccessRole> roles = roles?.ToList() ?? [];
    private readonly Dictionary<string, IReadOnlyList<string>> users =
        (users ?? []).ToDictionary(u => u.Principal, u => u.Roles, StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public Task<IReadOnlyList<AccessRole>> GetRolesAsync(CancellationToken ct = default) => Task.FromResult(roles);

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> GetUserRolesAsync(string principal, CancellationToken ct = default) =>
        Task.FromResult(users.TryGetValue(principal, out var r) ? r : (IReadOnlyList<string>)[]);
}
