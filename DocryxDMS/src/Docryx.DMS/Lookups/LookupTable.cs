using System.Globalization;
using Docryx.DMS.Structures;

namespace Docryx.DMS.Lookups;

/// <summary>A column of a lookup list (číselník): one field of its Squidex schema.</summary>
public sealed class LookupColumn
{
    /// <summary>Field name, e.g. <c>code</c>.</summary>
    public required string Code { get; init; }

    /// <summary>Data type (text, number, date or yes/no).</summary>
    public StructureFieldType Type { get; init; }

    /// <summary>Whether the values are localized (Squidex field partitioned by language).</summary>
    public bool IsLocalized { get; init; }

    /// <summary>Whether every entry must have a value.</summary>
    public bool IsRequired { get; init; }

    /// <summary>Whether no two entries may have the same value (e.g. the code of a currency, but not a postal code shared by several places).</summary>
    public bool IsUnique { get; init; }

    /// <summary>Localized labels: language → text.</summary>
    public IReadOnlyDictionary<string, string> Name { get; init; } = new Dictionary<string, string>();

    /// <summary>Label in the current UI culture (falls back to the code).</summary>
    public string DisplayName => Localization.Resolve(Name, CultureInfo.CurrentUICulture, null) ?? Code;
}

/// <summary>One entry of a lookup list.</summary>
public sealed class LookupRow
{
    /// <summary>Id of the entry (Squidex content id); null for a new entry.</summary>
    public string? Id { get; init; }

    /// <summary>
    /// False for a hidden entry: it is not offered any more, but documents that already hold its
    /// value still show it. Entries are hidden, never deleted.
    /// </summary>
    public bool IsActive { get; init; } = true;

    /// <summary>Values in canonical text form (numbers invariant, dates <c>yyyy-MM-dd</c>, booleans <c>true</c>/<c>false</c>).</summary>
    public IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>();

    /// <summary>Values of localized columns: column → language → text.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Localized { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>();

    /// <summary>Value of a column (localized columns in <paramref name="culture"/>), or null.</summary>
    public string? Get(string column, CultureInfo? culture = null) =>
        Localized.TryGetValue(column, out var texts)
            ? Localization.Resolve(texts, culture ?? CultureInfo.CurrentUICulture, null)
            : Values.GetValueOrDefault(column);
}

/// <summary>
/// A lookup list (číselník): any Squidex schema whose entries are offered in the generic lookup
/// window, e.g. currencies, units or countries. The columns come from the schema fields.
/// </summary>
public sealed class LookupTable
{
    /// <summary>Name of the Squidex schema, e.g. <c>lookup-currencies</c>.</summary>
    public required string Name { get; init; }

    /// <summary>Localized title.</summary>
    public IReadOnlyDictionary<string, string> Label { get; init; } = new Dictionary<string, string>();

    /// <summary>Columns in schema order.</summary>
    public required IReadOnlyList<LookupColumn> Columns { get; init; }

    /// <summary>
    /// Entries in list order, hidden ones included (see <see cref="LookupRow.IsActive"/>). For a
    /// partial list (<see cref="IsPartial"/>) only the first page and the entries resolved later.
    /// </summary>
    public required IReadOnlyList<LookupRow> Rows { get; init; }

    /// <summary>
    /// True when <see cref="Rows"/> holds only part of a large list (e.g. postal codes). Searching,
    /// sorting and checking values then go to the server (<see cref="ILookupProvider.QueryAsync"/>,
    /// <see cref="ILookupProvider.FindAsync"/>).
    /// </summary>
    public bool IsPartial { get; init; }

    /// <summary>Number of entries in the whole list, hidden ones included.</summary>
    public int Total
    {
        get => total ?? Rows.Count;
        init => total = value;
    }

    private readonly int? total;

    /// <summary>The same list with <paramref name="extra"/> entries added (entries with the same id are replaced).</summary>
    public LookupTable WithRows(IEnumerable<LookupRow> extra)
    {
        ArgumentNullException.ThrowIfNull(extra);
        var rows = Rows.ToList();
        foreach (var row in extra)
        {
            var index = row.Id is null ? -1 : rows.FindIndex(r => r.Id == row.Id);
            if (index >= 0)
            {
                rows[index] = row;
            }
            else
            {
                rows.Add(row);
            }
        }

        return new LookupTable { Name = Name, Label = Label, Columns = Columns, Rows = rows, IsPartial = IsPartial, Total = Math.Max(Total, rows.Count) };
    }

    /// <summary>Title in the current UI culture (falls back to the schema name).</summary>
    public string DisplayName => Localization.Resolve(Label, CultureInfo.CurrentUICulture, null) ?? Name;

    /// <summary>Column with the code of an entry.</summary>
    public const string CodeColumn = "code";

    /// <summary>Column with the description of an entry.</summary>
    public const string DescriptionColumn = "description";

