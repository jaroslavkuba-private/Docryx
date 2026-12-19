using System.Globalization;
using System.Text.Json.Nodes;
using Docryx.AD;
using Docryx.AD.Access;
using Docryx.DMS.InMemory;
using Docryx.DMS.Lookups;
using Docryx.DMS.Settings;
using Docryx.DMS.Squidex;
using Docryx.DMS.Structures;
using Microsoft.Extensions.Options;

namespace Docryx.DMS.Tests;

/// <summary>
/// A provider that behaves like Squidex for a large list: GetAsync returns only the first page
/// (partial), queries and lookups of single values go to "the server" (the full list here) and are counted.
/// </summary>
internal sealed class PartialLookupProvider(ILookupProvider inner, string partialName, int firstPage = 5) : ILookupProvider
{
    public int Queries { get; private set; }

    public int Finds { get; private set; }

    public async Task<LookupTable> GetAsync(string name, CancellationToken ct = default)
    {
        var table = await inner.GetAsync(name, ct);
        return name != partialName
            ? table
            : new LookupTable { Name = table.Name, Label = table.Label, Columns = table.Columns, Rows = table.Rows.Take(firstPage).ToList(), IsPartial = true, Total = table.Rows.Count };
    }

    public Task<LookupRow> SaveAsync(string name, LookupRow row, CancellationToken ct = default) => inner.SaveAsync(name, row, ct);

    public Task<LookupPage> QueryAsync(string name, LookupQuery query, CancellationToken ct = default)
    {
        Queries++;
        return inner.QueryAsync(name, query, ct);
    }

    public Task<IReadOnlyList<LookupRow>> FindAsync(string name, string column, IReadOnlyCollection<string> values, CancellationToken ct = default)
    {
        Finds++;
        return inner.FindAsync(name, column, values, ct);
    }
}

public class PagingAndSettingsTests
{
    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (LookupService Service, PartialLookupProvider Provider, ConfiguredReferenceDataProvider References) Create()
    {
        var options = Options.Create(new DmsOptions());
        var references = new ConfiguredReferenceDataProvider(options);
        var provider = new PartialLookupProvider(new ConfiguredLookupProvider(options), "lookup-postal-codes");
        return (new LookupService(provider, references), provider, references);
    }

    [Fact]
    public async Task Large_lists_are_searched_on_the_server_across_all_entries()
    {
        var (service, provider, _) = Create();
        var table = await service.GetAsync("lookup-postal-codes", Ct);
        Assert.True(table.IsPartial);
        Assert.Equal(5, table.Rows.Count);
        Assert.True(table.Total > 10_000);

        // 506 01 (Jičín) is far beyond the first page, but the search covers the whole list.
        var page = await service.SearchAsync(table, new LookupQuery { Search = "50601", Take = 3, Culture = Czech }, Ct);
        Assert.Equal(1, provider.Queries);
        Assert.True(page.Total > 3);
        Assert.Equal(3, page.Rows.Count);
        Assert.All(page.Rows, r => Assert.Equal("506 01", r.Get("code")));

        var next = await service.SearchAsync(table, new LookupQuery { Search = "50601", Skip = 3, Take = 3, Culture = Czech }, Ct);
        Assert.Empty(next.Rows.Select(r => r.Id).Intersect(page.Rows.Select(r => r.Id)));

        // A small list is searched in memory.
        var currencies = await service.GetAsync("lookup-currencies", Ct);
        Assert.False(currencies.IsPartial);
        Assert.Equal(["CZK"], (await service.SearchAsync(currencies, new LookupQuery { Search = "ceska", Culture = Czech }, Ct)).Rows.Select(r => r.Get("code")));
        Assert.Equal(2, provider.Queries);
    }

