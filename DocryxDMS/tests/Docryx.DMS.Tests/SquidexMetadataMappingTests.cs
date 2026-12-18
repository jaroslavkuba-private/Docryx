using Squidex.ClientLibrary;
using Docryx.DMS.Model;
using Docryx.DMS.Squidex;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace Docryx.DMS.Tests;

public class SquidexMetadataMappingTests
{
    private static readonly JsonSerializerSettings Settings = new() { ContractResolver = new CamelCasePropertyNamesContractResolver() };

    [Fact]
    public void Entry_survives_a_round_trip_through_squidex_json_and_keeps_its_hash()
    {
        var entry = new MetadataEntry
        {
            Id = "e1",
            DocumentId = "d1",
            VersionNumber = 7,
            Action = DocumentAction.Deleted,
            OccurredAt = MetadataHasher.Normalize(new DateTimeOffset(2026, 12, 17, 15, 0, 1, 456, TimeSpan.Zero)),
            ActorId = "docryx:alice",
            ActorName = "alice",
            Reason = "duplicate",
            ChangedFields = ["isDeleted"],
            Title = "Contract",
            DocumentType = "contract",
            Content = new ContentRef("c1", "a.pdf", "application/pdf", 1234, "abc"),
            Values = new Dictionary<string, string> { ["number"] = "2026-01", ["amount"] = "1200.5", ["due-date"] = "2026-12-31" },
            IsDeleted = true,
            DocumentNumber = "SML2026_00012",
            NumberSeries = "SML",
            CreatedAt = MetadataHasher.Normalize(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero)),
            CreatedBy = "bob",
            ModifiedAt = MetadataHasher.Normalize(new DateTimeOffset(2026, 12, 10, 9, 30, 0, TimeSpan.Zero)),
            ModifiedBy = "bob",
            DeletedAt = MetadataHasher.Normalize(new DateTimeOffset(2026, 12, 17, 15, 0, 1, TimeSpan.Zero)),
            DeletedBy = "alice",
            Hash = string.Empty,
        };
        var hash = MetadataHasher.Compute(entry);

        var dictionary = ConfiguredDataDictionaryProvider.DefaultDictionaries.Single(d => d.Name == "dms-invoices");

        // Serialize as the Squidex client would send it, then read it back like a Squidex response.
        var data = JObject.Parse(JsonConvert.SerializeObject(SquidexMetadataStore.ToData(entry, dictionary), Settings));
        Assert.Equal(7, data["versionNumber"]!["iv"]!.Value<double>());
        Assert.Equal("Deleted", data["action"]!["iv"]!.Value<string>());
        Assert.Equal(1200.5, data["amount"]!["iv"]!.Value<double>());
        Assert.Null(data["values"]);

        var json = new JObject { ["id"] = "e1", ["data"] = data }.ToString();
        var back = SquidexMetadataStore.ToEntry(JsonConvert.DeserializeObject<DynamicContent>(json, Settings)!, dictionary);

        Assert.Equal(hash, MetadataHasher.Compute(back));
        Assert.Equal(entry.Content, back.Content);
        Assert.Equal(DocumentAction.Deleted, back.Action);
        Assert.Equal("bob", back.CreatedBy);
        Assert.Equal(entry.Values, back.Values);
        Assert.Equal(entry.DeletedAt, back.DeletedAt);
        Assert.Equal("SML2026_00012", back.DocumentNumber);
        Assert.Equal("SML", back.NumberSeries);
        Assert.Equal("SML2026_00012", data["documentNumber"]!["iv"]!.Value<string>());
    }

    [Fact]
    public void Number_series_survives_a_round_trip_through_squidex_json()
    {
        var series = ConfiguredReferenceDataProvider.DefaultNumberSeries[0];
        var data = JObject.Parse(JsonConvert.SerializeObject(SquidexNumberSeriesStore.ToData(series), Settings));
        Assert.Equal("FAV{YYYY}_{N:5}", data["format"]!["iv"]!.Value<string>());
        Assert.Equal("Yearly", data["reset"]!["iv"]!.Value<string>());
        Assert.Equal("Vydané faktury", data["name"]!["cs"]!.Value<string>());

        var json = new JObject { ["id"] = "s1", ["data"] = data }.ToString();
        var back = SquidexNumberSeriesStore.ToSeries(JsonConvert.DeserializeObject<NumberSeriesContent>(json, Settings)!);

        Assert.Equal("s1", back.Id);
        Assert.Equal(series.Code, back.Code);
        Assert.Equal(series.Format, back.Format);
        Assert.Equal(series.Reset, back.Reset);
        Assert.Equal(series.StartNumber, back.StartNumber);
        Assert.Equal(series.DocumentTypes, back.DocumentTypes);
        Assert.True(back.IsDefault);
        Assert.True(back.IsActive);
        Assert.Equal(series.Name["en"], back.Name["en"]);
    }
}
