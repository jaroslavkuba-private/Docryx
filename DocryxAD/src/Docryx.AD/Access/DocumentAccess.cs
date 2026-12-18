namespace Docryx.AD.Access;

/// <summary>
/// Computes the access level of a user to a document. Order of precedence:
/// <list type="number">
/// <item>Administrators (permission <see cref="DocryxPermissions.AccessManage"/>, Squidex Owner/Developer) have <see cref="AccessLevel.Delete"/>.</item>
/// <item>A right on the document granted to the user himself decides (it can also deny with <see cref="AccessLevel.None"/>).</item>
/// <item>Otherwise rights on the document granted to the user's roles decide (highest wins).</item>
/// <item>Otherwise the user's roles decide through their rules for the document type
///   (a rule for the type beats the <c>*</c> rule of the same role; highest across roles wins).</item>
/// <item>A user without any Docryx role falls back to his Squidex role: Editor = edit, Reader = read.</item>
/// </list>
/// </summary>
public static class DocumentAccess
{
    /// <summary>Evaluates the level.</summary>
    /// <param name="user">The user.</param>
    /// <param name="userRoles">Docryx role codes of the user.</param>
    /// <param name="roles">All roles (inactive ones are ignored).</param>
    /// <param name="documentType">Document type code.</param>
    /// <param name="documentRights">Rights granted on the document itself.</param>
    public static AccessLevel Evaluate(
        DocryxUser user,
        IReadOnlyCollection<string> userRoles,
        IReadOnlyList<AccessRole> roles,
        string documentType,
        IReadOnlyList<AccessEntry> documentRights)
    {
        if (user.Has(DocryxPermissions.AccessManage))
        {
            return AccessLevel.Delete;
        }

        var own = documentRights.Where(e => e.Kind == PrincipalKind.User && IsUser(user, e.Principal)).ToList();
        if (own.Count > 0)
        {
            return own.Max(e => e.Level);
        }

        var byRole = documentRights.Where(e => e.Kind == PrincipalKind.Role && userRoles.Contains(e.Principal, StringComparer.OrdinalIgnoreCase)).ToList();
        if (byRole.Count > 0)
        {
            return byRole.Max(e => e.Level);
        }

        if (userRoles.Count == 0)
        {
            return Baseline(user);
        }

        var level = AccessLevel.None;
        foreach (var role in roles.Where(r => r.IsActive && userRoles.Contains(r.Code, StringComparer.OrdinalIgnoreCase)))
        {
            var rule = role.Rules.FirstOrDefault(r => string.Equals(r.DocumentType, documentType, StringComparison.OrdinalIgnoreCase))
                ?? role.Rules.FirstOrDefault(r => r.DocumentType == AccessRule.AnyType);
            if (rule is not null && rule.Level > level)
            {
                level = rule.Level;
            }
        }

        return level;
    }

    /// <summary>Whether <paramref name="principal"/> names the user: the full client id (<c>docryx:alice</c>) or just the client name (<c>alice</c>).</summary>
    public static bool IsUser(DocryxUser user, string principal)
    {
        var name = user.Id[(user.Id.IndexOf(':', StringComparison.Ordinal) + 1)..];
        return string.Equals(principal, user.Id, StringComparison.OrdinalIgnoreCase)
            || string.Equals(principal, name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Level of a user without Docryx roles, from the Squidex role permissions.</summary>
    public static AccessLevel Baseline(DocryxUser user) =>
        user.Has(DocryxPermissions.DocumentsDelete) ? AccessLevel.Delete
        : user.Has(DocryxPermissions.DocumentsWrite) ? AccessLevel.Edit
        : user.Has(DocryxPermissions.DocumentsRead) ? AccessLevel.Read
        : AccessLevel.None;

    /// <summary>Throws <see cref="DocryxAccessDeniedException"/> when <paramref name="actual"/> is below <paramref name="required"/>.</summary>
    public static void Demand(DocryxUser user, AccessLevel actual, AccessLevel required, string what)
    {
        if (actual < required)
        {
            throw new DocryxAccessDeniedException(user.Id, $"{required.ToString().ToLowerInvariant()} on {what}");
        }
    }
}