    /// <summary>
    /// "code - description" of an entry in <paramref name="culture"/> (just one of them when the
    /// other is missing), the same text Squidex shows in reference fields.
    /// </summary>
    public static string Caption(LookupRow row, CultureInfo? culture = null) =>
        string.Join(" - ", new[] { row.Get(CodeColumn, culture), row.Get(DescriptionColumn, culture) }.Where(t => !string.IsNullOrWhiteSpace(t)));

    /// <summary>
    /// "code - description" of the entry whose <paramref name="column"/> equals <paramref name="value"/>,
    /// or null when there is no such entry or several (e.g. a postal code shared by several places).
    /// </summary>
    public string? CaptionOf(string column, string? value, CultureInfo? culture = null)
    {
        if (string.IsNullOrWhiteSpace(value) || Find(column) is not { } c)
        {
            return null;
        }

        var matches = Rows.Where(r => c.Type == StructureFieldType.Number
            ? decimal.TryParse(r.Get(column, culture), NumberStyles.Number, CultureInfo.InvariantCulture, out var a) &&
              decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var b) && a == b
            : string.Equals(r.Get(column, culture), value.Trim(), StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return matches.Count == 1 ? Caption(matches[0], culture) : null;
    }

    /// <summary>
    /// Whether some entry (hidden ones too, so older documents stay valid) has <paramref name="value"/>
    /// in <paramref name="column"/>: numbers compared by value, texts ignoring case and, for localized
    /// columns, in any language. False when the column does not exist.
    /// </summary>
    public bool Contains(string column, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || Find(column) is not { } c)
        {
            return false;
        }

        var text = value.Trim();
        if (c.Type == StructureFieldType.Number)
        {
            return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var wanted) &&
                Rows.Any(r => decimal.TryParse(r.Get(column), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) && n == wanted);
        }

