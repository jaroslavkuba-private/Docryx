using Docryx.AD.Squidex;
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


    private readonly SquidexMetadataOptions options = options.Value;
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly Dictionary<string, Entry> cache = [];

    private sealed record Entry(DateTimeOffset LoadedAt, LookupTable Table, IReadOnlySet<string> Fields);
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <inheritdoc />
    public async Task<LookupTable> GetAsync(string name, CancellationToken ct = default) => (await LoadAsync(name, ct)).Table;

    private async Task<Entry> LoadAsync(string name, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (cache.TryGetValue(name, out var cached) && clock.GetUtcNow() - cached.LoadedAt < options.ReferenceCacheDuration)
            {
                return cached;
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
            var fields = schema.Fields.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
            var order = DefaultOrder(fields);
            var client = factory.Client.DynamicContents(name);

            // Small lists are loaded whole; large ones (e.g. postal codes) only their first page,
            // the rest is searched on the server (QueryAsync, FindAsync).
            var first = await client.GetAsync(
                new ContentQuery { OrderBy = order, Top = SquidexPaging.PageSize }, QueryContext.Default.Unpublished(), ct);
            var partial = first.Total > LookupDefaults.FullLoadLimit;
            var items = partial || first.Items.Count >= first.Total
                ? first.Items
                : await client.GetAllAsync(new ContentQuery { OrderBy = order }, QueryContext.Default.Unpublished(), ct);

            var table = new LookupTable
            {
                Name = schema.Name,
                Label = Label(schema.Properties?.Label),
                Columns = columns,
                Rows = items.Select(c => ToRow(c, columns)).ToList(),
                IsPartial = partial,
                Total = (int)Math.Max(first.Total, items.Count),
            };
            var entry = new Entry(clock.GetUtcNow(), table, fields);
            cache[name] = entry;
            return entry;
        }
        finally
        {
            gate.Release();
        }
    }

    // Ordered by sortOrder, then by code (lists without a sort order, e.g. postal codes); id keeps paging stable.
    private static string DefaultOrder(IReadOnlySet<string> fields) => string.Join(", ", new[]
    {
        fields.Contains(SortOrderField) ? $"data/{SortOrderField}/iv asc" : null,
        fields.Contains(LookupTable.CodeColumn) ? $"data/{LookupTable.CodeColumn}/iv asc" : null,
        "id asc",
    }.OfType<string>());

    /// <inheritdoc />
    public async Task<LookupPage> QueryAsync(string name, LookupQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var entry = await LoadAsync(name, ct);
        if (!entry.Table.IsPartial)
        {
            var rows = entry.Table.Query(query.Search, query.SortColumn, query.Descending, query.Culture, query.IncludeHidden);
            return new LookupPage(rows.Skip(query.Skip).Take(query.Take).ToList(), rows.Count);
        }

        var culture = query.Culture ?? CultureInfo.CurrentUICulture;
        var filter = Filter(entry, query, culture);
        var order = query.SortColumn is { } sort && entry.Table.Find(sort) is { } column
            ? $"data/{column.Code}/{(column.IsLocalized ? culture.TwoLetterISOLanguageName : "iv")} {(query.Descending ? "desc" : "asc")}, id asc"
            : DefaultOrder(entry.Fields);

        var client = factory.Client.DynamicContents(name);
        var found = new List<LookupRow>();
        long total = 0;
        // Squidex returns at most 200 entries per request: ask page by page until "take" are collected.
        while (true)
        {
            var page = await client.GetAsync(
                new ContentQuery { Filter = filter, OrderBy = order, Skip = query.Skip + found.Count, Top = Math.Min(SquidexPaging.PageSize, query.Take - found.Count) },
                QueryContext.Default.Unpublished(), ct);
            total = page.Total;
            found.AddRange(page.Items.Select(c => ToRow(c, entry.Table.Columns)));
            if (page.Items.Count == 0 || found.Count >= query.Take || query.Skip + found.Count >= total)
            {
                break;
            }
        }

        return new LookupPage(found, (int)total);
    }

    /// <summary>
    /// OData filter of a server search: hidden entries left out unless asked for, and every word of the
    /// search in the <c>search</c> field (folded text filled by the schema script) or, for schemas
    /// without it, in some text column. Squidex compares <c>contains</c> ignoring case.
    /// </summary>
    internal static string? Filter(LookupTable table, IReadOnlySet<string> fields, LookupQuery query, CultureInfo culture)
    {
        var parts = new List<string>();
        if (!query.IncludeHidden && fields.Contains(IsActiveField))
        {
            parts.Add($"data/{IsActiveField}/iv ne false");
        }

        foreach (var word in (query.Search ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (fields.Contains(SearchField))
            {
                parts.Add($"contains(data/{SearchField}/iv,{Literal(SearchFolding.Fold(word))})");
                continue;
            }

            var any = table.Columns.Where(c => c.Type == StructureFieldType.Text)
                .Select(c => $"contains(data/{c.Code}/{(c.IsLocalized ? culture.TwoLetterISOLanguageName : "iv")},{Literal(word)})")
                .ToList();
            if (any.Count > 0)
            {
                parts.Add("(" + string.Join(" or ", any) + ")");
            }
        }

        return parts.Count == 0 ? null : string.Join(" and ", parts);
    }

    private static string? Filter(Entry entry, LookupQuery query, CultureInfo culture) => Filter(entry.Table, entry.Fields, query, culture);

    /// <summary>OData string literal (single quotes doubled).</summary>
    internal static string Literal(string text) => "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";

    /// <inheritdoc />
    public async Task<IReadOnlyList<LookupRow>> FindAsync(string name, string column, IReadOnlyCollection<string> values, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        var entry = await LoadAsync(name, ct);
        var table = entry.Table;
        if (!table.IsPartial || table.Find(column) is not { } c)
        {
            return table.Rows.Where(r => values.Any(v => new LookupTable { Name = table.Name, Columns = table.Columns, Rows = [r] }.Contains(column, v))).ToList();
        }

        var client = factory.Client.DynamicContents(name);
        var found = new List<LookupRow>();
        foreach (var chunk in values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Chunk(20))
        {
            var filter = EqualsFilter(c, chunk);
            if (filter is null)
            {
                continue;
            }

            var items = await client.GetAllAsync(new ContentQuery { Filter = filter }, QueryContext.Default.Unpublished(), ct);
            found.AddRange(items.Select(i => ToRow(i, table.Columns)));
        }

        // Squidex compares "eq" exactly: keep the entries that match ignoring case, as LookupTable.Contains does.
        return found.Where(r => values.Any(v => new LookupTable { Name = table.Name, Columns = table.Columns, Rows = [r] }.Contains(column, v)))
            .DistinctBy(r => r.Id).ToList();
    }

    /// <summary>OData filter for entries whose column equals one of the values (as typed, upper and lower case).</summary>
    internal static string? EqualsFilter(LookupColumn column, IEnumerable<string> values)
    {
        var partitions = column.IsLocalized ? new[] { "cs", "en" } : ["iv"];
        var parts = new List<string>();
        foreach (var value in values)
        {
            if (column.Type == StructureFieldType.Number)
            {
                if (decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
                {
                    parts.Add($"data/{column.Code}/iv eq {number.ToString(CultureInfo.InvariantCulture)}");
                }

                continue;
            }

            foreach (var variant in new[] { value, value.ToUpperInvariant(), value.ToLowerInvariant() }.Distinct(StringComparer.Ordinal))
            {
                parts.AddRange(partitions.Select(p => $"data/{column.Code}/{p} eq {Literal(variant)}"));
            }
        }

        return parts.Count == 0 ? null : string.Join(" or ", parts);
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
            data[SortOrderField] = new JObject { ["iv"] = (table.Total + 1) * 10 };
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
