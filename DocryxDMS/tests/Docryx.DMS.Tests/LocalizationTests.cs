using System.Globalization;
using System.Text.Json;
using Docryx.DMS.Model;
using Docryx.DMS.Squidex;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace Docryx.DMS.Tests;

public class LocalizationTests
{
    private static readonly Dictionary<string, string> Names = new() { ["en"] = "Contract", ["cs"] = "Smlouva" };

    [Theory]
    [InlineData("cs-CZ", "Smlouva")] // parent culture "cs"
    [InlineData("cs", "Smlouva")]
    [InlineData("en-US", "Contract")]
    [InlineData("de-DE", "Contract")] // no German text -> master language
    public void Resolve_uses_culture_parents_then_master_language(string culture, string expected)
    {
        Assert.Equal(expected, Localization.Resolve(Names, CultureInfo.GetCultureInfo(culture)));
    }

    [Fact]
    public void Resolve_falls_back_to_any_text_and_item_falls_back_to_code()
    {
        Assert.Equal("Smlouva", Localization.Resolve(new Dictionary<string, string> { ["cs"] = "Smlouva" }, CultureInfo.GetCultureInfo("de")));
        Assert.Equal("contract", new ReferenceItem { Code = "contract" }.GetName(CultureInfo.GetCultureInfo("cs")));
    }

    [Fact]
    public void Squidex_reference_content_maps_localized_name()
    {
        // Shape of a Squidex content item: invariant fields under "iv", localized fields per language.
        const string json = """
            {
              "id": "1",
              "data": {
                "code": { "iv": "contract" },
                "name": { "en": "Contract", "cs": "Smlouva" },
                "sortOrder": { "iv": 30 },
                "isActive": { "iv": false }
              }
            }
            """;

        var content = JsonConvert.DeserializeObject<ReferenceContent>(json, new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
        })!;

        var item = SquidexReferenceDataProvider.ToItem(content);
        Assert.Equal("contract", item.Code);
        Assert.Equal(30, item.SortOrder);
        Assert.False(item.IsActive);
        Assert.Equal("Smlouva", item.GetName(CultureInfo.GetCultureInfo("cs-CZ")));
    }

    [Theory]
    [InlineData("document-types.seed.json")]
    [InlineData("metadata-fields.seed.json")]
    public void Squidex_seed_files_match_the_built_in_starter_lists(string file)
    {
        var expected = file switch
        {
            "document-types.seed.json" => ConfiguredReferenceDataProvider.DefaultDocumentTypes,
            _ => ConfiguredReferenceDataProvider.DefaultMetadataFields,
        };

        using var seed = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "DocryxDMS", "squidex", file)));
        var jobs = seed.RootElement.GetProperty("jobs").EnumerateArray().Select(j => j.GetProperty("data")).ToList();

        Assert.Equal(expected.Count, jobs.Count);
        foreach (var (item, data) in expected.Zip(jobs))
        {
            Assert.Equal(item.Code, data.GetProperty("code").GetProperty("iv").GetString());
            Assert.Equal(item.SortOrder, data.GetProperty("sortOrder").GetProperty("iv").GetInt32());
            Assert.Equal(item.Name["en"], data.GetProperty("name").GetProperty("en").GetString());
            Assert.Equal(item.Name["cs"], data.GetProperty("name").GetProperty("cs").GetString());
            Assert.Equal(item.DataDictionary,
                data.TryGetProperty("dataDictionary", out var dd) ? dd.GetProperty("iv").GetString() : null);
            Assert.Equal(item.ContentStructure,
                data.TryGetProperty("contentStructure", out var cs) ? cs.GetProperty("iv").GetString() : null);
        }
    }

    [Fact]
    public void Squidex_number_series_seed_matches_the_built_in_starter_series()
    {
        using var seed = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "DocryxDMS", "squidex", "number-series.seed.json")));
        var jobs = seed.RootElement.GetProperty("jobs").EnumerateArray().Select(j => j.GetProperty("data")).ToList();

        Assert.Equal(ConfiguredReferenceDataProvider.DefaultNumberSeries.Count, jobs.Count);
        foreach (var (series, data) in ConfiguredReferenceDataProvider.DefaultNumberSeries.Zip(jobs))
        {
            string Iv(string name) => data.GetProperty(name).GetProperty("iv").ToString();
            Assert.Equal(series.Code, Iv("code"));
            Assert.Equal(series.Name["en"], data.GetProperty("name").GetProperty("en").GetString());
            Assert.Equal(series.Name["cs"], data.GetProperty("name").GetProperty("cs").GetString());
            Assert.Equal(series.Format, Iv("format"));
            Assert.Equal(series.Reset.ToString(), Iv("reset"));
            Assert.Equal(series.StartNumber, data.GetProperty("startNumber").GetProperty("iv").GetInt64());
            Assert.Equal(series.DocumentTypes, data.GetProperty("documentTypes").GetProperty("iv").EnumerateArray().Select(e => e.GetString()));
            Assert.Equal(series.IsDefault, data.GetProperty("isDefault").GetProperty("iv").GetBoolean());
            Assert.Equal(series.SortOrder, data.GetProperty("sortOrder").GetProperty("iv").GetInt32());
            NumberFormat.Validate(series.Format, series.Reset);
            Assert.All(series.DocumentTypes, t => Assert.Contains(ConfiguredReferenceDataProvider.DefaultDocumentTypes, d => d.Code == t));
        }
    }

    [Fact]
    public void Squidex_dictionary_schemas_match_the_built_in_dictionaries()
    {
        var types = new Dictionary<string, MetadataFieldType>
        {
            ["String"] = MetadataFieldType.Text,
            ["Number"] = MetadataFieldType.Number,
            ["DateTime"] = MetadataFieldType.Date,
            ["Boolean"] = MetadataFieldType.Boolean,
        };
        var labels = ConfiguredReferenceDataProvider.DefaultMetadataFields.Select(f => f.Code).ToHashSet();

        foreach (var dictionary in ConfiguredDataDictionaryProvider.DefaultDictionaries)
        {
            var path = dictionary.Name == "document-metadata"
                ? Path.Combine(RepoRoot(), "DocryxDMS", "squidex", "document-metadata.schema.json")
                : Path.Combine(RepoRoot(), "DocryxDMS", "squidex", "dictionaries", dictionary.Name + ".schema.json");
            using var schema = JsonDocument.Parse(File.ReadAllText(path));

            // The schema tag names the content table of the dictionary.
            var tags = schema.RootElement.GetProperty("properties").GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ToList();
            Assert.Equal(["table:" + dictionary.ContentTable], tags);
            Assert.True(ContentRows.IsValidTableName(dictionary.ContentTable));
            if (dictionary.Name == "document-metadata")
            {
                continue;
            }

            var fields = schema.RootElement.GetProperty("fields").EnumerateArray()
                .Select(f => (Name: f.GetProperty("name").GetString()!, Type: f.GetProperty("properties").GetProperty("fieldType").GetString()!))
                .ToList();

            // Every base field is present, followed by the dictionary's own fields in order.
            Assert.Subset(fields.Select(f => f.Name).ToHashSet(), MetadataBaseFields.Names.Where(n => n != "values").ToHashSet());
            var own = fields.Where(f => !MetadataBaseFields.Names.Contains(f.Name)).ToList();
            Assert.Equal(dictionary.Fields.Select(f => f.Code), own.Select(f => f.Name));
            Assert.Equal(dictionary.Fields.Select(f => f.Type), own.Select(f => types[f.Type]));
            Assert.All(own, f => Assert.Contains(f.Name, labels));
        }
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
