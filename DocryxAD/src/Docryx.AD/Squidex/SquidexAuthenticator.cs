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

        var clientId = NormalizeClientId(credentials.ClientId, options.AppName);
        var client = new SquidexClient(new SquidexOptions
        {
            Url = options.Url,
            AppName = options.AppName,
            ClientId = clientId,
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
        catch (Exception ex) when (ex is SquidexException or HttpRequestException or InvalidOperationException or System.Security.SecurityException)
        {
            throw new DocryxAuthenticationException($"Squidex at {options.Url} rejected the credentials or is unreachable: {ex.Message}", ex);
        }

        var roleName = app.RoleName;
        if (string.IsNullOrWhiteSpace(roleName))
        {
            // Some Squidex versions do not fill the role for client tokens; read it from the client list
            // (allowed for the roles Owner and Developer).
            roleName = await TryGetClientRoleAsync(client, clientId, ct);
        }

        return ToUser(clientId, roleName, options.Roles);
    }

    private static async Task<string?> TryGetClientRoleAsync(SquidexClient client, string clientId, CancellationToken ct)
    {
        var name = clientId[(clientId.IndexOf(':', StringComparison.Ordinal) + 1)..];
        try
        {
            var clients = await client.Apps.GetClientsAsync(ct);
            return clients.Items.FirstOrDefault(c => string.Equals(c.Id, name, StringComparison.Ordinal)
                || string.Equals(c.Id, clientId, StringComparison.Ordinal))?.Role;
        }
        catch (SquidexException)
        {
            return null;
        }
    }

    /// <summary>
    /// Squidex app client ids have the form <c>{app}:{client}</c>. Users often type only the
    /// client name (as shown in the Squidex UI), so the app prefix is added when missing.
    /// </summary>
    public static string NormalizeClientId(string clientId, string appName)
    {
        var trimmed = clientId.Trim();
        return trimmed.Contains(':', StringComparison.Ordinal) ? trimmed : $"{appName}:{trimmed}";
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