    [Fact]
    public async Task Resolve_loads_the_entries_of_given_values_into_a_partial_list()
    {
        var (service, provider, _) = Create();
        var table = await service.GetAsync("lookup-postal-codes", Ct);
        Assert.False(table.Contains("code", "506 01"));

        var resolved = await service.ResolveAsync(table, "code", ["506 01", "999 99", null], Ct);
        Assert.Equal(1, provider.Finds);
        Assert.True(resolved.Contains("code", "506 01"));
        Assert.False(resolved.Contains("code", "999 99"));
        Assert.True(resolved.IsPartial);
        Assert.Equal(table.Total, resolved.Total);

        // Values already loaded are not looked up again.
        Assert.Same(resolved, await service.ResolveAsync(resolved, "code", ["506 01"], Ct));
        Assert.Equal(1, provider.Finds);
    }

    [Fact]
    public async Task Saving_a_document_checks_values_of_a_partial_list_on_the_server()
    {
        var (lookups, provider, references) = Create();
        var options = Options.Create(new DmsOptions());
        var documents = new DocumentService(new InMemoryDocumentRepository(), new InMemoryContentStore(), new InMemoryMetadataStore(), references,
            new ConfiguredDataDictionaryProvider(options), new InMemoryFolderStore(), new InMemoryNumberSeriesStore(),
            new InMemoryNumberCounterStore(), new AccessControl(), new DocumentAuthorizer(new StaticAccessPolicyProvider()), options);
        var sut = new StructuredDocumentService(documents, new ConfiguredContentStructureProvider(options), references, lookups);
        var editor = new DocryxUser("docryx:editor", "editor", "Editor", RoleMapping.SquidexDefaults().Resolve("Editor"));

        JsonObject Person(string zip) => new()
        {
            ["firstName"] = "Jan",
            ["lastName"] = "Novák",
            ["addresses"] = new JsonArray { new JsonObject { ["description"] = "Chata", ["street"] = "Husova 1", ["zip"] = zip, ["city"] = "Jičín", ["country"] = "CZ" } },
        };

        Assert.NotNull(await sut.CreateAsync(editor, new NewStructuredDocument("Jan Novák", "person", Person("506 01")), CultureInfo.InvariantCulture, Ct));
        Assert.True(provider.Finds > 0);
        var ex = await Assert.ThrowsAsync<StructuredDataException>(() =>
            sut.CreateAsync(editor, new NewStructuredDocument("Jan Novák", "person", Person("999 99")), CultureInfo.InvariantCulture, Ct));
        Assert.Equal("addresses[1].zip", Assert.Single(ex.Errors).Path);
    }

    [Fact]
    public void Server_filter_searches_folded_words_and_leaves_out_hidden_entries()
    {
        var table = ConfiguredLookupProvider.DefaultLookups.Single(l => l.Name == "lookup-postal-codes");
        var fields = new HashSet<string>(["code", "description", "isActive", "search"]);
        Assert.Equal(
            "data/isActive/iv ne false and contains(data/search/iv,'50601') and contains(data/search/iv,'jicin')",
            SquidexLookupProvider.Filter(table, fields, new LookupQuery { Search = "50601  Jičín" }, Czech));
        Assert.Null(SquidexLookupProvider.Filter(table, fields, new LookupQuery { IncludeHidden = true }, Czech));

        // Without a search field every word must be in some text column (localized ones in the UI language).
        var currencies = ConfiguredLookupProvider.DefaultLookups.Single(l => l.Name == "lookup-currencies");
        Assert.Equal(
            "(contains(data/code/iv,'o''b') or contains(data/description/cs,'o''b'))",
            SquidexLookupProvider.Filter(currencies, new HashSet<string>(["code", "description"]), new LookupQuery { Search = "o'b" }, Czech));

        Assert.Equal(
            "data/code/iv eq 'czk' or data/code/iv eq 'CZK'",
            SquidexLookupProvider.EqualsFilter(currencies.Find("code")!, ["czk"]));
    }

    [Theory]
    [InlineData(SettingType.Integer, " 1 200 ", "1200")]
    [InlineData(SettingType.Decimal, "12,5", "12.5")]
    [InlineData(SettingType.Date, "31.12.2026", "2026-12-31")]
    [InlineData(SettingType.Time, "8:30", "08:30")]
    [InlineData(SettingType.Boolean, "ano", "true")]
    [InlineData(SettingType.Json, "[ \"a\", 1 ]", "[\"a\",1]")]
    [InlineData(SettingType.Text, " text ", " text ")]
    [InlineData(SettingType.Group, "x", null)]
    public void Setting_values_are_normalized_by_type(SettingType type, string input, string? expected) =>
        Assert.Equal(expected, SettingValues.Normalize(type, "p", input));

