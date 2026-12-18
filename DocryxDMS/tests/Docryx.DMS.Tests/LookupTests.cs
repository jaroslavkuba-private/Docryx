using System.Globalization;
using Docryx.DMS.Lookups;
using Docryx.DMS.Squidex;
using Docryx.DMS.Structures;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using Squidex.ClientLibrary;

namespace Docryx.DMS.Tests;

public class LookupTests
{
    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");
    private static readonly JsonSerializerSettings Settings = new() { ContractResolver = new CamelCasePropertyNamesContractResolver() };

    private static LookupTable Currencies => ConfiguredLookupProvider.DefaultLookups.Single(l => l.Name == "lookup-currencies");

    private static LookupService CreateService()
    {
        var options = Microsoft.Extensions.Options.Options.Create(new DmsOptions());
        return new LookupService(new ConfiguredLookupProvider(options), new ConfiguredReferenceDataProvider(options));
    }

    [Fact]
    public void Query_searches_every_column_ignoring_case_and_diacritics()
    {
        Assert.Equal(["CZK"], Currencies.Query("ceska", culture: Czech).Select(r => r.Get("code")));
        Assert.Equal(["GBP"], Currencies.Query("gbp", culture: Czech).Select(r => r.Get("code")));
        Assert.Equal(["CHF"], Currencies.Query("švýc FRANK", culture: Czech).Select(r => r.Get("code")));
        Assert.Equal(Currencies.Rows.Count, Currencies.Query(null, culture: Czech).Count);
    }

    [Fact]
    public void Query_sorts_text_by_culture_and_numbers_by_value()
    {
        Assert.Equal(["USD", "GBP", "CZK", "EUR", "PLN", "CHF"], Currencies.Query(null, "description", culture: Czech).Select(r => r.Get("code")));
        Assert.Equal(["CHF", "PLN", "EUR", "CZK", "GBP", "USD"], Currencies.Query(null, "description", descending: true, culture: Czech).Select(r => r.Get("code")));

        var rates = ConfiguredLookupProvider.DefaultLookups.Single(l => l.Name == "lookup-vat-rates");
        Assert.Equal(["0", "12", "21"], rates.Query(null, "rate", culture: Czech).Select(r => r.Get("rate")));
    }

    [Fact]
    public void Hidden_entries_are_not_offered_but_keep_their_caption()
    {
        var table = new LookupTable
        {
            Name = "t",
            Columns = Currencies.Columns,
            Rows = [.. Currencies.Rows.Take(1), new LookupRow { Values = new Dictionary<string, string> { ["code"] = "DEM" }, IsActive = false }],
        };

        Assert.Equal(["CZK"], table.Query(null, culture: Czech).Select(r => r.Get("code")));
        Assert.Equal(2, table.Query(null, culture: Czech, includeHidden: true).Count);
        Assert.Equal("DEM", table.CaptionOf("code", "dem", Czech));
        Assert.Equal("CZK - Česká koruna", table.CaptionOf("code", "CZK", Czech));
        Assert.Equal("CZK - Czech koruna", table.CaptionOf("code", "CZK", CultureInfo.GetCultureInfo("en-US")));
        Assert.Null(table.CaptionOf("code", "XXX", Czech));
    }

