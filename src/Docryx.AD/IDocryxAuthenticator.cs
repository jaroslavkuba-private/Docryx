namespace Docryx.AD;

/// <summary>
/// Verifies credentials against an identity source and returns the resulting <see cref="DocryxUser"/>.
/// The first implementation delegates to Squidex; other sources (e.g. Active Directory, Entra ID)
/// can be added later without touching the rest of the system.
/// </summary>
public interface IDocryxAuthenticator
{
    /// <summary>
    /// Authenticates the given credentials.
    /// </summary>
    /// <exception cref="DocryxAuthenticationException">The credentials were rejected.</exception>
    Task<DocryxUser> AuthenticateAsync(DocryxCredentials credentials, CancellationToken ct = default);
}