        return Rows.Any(r => r.Localized.TryGetValue(column, out var texts)
            ? texts.Values.Any(t => string.Equals(t, text, StringComparison.OrdinalIgnoreCase))
            : string.Equals(r.Values.GetValueOrDefault(column), text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Finds a column by code, or null.</summary>
    public LookupColumn? Find(string code) => Columns.FirstOrDefault(c => c.Code == code);

    /// <summary>
    /// Entries containing <paramref name="search"/> in any column (case and diacritics are ignored, every
    /// word must match somewhere), sorted by <paramref name="sortColumn"/> (numbers and dates by value).
    /// Hidden entries are left out unless <paramref name="includeHidden"/>.
    /// </summary>
    public IReadOnlyList<LookupRow> Query(
        string? search, string? sortColumn = null, bool descending = false, CultureInfo? culture = null, bool includeHidden = false)
    {
        culture ??= CultureInfo.CurrentUICulture;
        var words = SearchFolding.Fold(search).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var texts = words.Length == 0 ? null : SearchTexts(culture);
        IEnumerable<LookupRow> rows = Rows
            .Select((r, i) => (Row: r, Index: i))
            .Where(x => includeHidden || x.Row.IsActive)
            .Where(x => texts is null || words.All(w => texts[x.Index].Contains(w, StringComparison.Ordinal)))
            .Select(x => x.Row);

        if (sortColumn is not null && Find(sortColumn) is { } column)
        {
            var comparer = Comparer<LookupRow>.Create((a, b) => Compare(column, a.Get(column.Code, culture), b.Get(column.Code, culture), culture));
            rows = descending ? rows.OrderByDescending(r => r, comparer) : rows.OrderBy(r => r, comparer);
        }

        return rows.ToList();
    }

    // Folded text of every row (all columns), built once per culture: long lists such as postal codes stay fast.
    private readonly Dictionary<string, string[]> searchTexts = new(StringComparer.Ordinal);

    private string[] SearchTexts(CultureInfo culture)
    {
        lock (searchTexts)
        {
            if (!searchTexts.TryGetValue(culture.Name, out var texts))
            {
                // Each cell also without spaces, so "50601" finds the postal code "506 01".
                texts = Rows.Select(r => string.Join('\n', Columns.Select(c => SearchFolding.Fold(Display(r, c, culture)))
                    .Select(t => t.Contains(' ', StringComparison.Ordinal) ? t + "\t" + t.Replace(" ", string.Empty, StringComparison.Ordinal) : t))).ToArray();
                searchTexts[culture.Name] = texts;
            }

            return texts;
        }
    }

    /// <summary>Value of a cell formatted for display in <paramref name="culture"/>.</summary>
    public static string Display(LookupRow row, LookupColumn column, CultureInfo? culture = null)
    {
        var value = row.Get(column.Code, culture);
        return column.IsLocalized
            ? value ?? string.Empty
            : MetadataValues.ToDisplay(column.Type switch
            {
                StructureFieldType.Number => Model.MetadataFieldType.Number,
                StructureFieldType.Date => Model.MetadataFieldType.Date,
                StructureFieldType.Boolean => Model.MetadataFieldType.Boolean,
                _ => Model.MetadataFieldType.Text,
            }, value, culture);
    }

    private static int Compare(LookupColumn column, string? a, string? b, CultureInfo culture)
    {
        if (a is null || b is null)
        {
            return (a is null ? 1 : 0) - (b is null ? 1 : 0); // empty values last
        }

        return column.Type == StructureFieldType.Number &&
               decimal.TryParse(a, NumberStyles.Number, CultureInfo.InvariantCulture, out var x) &&
               decimal.TryParse(b, NumberStyles.Number, CultureInfo.InvariantCulture, out var y)
            ? x.CompareTo(y)
            : string.Compare(a, b, culture, CompareOptions.IgnoreCase); // dates sort as yyyy-MM-dd text
    }
}

/// <summary>What to show of a lookup list: a search, a sort order and one page.</summary>
public sealed record LookupQuery
{
    /// <summary>Words to find (case and diacritics are ignored, every word must match).</summary>
    public string? Search { get; init; }

    /// <summary>Column to sort by, or null for the list order.</summary>
    public string? SortColumn { get; init; }

    /// <summary>Sort descending.</summary>
    public bool Descending { get; init; }

    /// <summary>Include hidden entries.</summary>
    public bool IncludeHidden { get; init; }

    /// <summary>Number of entries to skip.</summary>
    public int Skip { get; init; }

    /// <summary>Number of entries to return.</summary>
    public int Take { get; init; } = LookupDefaults.PageSize;

    /// <summary>Culture of localized columns, or null for the UI culture.</summary>
    public System.Globalization.CultureInfo? Culture { get; init; }
}

/// <summary>One page of matching entries and the number of all matching entries.</summary>
public sealed record LookupPage(IReadOnlyList<LookupRow> Rows, int Total);

/// <summary>Defaults of lookup lists.</summary>
public static class LookupDefaults
{
    /// <summary>Entries loaded at once by the lookup window (setting <c>lookups/pageSize</c>).</summary>
    public const int PageSize = 200;

    /// <summary>Lists with at most this many entries are loaded whole; larger ones page by page.</summary>
    public const int FullLoadLimit = 1000;
}

/// <summary>Supplies lookup lists by schema name and saves their entries.</summary>
public interface ILookupProvider
{
    /// <summary>
    /// The lookup list with its columns and entries. A large list comes back partial
    /// (<see cref="LookupTable.IsPartial"/>) with its first page only.
    /// </summary>
    /// <exception cref="UnknownLookupException">No such schema exists.</exception>
    Task<LookupTable> GetAsync(string name, CancellationToken ct = default);

    /// <summary>Searches and sorts the whole list and returns one page.</summary>
    async Task<LookupPage> QueryAsync(string name, LookupQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = (await GetAsync(name, ct)).Query(query.Search, query.SortColumn, query.Descending, query.Culture, query.IncludeHidden);
        return new LookupPage(rows.Skip(query.Skip).Take(query.Take).ToList(), rows.Count);
    }

    /// <summary>
    /// Entries (hidden ones too) whose <paramref name="column"/> holds one of <paramref name="values"/>
    /// (texts ignoring case, localized columns in any language).
    /// </summary>
    async Task<IReadOnlyList<LookupRow>> FindAsync(string name, string column, IReadOnlyCollection<string> values, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        var table = await GetAsync(name, ct);
        return table.Rows.Where(r => values.Any(v => new LookupTable { Name = table.Name, Columns = table.Columns, Rows = [r] }.Contains(column, v))).ToList();
    }

    /// <summary>
    /// Adds an entry (<see cref="LookupRow.Id"/> null) or replaces the values of an existing one, its
    /// <see cref="LookupRow.IsActive"/> flag included. Entries are never deleted. Returns the saved entry.
    /// </summary>
    /// <exception cref="UnknownLookupException">No such schema exists.</exception>
    Task<LookupRow> SaveAsync(string name, LookupRow row, CancellationToken ct = default);
}

/// <summary>Why an entry of a lookup list cannot be saved.</summary>
public enum LookupEntryProblem
{
    /// <summary>A required column is empty.</summary>
    Required,

    /// <summary>The value does not match the column type.</summary>
    InvalidValue,

    /// <summary>Another entry already has this code.</summary>
    DuplicateCode,
}

/// <summary>Raised when an entry of a lookup list is not valid.</summary>
public sealed class LookupEntryException(LookupColumn column, LookupEntryProblem problem, string? value = null)
    : InvalidOperationException($"Column '{column.Code}' of the lookup entry: {problem} ('{value}').")
{
    /// <summary>The column.</summary>
    public LookupColumn Column { get; } = column;

    /// <summary>The problem.</summary>
    public LookupEntryProblem Problem { get; } = problem;

    /// <summary>The offending value, if any.</summary>
    public string? Value { get; } = value;
}

/// <summary>Raised when a lookup list (schema) does not exist.</summary>
public sealed class UnknownLookupException(string name)
    : InvalidOperationException($"Lookup list (schema) '{name}' does not exist.")
{
    /// <summary>The missing schema name.</summary>
    public string Name { get; } = name;
}
