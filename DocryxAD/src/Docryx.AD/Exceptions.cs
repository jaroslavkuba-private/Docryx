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
