using Microsoft.Extensions.Options;
using global::Squidex.ClientLibrary;

namespace Docryx.AD.Squidex;

/// <summary>The Squidex client of the DocryxAD service account, used to read roles and their assignment.</summary>
public sealed class SquidexServiceClient(IOptions<SquidexAuthOptions> options)
{
    private readonly Lazy<ISquidexClient> client = new(() =>
    {
        var o = options.Value;
        return new SquidexClient(new SquidexOptions
        {
            Url = o.Url,
            AppName = o.AppName,
            ClientId = SquidexAuthenticator.NormalizeClientId(o.ServiceClientId, o.AppName),
            ClientSecret = o.ServiceClientSecret,
            IgnoreSelfSignedCertificates = o.IgnoreSelfSignedCertificates,
        });
    });

    /// <summary>The shared client.</summary>
    public ISquidexClient Client => client.Value;
}
