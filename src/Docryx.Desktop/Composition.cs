using Docryx.AD;
using Docryx.AD.Squidex;
using Docryx.DMS;
using Docryx.DMS.Mongo;
using Docryx.DMS.Squidex;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Docryx.Desktop;

/// <summary>
/// Builds the service container. Two modes are supported:
/// connected (Squidex + MongoDB from appsettings.json) and an in-memory demo mode
/// that needs no servers.
/// </summary>
public sealed class Composition
{
    private readonly IConfiguration configuration = LoadConfiguration();

    /// <summary>Reads appsettings.json and the untracked appsettings.Local.json (secrets, local overrides).</summary>
    public static IConfiguration LoadConfiguration() => new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("appsettings.json", optional: true)
        .AddJsonFile("appsettings.Local.json", optional: true)
        .Build();

    /// <summary>Services backed by Squidex and MongoDB.</summary>
    public IServiceProvider CreateConnected()
    {
        var services = new ServiceCollection();
        services.AddDocryxAD(o => configuration.GetSection(SquidexAuthOptions.SectionName).Bind(o));
        services.AddDocryxDms(
            mongo: o => configuration.GetSection(MongoOptions.SectionName).Bind(o),
            squidex: o => configuration.GetSection(SquidexMetadataOptions.SectionName).Bind(o),
            dms: o => configuration.GetSection(DmsOptions.SectionName).Bind(o));
        return services.BuildServiceProvider();
    }

    /// <summary>Services backed by in-memory stores; data is lost on exit.</summary>
    public IServiceProvider CreateDemo()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAccessControl, AccessControl>();
        services.AddDocryxDmsInMemory(o => configuration.GetSection(DmsOptions.SectionName).Bind(o));
        return services.BuildServiceProvider();
    }

    /// <summary>The user used in demo mode (all permissions).</summary>
    public static DocryxUser DemoUser { get; } = new("demo", "Demo", "Owner", DocryxPermissions.All);
}
