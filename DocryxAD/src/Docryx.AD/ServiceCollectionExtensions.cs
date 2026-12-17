using Docryx.AD.Squidex;
using Microsoft.Extensions.DependencyInjection;

namespace Docryx.AD;

/// <summary>Dependency injection registration for DocryxAD.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers DocryxAD with Squidex as the identity source.
    /// </summary>
    public static IServiceCollection AddDocryxAD(this IServiceCollection services, Action<SquidexAuthOptions>? configure = null)
    {
        var builder = services.AddOptions<SquidexAuthOptions>();
        if (configure is not null)
        {
            builder.Configure(configure);
        }

        services.AddSingleton<IAccessControl, AccessControl>();
        services.AddSingleton<IDocryxAuthenticator, SquidexAuthenticator>();
        return services;
    }
}
