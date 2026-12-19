using System.Globalization;
using System.Text.Json.Nodes;
using Docryx.AD;
using Docryx.AD.Access;
using Docryx.AD.Squidex;
using Docryx.DMS;
using Docryx.DMS.Model;
using Docryx.DMS.Mongo;
using Docryx.DMS.Squidex;
using Docryx.DMS.Structures;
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

        // Sample Docryx role for the demo: edit invoices, read everything else.
        services.AddSingleton<IAccessPolicyProvider>(new StaticAccessPolicyProvider(
        [
            new AccessRole
            {
                Code = "accounting",
                Name = new Dictionary<string, string> { ["en"] = "Accounting", ["cs"] = "Účetní" },
                Rules = [new AccessRule("invoice-received", AccessLevel.Edit), new AccessRule(AccessRule.AnyType, AccessLevel.Read)],
            },
        ]));
        services.AddDocryxDmsInMemory(o => configuration.GetSection(DmsOptions.SectionName).Bind(o));
        return services.BuildServiceProvider();
    }

    /// <summary>Adds a sample document to the offline demo so the screens are not empty.</summary>
    public static async Task SeedDemoAsync(IServiceProvider services)
    {
        var service = services.GetRequiredService<DocumentService>();
        var accounting = await service.CreateFolderAsync(DemoUser, "Accounting");
        var year = await service.CreateFolderAsync(DemoUser, "2026", accounting.Id);
        await service.CreateFolderAsync(DemoUser, "Contracts");
        await service.CreateAsync(DemoUser, new NewDocument(
            "Invoice 2026/001",
            "invoice-received",
            ContentUpload.FromBytes("invoice-2026-001.txt", "text/plain", "Sample invoice"u8.ToArray()),
            new Dictionary<string, string>
            {
                ["number"] = "2026-001",
                ["partner"] = "ACME s.r.o.",
                ["due-date"] = "2026-12-31",
                ["amount"] = "1200.5",
                ["currency"] = "CZK",
            },
            FolderId: year.Id,
            Keywords: ["Alza", "kancelářské potřeby"]));

        // Issued invoices get their number from the default series FAV (e.g. FAV2026_00001). This one is
        // structured content filled in the generated form: items, totals and metadata come from the data.
        await services.GetRequiredService<StructuredDocumentService>().CreateAsync(DemoUser, new NewStructuredDocument(
            "ACME – consulting",
            "invoice-issued",
            new JsonObject
            {
                ["partner"] = "ACME s.r.o.",
                ["partnerId"] = "12345678",
                ["partnerVatId"] = "CZ12345678",
                ["partnerAddress"] = "Václavské náměstí 1\n110 00 Praha 1",
                ["issueDate"] = "2026-12-18",
                ["taxableDate"] = "2026-12-18",
                ["dueDate"] = "2027-01-01",
                ["variableSymbol"] = "202600001",
                ["items"] = new JsonArray
                {
                    new JsonObject { ["description"] = "Consulting", ["quantity"] = 8, ["unit"] = "h", ["unitPrice"] = 1200, ["vatRate"] = 21 },
                    new JsonObject { ["description"] = "Software licence", ["quantity"] = 1, ["unit"] = "ks", ["unitPrice"] = 4990, ["vatRate"] = 21 },
                },
            },
            FolderId: year.Id), CultureInfo.InvariantCulture);

        // A contact person: structured content with lists of phones, e-mails, websites and messengers.
        await services.GetRequiredService<StructuredDocumentService>().CreateAsync(DemoUser, new NewStructuredDocument(
            "Jan Novák (ACME)",
            "person",
            new JsonObject
            {
                ["titleBefore"] = "Ing.",
                ["firstName"] = "Jan",
                ["lastName"] = "Novák",
                ["functions"] = new JsonArray
                {
                    new JsonObject { ["position"] = "Nákupčí", ["company"] = "ACME s.r.o.", ["companyId"] = "12345678", ["since"] = "2020-03-01", ["primary"] = true },
                },
                ["addresses"] = new JsonArray
                {
                    new JsonObject { ["description"] = "Trvalé bydliště", ["street"] = "Dlouhá 12", ["zip"] = "110 00", ["city"] = "Praha", ["country"] = "CZ" },
                    new JsonObject { ["description"] = "Chata", ["street"] = "Lipno 45", ["zip"] = "382 78", ["city"] = "Lipno nad Vltavou", ["country"] = "CZ" },
                },
                ["phones"] = new JsonArray { new JsonObject { ["kind"] = "mobile", ["phone"] = "+420 777 123 456", ["primary"] = true } },
                ["emails"] = new JsonArray { new JsonObject { ["kind"] = "work", ["email"] = "jan.novak@acme.example", ["primary"] = true } },
                ["websites"] = new JsonArray { new JsonObject { ["url"] = "https://www.acme.example" } },
                ["messengers"] = new JsonArray { new JsonObject { ["service"] = "Signal", ["handle"] = "+420777123456" } },
            }), CultureInfo.InvariantCulture);

        // A business partner with data from the commercial register, addresses and persons with positions.
        await services.GetRequiredService<StructuredDocumentService>().CreateAsync(DemoUser, new NewStructuredDocument(
            "ACME s.r.o.",
            "partner",
            new JsonObject
            {
                ["name"] = "ACME s.r.o.",
                ["companyId"] = "12345678",
                ["vatId"] = "CZ12345678",
                ["vatPayer"] = true,
                ["legalForm"] = "s.r.o.",
                ["registryCourt"] = "Městský soud v Praze",
                ["fileNumber"] = "C 123456",
                ["establishedOn"] = "2015-03-01",
                ["registeredCapital"] = 200000,
                ["addresses"] = new JsonArray { new JsonObject { ["description"] = "Sídlo", ["street"] = "Václavské náměstí 1", ["zip"] = "110 00", ["city"] = "Praha", ["country"] = "CZ" } },
                ["persons"] = new JsonArray { new JsonObject { ["fullName"] = "Ing. Jan Novák", ["position"] = "managing director", ["since"] = "2015-03-01" } },
                ["emails"] = new JsonArray { new JsonObject { ["email"] = "info@acme.example", ["primary"] = true } },
            }), CultureInfo.InvariantCulture);
    }

    /// <summary>The user used in demo mode (all permissions).</summary>
    public static DocryxUser DemoUser { get; } = new("demo", "Demo", "Owner", DocryxPermissions.All);
}
