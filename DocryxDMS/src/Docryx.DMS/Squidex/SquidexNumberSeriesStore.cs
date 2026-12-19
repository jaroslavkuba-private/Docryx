using Docryx.AD.Squidex;
using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using global::Squidex.ClientLibrary;

namespace Docryx.DMS.Squidex;

/// <summary>Squidex content item of the <c>number-series</c> schema.</summary>
public sealed class NumberSeriesContent : Content<NumberSeriesData>;

/// <summary>Field data of the <c>number-series</c> schema; <c>name</c> is localized, everything else invariant.</summary>
public sealed class NumberSeriesData
{
    /// <summary>Language-neutral code.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public string Code { get; set; } = string.Empty;

    /// <summary>Localized name (language → text).</summary>
    public Dictionary<string, string> Name { get; set; } = [];

    /// <summary>Number format, e.g. <c>FAV{YYYY}_{N:5}</c>.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public string Format { get; set; } = string.Empty;

    /// <summary><c>Never</c>, <c>Yearly</c> or <c>Monthly</c>.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public string? Reset { get; set; }

    /// <summary>First number of every counter period.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public long? StartNumber { get; set; }

    /// <summary>Document type codes.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public List<string>? DocumentTypes { get; set; }

    /// <summary>Default series of its document types.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public bool? IsDefault { get; set; }

    /// <summary>Whether new numbers can be issued.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public bool? IsActive { get; set; }

    /// <summary>Position in lists.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public int? SortOrder { get; set; }
}

/// <summary><see cref="INumberSeriesStore"/> backed by the Squidex schema <c>number-series</c>.</summary>
public sealed class SquidexNumberSeriesStore(SquidexClientFactory factory, IOptions<SquidexMetadataOptions> options) : INumberSeriesStore
{
    private static readonly QueryContext ReadContext = QueryContext.Default.Unpublished();

    private IContentsClient<NumberSeriesContent, NumberSeriesData> Client =>
        factory.Client.Contents<NumberSeriesContent, NumberSeriesData>(options.Value.NumberSeriesSchema);

    /// <inheritdoc />
    public async Task<IReadOnlyList<NumberSeries>> ListAsync(CancellationToken ct = default)
    {
        // Read fresh every time (no cache): the app changes the list and numbering must see changes at once.
        var all = await Client.GetAllAsync(new ContentQuery { OrderBy = "data/sortOrder/iv asc" }, ReadContext, ct);
        return all.Select(ToSeries).ToList();
    }

    /// <inheritdoc />
    public async Task<NumberSeries> CreateAsync(NumberSeries series, CancellationToken ct = default)
    {
        var created = await Client.CreateAsync(ToData(series), new ContentCreateOptions { Publish = true }, ct: ct);
        return ToSeries(created);
    }

    /// <inheritdoc />
    public Task UpdateAsync(NumberSeries series, CancellationToken ct = default) =>
        Client.UpdateAsync(series.Id, ToData(series), ct: ct);

    internal static NumberSeriesData ToData(NumberSeries s) => new()
    {
        Code = s.Code,
        Name = new Dictionary<string, string>(s.Name, StringComparer.OrdinalIgnoreCase),
        Format = s.Format,
        Reset = s.Reset.ToString(),
        StartNumber = s.StartNumber,
        DocumentTypes = s.DocumentTypes.ToList(),
        IsDefault = s.IsDefault,
        IsActive = s.IsActive,
        SortOrder = s.SortOrder,
    };

    internal static NumberSeries ToSeries(NumberSeriesContent content)
    {
        var d = content.Data;
        return new NumberSeries
        {
            Id = content.Id,
            Code = d.Code,
            Name = new Dictionary<string, string>(d.Name ?? [], StringComparer.OrdinalIgnoreCase),
            Format = d.Format,
            Reset = Enum.TryParse<NumberingReset>(d.Reset, ignoreCase: true, out var reset) ? reset : NumberingReset.Never,
            StartNumber = d.StartNumber is > 0 ? d.StartNumber.Value : 1,
            DocumentTypes = (d.DocumentTypes ?? []).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).ToList(),
            IsDefault = d.IsDefault ?? false,
            IsActive = d.IsActive ?? true,
            SortOrder = d.SortOrder ?? 0,
        };
    }
}
