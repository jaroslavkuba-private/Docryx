using System.Globalization;
using Docryx.DMS.Lookups;
using Docryx.DMS.Structures;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using global::Squidex.ClientLibrary;

namespace Docryx.DMS.Squidex;

/// <summary>
/// Reads any Squidex schema as a lookup list (číselník). Columns are the visible String, Number,
/// DateTime and Boolean fields in schema order (fields partitioned by language are localized). Two
/// field names have a fixed meaning and are not shown as columns: <c>sortOrder</c> orders the
/// entries, <c>isActive</c> = false hides an entry, <c>display</c> ("code - description", filled by
/// the schema script) is what Squidex shows in reference fields and <c>search</c> helps the Squidex
/// full-text search (e.g. a postal code without the space); <c>title</c> is the older display field. Drafts and hidden entries are
/// included (hidden ones are marked). Entries are added and updated (patched), never deleted. Lists are cached for
/// <see cref="SquidexMetadataOptions.ReferenceCacheDuration"/>.
/// </summary>
public sealed class SquidexLookupProvider(
    SquidexClientFactory factory,
    IOptions<SquidexMetadataOptions> options,
    TimeProvider? clock = null) : ILookupProvider
{
    /// <summary>Field that orders the entries.</summary>
    public const string SortOrderField = "sortOrder";

    /// <summary>Field that hides an entry when false.</summary>
    public const string IsActiveField = "isActive";

    /// <summary>Display text ("code - description") filled by the schema script, shown by Squidex in reference fields.</summary>
    public const string DisplayField = "display";

    /// <summary>Search text filled by the schema script (Squidex full-text search).</summary>
    public const string SearchField = "search";

    /// <summary>Older, localized display field (replaced by <see cref="DisplayField"/>).</summary>
    public const string TitleField = "title";

    /// <summary>Entries read per request; longer lists (e.g. postal codes) are read page by page.</summary>
    public const int PageSize = 1000;

    private readonly SquidexMetadataOptions options = options.Value;
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly Dictionary<string, (DateTimeOffset LoadedAt, LookupTable Table)> cache = [];
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <inheritdoc />
    public async Task<LookupTable> GetAsync(string name, CancellationToken ct = default)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (cache.TryGetValue(name, out var cached) && clock.GetUtcNow() - cached.LoadedAt < options.ReferenceCacheDuration)
            {
                return cached.Table;
            }

            SchemaDto schema;
            try
            {
                schema = await factory.Client.Schemas.GetSchemaAsync(name, ct);
            }
            catch (SquidexException ex) when (ex.StatusCode == 404)
            {
                throw new UnknownLookupException(name);
            }

            var columns = ToColumns(schema);
            // Ordered by sortOrder, then by code (lists without a sort order, e.g. postal codes); id keeps paging stable.
            var order = string.Join(", ", new[]
            {
                schema.Fields.Any(f => f.Name == SortOrderField) ? $"data/{SortOrderField}/iv asc" : null,
                schema.Fields.Any(f => f.Name == LookupTable.CodeColumn) ? $"data/{LookupTable.CodeColumn}/iv asc" : null,
                "id asc",
            }.OfType<string>());
            var rows = new List<LookupRow>();
            while (true)
            {
                var page = await factory.Client.DynamicContents(name).GetAsync(
                    new ContentQuery { OrderBy = order, Skip = rows.Count, Top = PageSize }, QueryContext.Default.Unpublished(), ct);
                rows.AddRange(page.Items.Select(c => ToRow(c, columns)));
                if (page.Items.Count < PageSize || rows.Count >= page.Total)
                {
                    break;
                }
            }

            var table = new LookupTable
            {
                Name = schema.Name,
                Label = Label(schema.Properties?.Label),
                Columns = columns,
                Rows = rows,
            };
            cache[name] = (clock.GetUtcNow(), table);
            return table;
        }
        finally
        {
            gate.Release();
        }
    }

    internal static IReadOnlyList<LookupColumn> ToColumns(SchemaDto schema) => schema.Fields
        .Where(f => !f.IsHidden && f.Name is not SortOrderField and not IsActiveField and not TitleField and not DisplayField and not SearchField)
        .Select(f => (Field: f, Type: f.Properties switch
        {
            StringFieldPropertiesDto => StructureFieldType.Text,
            NumberFieldPropertiesDto => StructureFieldType.Number,
            DateTimeFieldPropertiesDto => StructureFieldType.Date,
            BooleanFieldPropertiesDto => StructureFieldType.Boolean,
            _ => (StructureFieldType?)null,
        }))
        .Where(x => x.Type is not null)
        .Select(x => new LookupColumn
        {
            Code = x.Field.Name,
            Type = x.Type!.Value,
            IsLocalized = string.Equals(x.Field.Partitioning, "language", StringComparison.OrdinalIgnoreCase),
            IsRequired = x.Field.Properties.IsRequired,
            IsUnique = x.Field.Properties is StringFieldPropertiesDto { IsUnique: true } or NumberFieldPropertiesDto { IsUnique: true },
            Name = Label(x.Field.Properties.Label),
        })
        .ToList();

    internal static LookupRow ToRow(DynamicContent content, IReadOnlyList<LookupColumn> columns)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var localized = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var column in columns)
        {
            if (!content.Data.TryGetValue(column.Code, out var field) || field is not JObject partitions)
            {
                continue;
            }

            if (column.IsLocalized)
            {
                localized[column.Code] = partitions.Properties()
                    .Where(p => p.Value.Type != JTokenType.Null)
                    .ToDictionary(p => p.Name, p => p.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            }
            else if (partitions["iv"] is { Type: not JTokenType.Null } token && Canonical(column.Type, token) is { } value)
            {
                values[column.Code] = value;
            }
        }

        return new LookupRow { Id = content.Id, Values = values, Localized = localized, IsActive = IsActive(content) };
    }

    /// <inheritdoc />
    public async Task<LookupRow> SaveAsync(string name, LookupRow row, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        var table = await GetAsync(name, ct);
        var fields = (await factory.Client.Schemas.GetSchemaAsync(name, ct)).Fields;
        var hasSortOrder = fields.Any(f => f.Name == SortOrderField);
        if (!row.IsActive && fields.All(f => f.Name != IsActiveField))
        {
            throw new InvalidOperationException($"Lookup list '{name}' has no '{IsActiveField}' field, so its entries cannot be hidden.");
        }

        var data = ToData(row, table.Columns, fields.Any(f => f.Name == IsActiveField));
        if (row.Id is null && hasSortOrder)
        {
            data[SortOrderField] = new JObject { ["iv"] = (table.Rows.Count + 1) * 10 };
        }

        var client = factory.Client.DynamicContents(name);
        DynamicContent saved;
        try
        {
            // A patch changes only the columns shown in the window; sortOrder and title (schema script) stay.
            saved = row.Id is null
                ? await client.CreateAsync(data, new ContentCreateOptions { Publish = true }, ct: ct)
                : await client.PatchAsync(row.Id, data, ct: ct);
        }
        finally
        {
            await Forget(name, ct);
        }

        return ToRow(saved, table.Columns);
    }

    internal static DynamicData ToData(LookupRow row, IReadOnlyList<LookupColumn> columns, bool withActive = true)
    {
        var data = new DynamicData();
        foreach (var column in columns)
        {
            if (column.IsLocalized)
            {
                var texts = new JObject();
                foreach (var (language, text) in row.Localized.GetValueOrDefault(column.Code) ?? new Dictionary<string, string>())
                {
                    texts[language] = text;
                }

                data[column.Code] = texts;
            }
            else
            {
                data[column.Code] = new JObject { ["iv"] = row.Values.GetValueOrDefault(column.Code) is { } value ? Token(column.Type, value) : JValue.CreateNull() };
            }
        }

        if (withActive)
        {
            data[IsActiveField] = new JObject { ["iv"] = row.IsActive };
        }

        return data;
    }

    private static JToken Token(StructureFieldType type, string value) => type switch
    {
        StructureFieldType.Number => decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture),
        StructureFieldType.Date => value + "T00:00:00Z",
        StructureFieldType.Boolean => value == "true",
        _ => value,
    };

    private async Task Forget(string name, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            cache.Remove(name);
        }
        finally
        {
            gate.Release();
        }
    }

    private static bool IsActive(DynamicContent content) =>
        !(content.Data.TryGetValue(IsActiveField, out var field) && field is JObject o && o["iv"] is { Type: JTokenType.Boolean } v && !v.Value<bool>());

    private static string? Canonical(StructureFieldType type, JToken token) => type switch
    {
        StructureFieldType.Number when token.Type is JTokenType.Integer or JTokenType.Float =>
            token.Value<decimal>().ToString(CultureInfo.InvariantCulture),
        StructureFieldType.Date => token.Type == JTokenType.Date
            ? token.Value<DateTime>().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : token.Value<string>() is { Length: >= 10 } text ? text[..10] : null,
        StructureFieldType.Boolean when token.Type == JTokenType.Boolean => token.Value<bool>() ? "true" : "false",
        StructureFieldType.Text => token.Type == JTokenType.String ? token.Value<string>() : token.ToString(Newtonsoft.Json.Formatting.None),
        _ => null,
    };

    private static Dictionary<string, string> Label(string? label) =>
        string.IsNullOrWhiteSpace(label) ? [] : new Dictionary<string, string> { [Localization.MasterLanguage] = label };
}