    [Theory]
    [InlineData(SettingType.Integer, "12.5")]
    [InlineData(SettingType.Date, "2026-13-01")]
    [InlineData(SettingType.Time, "25:00")]
    [InlineData(SettingType.Boolean, "maybe")]
    [InlineData(SettingType.Json, "[1,")]
    public void Invalid_setting_values_are_rejected(SettingType type, string input) =>
        Assert.Throws<SettingValueException>(() => SettingValues.Normalize(type, "p", input));

    [Fact]
    public async Task User_settings_override_global_ones_and_form_a_tree()
    {
        var service = new SettingsService(new InMemorySettingsStore());
        Assert.Equal(200, (await service.LoadAsync(null, Ct)).GetInteger(SettingPaths.LookupPageSize, 0));

        await service.SaveAsync("docryx:kuba", SettingPaths.LookupPageSize, SettingType.Integer, "50", ct: Ct);
        await service.SaveAsync("docryx:kuba", SettingPaths.Window("MainWindow"), SettingType.Json, "{\"x\":10,\"y\":20,\"width\":900,\"height\":600}", ct: Ct);
        await service.SaveAsync("docryx:kuba", SettingPaths.Window("MainWindow"), SettingType.Json, "{\"x\":11,\"y\":20,\"width\":900,\"height\":600}", ct: Ct);

        var kuba = await service.LoadAsync("docryx:kuba", Ct);
        var other = await service.LoadAsync("docryx:eva", Ct);
        Assert.Equal(50, kuba.GetInteger(SettingPaths.LookupPageSize, 0));
        Assert.Equal(200, other.GetInteger(SettingPaths.LookupPageSize, 0));
        Assert.Equal(11, kuba.GetJson(SettingPaths.Window("MainWindow"))!["x"]!.GetValue<int>());
        Assert.Null(other.GetJson(SettingPaths.Window("MainWindow")));

        // One entry per user and path (updated, not duplicated); the user's entry keeps the global name.
        var all = await new InMemorySettingsStore().ListAsync(Ct);
        Assert.Equal(["lookups", "windows"], kuba.Children(null).Select(s => s.Path));
        Assert.Equal(["windows/MainWindow"], kuba.Children("windows").Select(s => s.Path));
        Assert.Equal("Počet řádků načtených najednou v okně číselníku", kuba.Get(SettingPaths.LookupPageSize)!.Name["cs"]);
        Assert.Equal(all.Count, other.All.Count);

        // A value that does not match its type falls back to the default.
        Assert.Throws<SettingValueException>(() => service.SaveAsync(null, "x", SettingType.Integer, "abc", ct: Ct).GetAwaiter().GetResult());
        Assert.Equal(7, new SettingsView([new Setting { Path = "x", Type = SettingType.Integer, Value = "abc" }], null).GetInteger("x", 7));
    }

    [Fact]
    public void Settings_seed_matches_the_starter_settings()
    {
        var seed = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "DocryxDMS", "squidex", "settings.seed.json")))!["jobs"]!.AsArray();
        Assert.Equal(
            InMemorySettingsStore.DefaultSettings.Select(s => (s.Path, SettingValues.Code(s.Type), s.Value, s.Name["cs"])),
            seed.Select(j => (j!["data"]!["path"]!["iv"]!.GetValue<string>(), j["data"]!["type"]!["iv"]!.GetValue<string>(),
                j["data"]!["value"]?["iv"]?.GetValue<string>(), j["data"]!["name"]!["cs"]!.GetValue<string>())));

        var schema = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "DocryxDMS", "squidex", "settings.schema.json")))!;
        var allowed = schema["fields"]!.AsArray().Single(f => f!["name"]!.GetValue<string>() == "type")!["properties"]!["allowedValues"]!.AsArray().Select(v => v!.GetValue<string>());
        Assert.Equal(Enum.GetValues<SettingType>().Select(SettingValues.Code), allowed);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Docryx.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
