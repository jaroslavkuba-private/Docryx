namespace Docryx.AD.Access;

/// <summary>
/// Level of access to a document. Levels are ordered: each level includes the ones below it
/// (<see cref="Delete"/> also allows editing and reading, and changing the document's rights).
/// </summary>
public enum AccessLevel
{
    /// <summary>No access; the document is not even listed.</summary>
    None = 0,

    /// <summary>Read content and metadata.</summary>
    Read = 1,

    /// <summary>Add content versions and change metadata.</summary>
    Edit = 2,

    /// <summary>Delete and restore, and change the rights of the document.</summary>
    Delete = 3,
}

/// <summary>Kind of principal a document right is granted to.</summary>
public enum PrincipalKind
{
    /// <summary>A single user (Squidex client id, e.g. <c>docryx:alice</c>).</summary>
    User,

    /// <summary>All users with a Docryx role (role code, e.g. <c>accounting</c>).</summary>
    Role,
}

/// <summary>A right on one document, granted to a user or a role.</summary>
/// <param name="Kind">User or role.</param>
/// <param name="Principal">User id or role code.</param>
/// <param name="Level">Granted level; <see cref="AccessLevel.None"/> explicitly denies access.</param>
public sealed record AccessEntry(PrincipalKind Kind, string Principal, AccessLevel Level);

/// <summary>Level a role has on documents of a type.</summary>
/// <param name="DocumentType">Document type code, or <c>*</c> for all types without their own rule.</param>
/// <param name="Level">The level.</param>
public sealed record AccessRule(string DocumentType, AccessLevel Level)
{
    /// <summary>The wildcard document type.</summary>
    public const string AnyType = "*";
}

/// <summary>A Docryx role: a named set of rules per document type.</summary>
public sealed class AccessRole
{
    /// <summary>Stable code, e.g. <c>accounting</c>.</summary>
    public required string Code { get; init; }

    /// <summary>Localized names: language → text.</summary>
    public IReadOnlyDictionary<string, string> Name { get; init; } = new Dictionary<string, string>();

    /// <summary>Inactive roles grant nothing.</summary>
    public bool IsActive { get; init; } = true;

    /// <summary>Rules per document type.</summary>
    public IReadOnlyList<AccessRule> Rules { get; init; } = [];
}

/// <summary>Docryx roles assigned to a user.</summary>
/// <param name="Principal">User id (Squidex client id).</param>
/// <param name="Roles">Role codes.</param>
public sealed record UserRoles(string Principal, IReadOnlyList<string> Roles);
