namespace Docryx.AD;

/// <summary>
/// Credentials entered by the user when signing in.
/// </summary>
/// <param name="ClientId">Login name. For the Squidex provider this is a Squidex app client id.</param>
/// <param name="ClientSecret">Secret belonging to <paramref name="ClientId"/>.</param>
public sealed record DocryxCredentials(string ClientId, string ClientSecret)
{
    /// <inheritdoc />
    public override string ToString() => $"DocryxCredentials {{ ClientId = {ClientId} }}"; // never print the secret
}
