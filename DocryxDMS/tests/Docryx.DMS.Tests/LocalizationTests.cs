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
        var expected = file.StartsWith("document-types", StringComparison.Ordinal)
            ? ConfiguredReferenceDataProvider.DefaultDocumentTypes
            : ConfiguredReferenceDataProvider.DefaultMetadataFields;

        using var seed = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "DocryxDMS", "squidex", file)));
        var jobs = seed.RootElement.GetProperty("jobs").EnumerateArray().Select(j => j.GetProperty("data")).ToList();

        Assert.Equal(expected.Count, jobs.Count);
        foreach (var (item, data) in expected.Zip(jobs))
        {
            Assert.Equal(item.Code, data.GetProperty("code").GetProperty("iv").GetString());
            Assert.Equal(item.SortOrder, data.GetProperty("sortOrder").GetProperty("iv").GetInt32());
            Assert.Equal(item.Name["en"], data.GetProperty("name").GetProperty("en").GetString());
            Assert.Equal(item.Name["cs"], data.GetProperty("name").GetProperty("cs").GetString());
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
