using global::Squidex.ClientLibrary;
using Microsoft.Extensions.Options;

namespace Docryx.DMS.Squidex;

/// <summary>Creates the single Squidex client used by the DMS service account.</summary>
public sealed class SquidexClientFactory(IOptions<SquidexMetadataOptions> options)
{
    private readonly Lazy<ISquidexClient> client = new(() =>
    {
        var o = options.Value;
        return new SquidexClient(new SquidexOptions
        {
            Url = o.Url,
            AppName = o.AppName,
            ClientId = global::Docryx.AD.Squidex.SquidexAuthenticator.NormalizeClientId(o.ServiceClientId, o.AppName),
            ClientSecret = o.ServiceClientSecret,
            IgnoreSelfSignedCertificates = o.IgnoreSelfSignedCertificates,
        });
    });

    /// <summary>The shared client.</summary>
    public ISquidexClient Client => client.Value;
}
