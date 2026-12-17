using Microsoft.Extensions.Options;
using global::Squidex.ClientLibrary;

namespace Docryx.AD.Squidex;

/// <summary>
/// Authenticates users with Squidex app clients.
/// </summary>
/// <remarks>
/// Each Docryx user corresponds to a client of the Squidex app (Settings → Clients).
/// The client's Squidex role (Owner/Developer/Editor/Reader) is translated to Docryx
/// permissions through <see cref="SquidexAuthOptions.Roles"/>. This is the starting
/// point agreed for Docryx; the <see cref="IDocryxAuthenticator"/> abstraction allows a
/// different identity source later.
/// </remarks>
public sealed class SquidexAuthenticator(IOptions<SquidexAuthOptions> options) : IDocryxAuthenticator
{
    private readonly SquidexAuthOptions options = options.Value;

    /// <inheritdoc />
    public async Task<DocryxUser> AuthenticateAsync(DocryxCredentials credentials, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(credentials);

        if (string.IsNullOrWhiteSpace(credentials.ClientId) || string.IsNullOrWhiteSpace(credentials.ClientSecret))
        {
            throw new DocryxAuthenticationException("Client id and secret are required.");
        }

        var client = new SquidexClient(new SquidexOptions
        {
            Url = options.Url,
            AppName = options.AppName,
            ClientId = credentials.ClientId,
            ClientSecret = credentials.ClientSecret,
            IgnoreSelfSignedCertificates = options.IgnoreSelfSignedCertificates,
        });

        AppDto app;
        try
        {
            // Obtains a token with the client credentials and reads the app as that client,
            // which tells us the client's role and permissions inside the app.
            app = await client.Apps.GetAppAsync(ct);
        }
        catch (Exception ex) when (ex is SquidexException or HttpRequestException or InvalidOperationException)
        {
            throw new DocryxAuthenticationException("Squidex rejected the credentials or is unreachable.", ex);
        }

        return ToUser(credentials.ClientId, app.RoleName, options.Roles);
    }

    /// <summary>Builds a <see cref="DocryxUser"/> from a Squidex client and its role.</summary>
    public static DocryxUser ToUser(string clientId, string? roleName, RoleMapping roles)
    {
        // Squidex client ids have the form "{app}:{client}"; show only the client part.
        var separator = clientId.IndexOf(':', StringComparison.Ordinal);
        var displayName = separator >= 0 ? clientId[(separator + 1)..] : clientId;

        return new DocryxUser(clientId, displayName, roleName ?? string.Empty, roles.Resolve(roleName));
    }
}