    [Fact]
    public async Task Entries_are_added_corrected_and_hidden_never_deleted()
    {
        var service = CreateService();

        var table = await service.SaveAsync("lookup-currencies", null,
            new Dictionary<string, string?> { ["code"] = " HUF ", ["description"] = "Maďarský forint" }, isActive: true, Czech, TestContext.Current.CancellationToken);
        var huf = table.Rows.Single(r => r.Get("code") == "HUF");
        Assert.NotNull(huf.Id);
        Assert.Equal("HUF - Maďarský forint", LookupTable.Caption(huf, Czech));

        // Correcting the Czech text keeps the other translations.
        var czk = table.Rows.Single(r => r.Get("code") == "CZK");
        table = await service.SaveAsync("lookup-currencies", czk,
            new Dictionary<string, string?> { ["code"] = "CZK", ["description"] = "Koruna česká" }, isActive: true, Czech, TestContext.Current.CancellationToken);
        czk = table.Rows.Single(r => r.Id == czk.Id);
        Assert.Equal("Koruna česká", czk.Get("description", Czech));
        Assert.Equal("Czech koruna", czk.Get("description", CultureInfo.GetCultureInfo("en-US")));

        table = await service.SetActiveAsync("lookup-currencies", huf, isActive: false, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(table.Query(null, culture: Czech), r => r.Get("code") == "HUF");
        Assert.False(table.Rows.Single(r => r.Id == huf.Id).IsActive);

        table = await service.SetActiveAsync("lookup-currencies", table.Rows.Single(r => r.Id == huf.Id), isActive: true, TestContext.Current.CancellationToken);
        Assert.Contains(table.Query(null, culture: Czech), r => r.Get("code") == "HUF");
    }

    [Fact]
    public async Task Saving_checks_required_values_types_and_unique_codes()
    {
        var service = CreateService();

        var duplicate = await Assert.ThrowsAsync<LookupEntryException>(() => service.SaveAsync("lookup-currencies", null,
            new Dictionary<string, string?> { ["code"] = "eur", ["description"] = "x" }, true, Czech, TestContext.Current.CancellationToken));
        Assert.Equal(LookupEntryProblem.DuplicateCode, duplicate.Problem);

        var missing = await Assert.ThrowsAsync<LookupEntryException>(() => service.SaveAsync("lookup-currencies", null,
            new Dictionary<string, string?> { ["code"] = "HUF", ["description"] = " " }, true, Czech, TestContext.Current.CancellationToken));
        Assert.Equal(LookupEntryProblem.Required, missing.Problem);
        Assert.Equal("description", missing.Column.Code);

        var invalid = await Assert.ThrowsAsync<LookupEntryException>(() => service.SaveAsync("lookup-vat-rates", null,
            new Dictionary<string, string?> { ["code"] = "10", ["description"] = "Nová", ["rate"] = "deset" }, true, Czech, TestContext.Current.CancellationToken));
        Assert.Equal(LookupEntryProblem.InvalidValue, invalid.Problem);

        var table = await service.SaveAsync("lookup-vat-rates", null,
            new Dictionary<string, string?> { ["code"] = "10", ["description"] = "Druhá snížená", ["rate"] = "10,5" }, true, Czech, TestContext.Current.CancellationToken);
        Assert.Equal("10.5", table.Rows.Single(r => r.Get("code") == "10").Get("rate"));

        await Assert.ThrowsAsync<UnknownLookupException>(() => service.GetAsync("lookup-nothing", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Column_labels_come_from_the_structure_field_labels()
    {
        var table = await CreateService().GetAsync("lookup-vat-rates", TestContext.Current.CancellationToken);
        Assert.Equal(["Kód", "Popis", "Sazba (%)"], table.Columns.Select(c => Localization.Resolve(c.Name, Czech)));
    }

    [Theory]
    [InlineData("lookup-currencies")]
    [InlineData("lookup-units")]
    [InlineData("lookup-countries")]
    [InlineData("lookup-vat-rates")]
    [InlineData("lookup-contact-types")]
    [InlineData("lookup-address-types")]
    [InlineData("lookup-postal-codes")]
    public void Squidex_lookup_files_match_the_built_in_lists(string name)
    {
        var builtIn = ConfiguredLookupProvider.DefaultLookups.Single(l => l.Name == name);
        var dir = Path.Combine(RepoRoot(), "DocryxDMS", "squidex", "lookups");
        var schema = JsonConvert.DeserializeObject<SchemaDto>(File.ReadAllText(Path.Combine(dir, name + ".schema.json")), Settings)!;

        var columns = SquidexLookupProvider.ToColumns(schema);
        Assert.Equal(builtIn.Columns.Select(c => (c.Code, c.Type, c.IsLocalized, c.IsRequired, c.IsUnique)), columns.Select(c => (c.Code, c.Type, c.IsLocalized, c.IsRequired, c.IsUnique)));
        Assert.Equal(["display"], schema.FieldsInReferences);

        var labels = ConfiguredReferenceDataProvider.DefaultStructureFields.Select(f => f.Code).ToHashSet();
        Assert.All(builtIn.Columns, c => Assert.Contains(c.Code, labels));
        if (!File.Exists(Path.Combine(dir, name + ".seed.json")))
        {
            // Long lists are imported from CSV (see Postal_codes_cover_the_whole_country).
            Assert.True(File.Exists(Path.Combine(dir, name + ".csv")));
            return;
        }

        var seed = JObject.Parse(File.ReadAllText(Path.Combine(dir, name + ".seed.json")));
        var rows = seed["jobs"]!.Select(j => SquidexLookupProvider.ToRow(
            JsonConvert.DeserializeObject<DynamicContent>(new JObject { ["id"] = "x", ["data"] = j["data"] }.ToString(), Settings)!, columns)).ToList();
        Assert.Equal(builtIn.Rows.Select(r => LookupTable.Caption(r, Czech)), rows.Select(r => LookupTable.Caption(r, Czech)));
        Assert.All(seed["jobs"]!, j => Assert.Equal(
            $"{j["data"]!["code"]!["iv"]} - {j["data"]!["description"]!["cs"]}", j["data"]!["display"]!["iv"]!.Value<string>()));

    }

    [Fact]
    public async Task Postal_codes_cover_the_whole_country()
    {
        var table = PostalCodes.Table;
        Assert.True(table.Rows.Count > 15000);
        Assert.True(table.Rows.Select(r => r.Get("code")).Distinct().Count() > 2500);
        Assert.All(table.Rows, r => Assert.Matches("^[0-9]{3} [0-9]{2}$", r.Get("code")!));

        Assert.Contains(table.Query("382 78", culture: Czech), r => r.Get("description") == "Lipno nad Vltavou");
        Assert.Contains(table.Query("lipno vltavou", culture: Czech), r => r.Get("code") == "382 78");
        Assert.Contains(table.Query("50601", culture: Czech), r => r.Get("municipality") == "Jičín" && r.Get("description") == "Holínské Předměstí");
        Assert.Contains(table.Query("100 00", culture: Czech), r => r.Get("municipality") == "Praha");
        Assert.Equal("Český Krumlov", table.Query("382 78", culture: Czech).First().Get("district"));

        // One postal code serves several places, so the code is not unique.
        var service = CreateService();
        var saved = await service.SaveAsync(PostalCodes.Name, null,
            new Dictionary<string, string?> { ["code"] = "382 78", ["description"] = "Nová osada", ["municipality"] = "Lipno nad Vltavou" }, true, Czech, TestContext.Current.CancellationToken);
        Assert.Single(saved.Query("382 78 osada", culture: Czech));
        Assert.Equal(["PSČ", "Část obce", "Obec", "Okres", "Kraj"], saved.Columns.Select(c => Localization.Resolve(c.Name, Czech)));
    }

    [Fact]
    public void Register_names_every_starter_list_and_matches_its_seed()
    {
        var register = ConfiguredReferenceDataProvider.DefaultLookupLists;
        Assert.Equal(ConfiguredLookupProvider.DefaultLookups.Select(l => l.Name).Order(), register.Select(i => i.Code).Order());

        var seed = JObject.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "DocryxDMS", "squidex", "lookups.seed.json")));
        var jobs = seed["jobs"]!.Select(j => j["data"]!).ToList();
        Assert.Equal(register.Select(i => (i.Code, i.Name["cs"], i.SortOrder)),
            jobs.Select(d => (d["code"]!["iv"]!.Value<string>()!, d["name"]!["cs"]!.Value<string>()!, d["sortOrder"]!["iv"]!.Value<int>())));

        // Every structure field with a list points to a registered list.
        var used = ConfiguredContentStructureProvider.DefaultStructures
            .SelectMany(s => s.Fields.Concat(s.Fields.SelectMany(f => f.Fields)))
            .Where(f => f.HasLookup)
            .Select(f => f.Lookup!);
        Assert.All(used, name => Assert.Contains(name, register.Select(i => i.Code)));
    }

    [Fact]
    public void Squidex_entry_survives_a_round_trip()
    {
        var rates = ConfiguredLookupProvider.DefaultLookups.Single(l => l.Name == "lookup-vat-rates");
        var row = new LookupRow
        {
            Values = new Dictionary<string, string> { ["code"] = "10", ["rate"] = "10.5" },
            Localized = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["description"] = new Dictionary<string, string> { ["cs"] = "Druhá", ["en"] = "Second" } },
            IsActive = false,
        };

        var data = JObject.Parse(JsonConvert.SerializeObject(SquidexLookupProvider.ToData(row, rates.Columns), Settings));
        Assert.Equal(10.5, data["rate"]!["iv"]!.Value<double>());
        Assert.False(data["isActive"]!["iv"]!.Value<bool>());

        var back = SquidexLookupProvider.ToRow(JsonConvert.DeserializeObject<DynamicContent>(new JObject { ["id"] = "e1", ["data"] = data }.ToString(), Settings)!, rates.Columns);
        Assert.Equal("e1", back.Id);
        Assert.False(back.IsActive);
        Assert.Equal("10.5", back.Get("rate"));
        Assert.Equal("Second", back.Get("description", CultureInfo.GetCultureInfo("en-US")));
    }

