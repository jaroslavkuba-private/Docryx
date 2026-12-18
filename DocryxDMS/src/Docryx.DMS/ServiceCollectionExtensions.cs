using Docryx.DMS.Abstractions;
using Docryx.DMS.InMemory;
using Docryx.DMS.Mongo;
using Docryx.DMS.Squidex;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Docryx.DMS;

/// <summary>Dependency injection registration for DocryxDMS.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers DocryxDMS with MongoDB for headers, versions and content, and Squidex
    /// for metadata. Requires DocryxAD (<c>AddDocryxAD</c>) for access control.
    /// </summary>
    public static IServiceCollection AddDocryxDms(
        this IServiceCollection services,
        Action<MongoOptions>? mongo = null,
        Action<SquidexMetadataOptions>? squidex = null,
        Action<DmsOptions>? dms = null)
    {
        Configure(services, mongo);
        Configure(services, squidex);
        Configure(services, dms);

        services.AddSingleton<MongoContext>();
        services.AddSingleton<SquidexClientFactory>();
        services.AddSingleton<IReferenceDataProvider>(sp => new SquidexReferenceDataProvider(
            sp.GetRequiredService<SquidexClientFactory>(),
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<SquidexMetadataOptions>>()));
        services.AddSingleton<IDataDictionaryProvider>(sp => new SquidexDataDictionaryProvider(
            sp.GetRequiredService<SquidexClientFactory>(), sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<SquidexMetadataOptions>>()));
        services.AddSingleton<IDocumentRepository, MongoDocumentRepository>();
        services.AddSingleton<IContentStore, MongoContentStore>();
        services.AddSingleton<IMetadataStore, SquidexMetadataStore>();
        services.TryAddSingleton<global::Docryx.AD.Access.IAccessPolicyProvider>(sp =>
            new global::Docryx.AD.Squidex.SquidexAccessPolicyProvider(() => sp.GetRequiredService<SquidexClientFactory>().Client));
        services.AddSingleton<IFolderStore>(sp => new SquidexFolderStore(
            sp.GetRequiredService<SquidexClientFactory>(),
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<SquidexMetadataOptions>>()));
        services.AddSingleton<INumberSeriesStore>(sp => new SquidexNumberSeriesStore(
            sp.GetRequiredService<SquidexClientFactory>(),
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<SquidexMetadataOptions>>()));
        services.AddSingleton<INumberCounterStore, MongoNumberCounterStore>();
        services.AddSingleton<Structures.IContentStructureProvider>(sp => new SquidexContentStructureProvider(
            sp.GetRequiredService<SquidexClientFactory>(),
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<SquidexMetadataOptions>>()));
        services.AddSingleton<Lookups.ILookupProvider>(sp => new SquidexLookupProvider(
            sp.GetRequiredService<SquidexClientFactory>(),
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<SquidexMetadataOptions>>()));
        services.AddSingleton<Lookups.LookupService>();
        services.AddSingleton<Settings.ISettingsStore, SquidexSettingsStore>();
        services.AddSingleton<Settings.SettingsService>();
        services.AddSingleton<DocumentService>();
        services.AddSingleton<Structures.StructuredDocumentService>();
        return services;
    }

    /// <summary>
    /// Registers DocryxDMS with in-memory stores (tests, offline demo). Nothing is persisted.
    /// </summary>
    public static IServiceCollection AddDocryxDmsInMemory(this IServiceCollection services, Action<DmsOptions>? dms = null)
    {
        Configure(services, dms);

        services.AddSingleton<IDocumentRepository, InMemoryDocumentRepository>();
        services.AddSingleton<IContentStore, InMemoryContentStore>();
        services.AddSingleton<IMetadataStore, InMemoryMetadataStore>();
        services.AddSingleton<IFolderStore, InMemoryFolderStore>();
        services.TryAddSingleton<global::Docryx.AD.Access.IAccessPolicyProvider>(new global::Docryx.AD.Access.StaticAccessPolicyProvider());
        services.AddSingleton<IReferenceDataProvider, ConfiguredReferenceDataProvider>();
        services.AddSingleton<IDataDictionaryProvider, ConfiguredDataDictionaryProvider>();
        services.AddSingleton<INumberSeriesStore>(sp => new InMemoryNumberSeriesStore(
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<DmsOptions>>().Value.NumberSeries is { Count: > 0 } configured
                ? configured
                : ConfiguredReferenceDataProvider.DefaultNumberSeries));
        services.AddSingleton<INumberCounterStore, InMemoryNumberCounterStore>();
        services.AddSingleton<Structures.IContentStructureProvider, Structures.ConfiguredContentStructureProvider>();
        services.AddSingleton<Lookups.ILookupProvider, Lookups.ConfiguredLookupProvider>();
        services.AddSingleton<Lookups.LookupService>();
        services.AddSingleton<Settings.ISettingsStore>(new Settings.InMemorySettingsStore());
        services.AddSingleton<Settings.SettingsService>();
        services.AddSingleton<DocumentService>();
        services.AddSingleton<Structures.StructuredDocumentService>();
        return services;
    }

    private static void Configure<T>(IServiceCollection services, Action<T>? configure)
        where T : class
    {
        var builder = services.AddOptions<T>();
        if (configure is not null)
        {
            builder.Configure(configure);
        }
    }
}
