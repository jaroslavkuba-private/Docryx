using Docryx.AD.Access;
using Docryx.AD.Squidex;
using Microsoft.Extensions.DependencyInjection;

namespace Docryx.AD;

/// <summary>Dependency injection registration for DocryxAD.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers DocryxAD with Squidex as the identity source: sign-in (<see cref="IDocryxAuthenticator"/>),
    /// permission checks (<see cref="IAccessControl"/>), Docryx roles read from Squidex
    /// (<see cref="IAccessPolicyProvider"/>) and document rights (<see cref="IDocumentAuthorizer"/>).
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
        services.AddSingleton<SquidexServiceClient>();
        services.AddSingleton<IAccessPolicyProvider>(sp =>
            new SquidexAccessPolicyProvider(() => sp.GetRequiredService<SquidexServiceClient>().Client));
        services.AddSingleton<IDocumentAuthorizer, DocumentAuthorizer>();
        return services;
    }

    /// <summary>
    /// Registers DocryxAD without servers (tests, offline demo): roles and their assignment come from
    /// code; there is no sign-in, the host creates the <see cref="DocryxUser"/> itself.
    /// </summary>
    public static IServiceCollection AddDocryxADInMemory(
        this IServiceCollection services, IEnumerable<AccessRole>? roles = null, IEnumerable<UserRoles>? users = null)
    {
        services.AddSingleton<IAccessControl, AccessControl>();
        services.AddSingleton<IAccessPolicyProvider>(new StaticAccessPolicyProvider(roles, users));
        services.AddSingleton<IDocumentAuthorizer, DocumentAuthorizer>();
        return services;
    }
}
