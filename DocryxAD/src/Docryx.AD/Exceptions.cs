namespace Docryx.AD;

/// <summary>Raised when credentials cannot be verified.</summary>
public sealed class DocryxAuthenticationException(string message, Exception? inner = null)
    : Exception(message, inner);

/// <summary>Raised when an authenticated user lacks a required permission.</summary>
public sealed class DocryxAccessDeniedException(string userId, string permission)
    : Exception($"User '{userId}' does not have permission '{permission}'.")
{
    /// <summary>The user that was denied.</summary>
    public string UserId { get; } = userId;

    /// <summary>The permission that was missing.</summary>
    public string Permission { get; } = permission;
}

/// <summary>Raised when document rights name a Docryx role that does not exist.</summary>
public sealed class UnknownAccessRoleException(string code, IEnumerable<string> known)
    : ArgumentException($"'{code}' is not a Docryx role. Known roles: {string.Join(", ", known)}.")
{
    /// <summary>The rejected role code.</summary>
    public string Code { get; } = code;
}
