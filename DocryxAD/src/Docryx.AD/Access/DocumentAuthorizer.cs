namespace Docryx.AD.Access;

/// <summary>
/// Decides what a user may do with a document. Modules (such as DocryxDMS) only pass the document
/// type and the rights stored with the document; roles, their rules and their assignment to users
/// are resolved here from the <see cref="IAccessPolicyProvider"/>.
/// </summary>
public interface IDocumentAuthorizer
{
    /// <summary>The access level of <paramref name="user"/> to a document (see <see cref="DocumentAccess.Evaluate"/>).</summary>
    /// <param name="user">The signed-in user.</param>
    /// <param name="documentType">Document type code.</param>
    /// <param name="rights">Rights granted on the document itself (empty for a new document).</param>
    /// <param name="ct">Cancellation.</param>
    Task<AccessLevel> GetLevelAsync(DocryxUser user, string documentType, IReadOnlyList<AccessEntry> rights, CancellationToken ct = default);

    /// <summary>
    /// Returns the level of the user, or throws <see cref="DocryxAccessDeniedException"/> when it is below
    /// <paramref name="required"/>. <paramref name="what"/> describes the target in the error (e.g. <c>document 'x'</c>).
    /// </summary>
    Task<AccessLevel> DemandAsync(
        DocryxUser user, string documentType, IReadOnlyList<AccessEntry> rights, AccessLevel required, string what, CancellationToken ct = default);

    /// <summary>
    /// Validates rights before they are stored: principals must be set, roles must exist
    /// (<see cref="UnknownAccessRoleException"/>). Returns them deduplicated (last entry for the same
    /// principal wins), with role codes as defined and sorted, so equal sets compare equal.
    /// </summary>
    Task<IReadOnlyList<AccessEntry>> NormalizeAsync(IEnumerable<AccessEntry>? rights, CancellationToken ct = default);

    /// <summary>All Docryx roles, including inactive ones (for choosing a role in document rights).</summary>
    Task<IReadOnlyList<AccessRole>> GetRolesAsync(CancellationToken ct = default);
}

/// <summary>Default <see cref="IDocumentAuthorizer"/> backed by an <see cref="IAccessPolicyProvider"/>.</summary>
public sealed class DocumentAuthorizer(IAccessPolicyProvider policy) : IDocumentAuthorizer
{
    /// <inheritdoc />
    public async Task<AccessLevel> GetLevelAsync(
        DocryxUser user, string documentType, IReadOnlyList<AccessEntry> rights, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.Has(DocryxPermissions.AccessManage))
        {
            return AccessLevel.Delete; // administrators: no need to load roles
        }

        var userRoles = await policy.GetUserRolesAsync(user.Id, ct);
        var roles = userRoles.Count == 0 ? [] : await policy.GetRolesAsync(ct);
        return DocumentAccess.Evaluate(user, userRoles, roles, documentType, rights);
    }

    /// <inheritdoc />
    public async Task<AccessLevel> DemandAsync(
        DocryxUser user, string documentType, IReadOnlyList<AccessEntry> rights, AccessLevel required, string what, CancellationToken ct = default)
    {
        var level = await GetLevelAsync(user, documentType, rights, ct);
        DocumentAccess.Demand(user, level, required, what);
        return level;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AccessEntry>> NormalizeAsync(IEnumerable<AccessEntry>? rights, CancellationToken ct = default)
    {
        var result = new Dictionary<(PrincipalKind, string), AccessEntry>();
        IReadOnlyList<AccessRole>? roles = null;
        foreach (var entry in rights ?? [])
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.Principal);
            var principal = entry.Principal.Trim();
            if (entry.Kind == PrincipalKind.Role)
            {
                roles ??= await policy.GetRolesAsync(ct);
                principal = roles.FirstOrDefault(r => string.Equals(r.Code, principal, StringComparison.OrdinalIgnoreCase))?.Code
                    ?? throw new UnknownAccessRoleException(principal, roles.Select(r => r.Code));
            }

            result[(entry.Kind, principal.ToLowerInvariant())] = entry with { Principal = principal };
        }

        return AccessEntries.Sort(result.Values);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AccessRole>> GetRolesAsync(CancellationToken ct = default) => policy.GetRolesAsync(ct);
}