    [Fact]
    public void Lookup_and_fill_tags_are_read_from_squidex()
    {
        var schema = JsonConvert.DeserializeObject<SchemaDto>("""
            { "name": "struct-x", "fields": [
              { "name": "country", "properties": { "fieldType": "String", "tags": ["lookup:lookup-countries/description", "fill:countryCode=code"] } },
              { "name": "countryCode", "properties": { "fieldType": "String" } },
              { "name": "currency", "properties": { "fieldType": "String", "tags": ["lookup: lookup-currencies "] } } ] }
            """, Settings)!;

        var structure = SquidexContentStructureProvider.ToStructure(schema);
        StructuredData.Check(structure);
        var country = structure.Find("country")!;
        Assert.Equal("lookup-countries", country.Lookup);
        Assert.Equal("description", country.LookupColumn);
        Assert.Equal("code", country.LookupFill["countryCode"]);
        Assert.Equal("code", structure.Find("currency")!.LookupColumn);
        Assert.Equal("lookup-currencies", structure.Find("currency")!.Lookup);
    }

    [Fact]
    public void Fill_targets_must_be_editable_fields_on_the_same_level()
    {
        ContentStructure With(params StructureField[] fields) => new() { Name = "struct-x", Fields = fields };
        var country = new StructureField { Code = "country", Type = StructureFieldType.Text, Lookup = "lookup-countries", LookupFill = new Dictionary<string, string> { ["code"] = "code" } };

        StructuredData.Check(With(country, new StructureField { Code = "code", Type = StructureFieldType.Text }));
        Assert.Throws<InvalidContentStructureException>(() => StructuredData.Check(With(country)));
        Assert.Throws<InvalidContentStructureException>(() => StructuredData.Check(With(country,
            new StructureField { Code = "code", Type = StructureFieldType.Number, Formula = "1 + 1" })));
        Assert.Throws<InvalidContentStructureException>(() => StructuredData.Check(With(
            new StructureField { Code = "x", Type = StructureFieldType.Text, LookupFill = new Dictionary<string, string> { ["y"] = "code" } },
            new StructureField { Code = "y", Type = StructureFieldType.Text })));
        Assert.Throws<InvalidContentStructureException>(() => StructuredData.Check(With(
            new StructureField { Code = "total", Type = StructureFieldType.Number, Formula = "1 + 1", Lookup = "lookup-vat-rates" })));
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
