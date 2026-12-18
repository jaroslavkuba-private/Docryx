using System.Globalization;

namespace Docryx.DMS.Model;

/// <summary>When the counter of a number series starts again from its start number.</summary>
public enum NumberingReset
{
    /// <summary>One continuous counter.</summary>
    Never = 0,

    /// <summary>A new counter every calendar year (the format must contain the year).</summary>
    Yearly = 1,

    /// <summary>A new counter every month (the format must contain the year and the month).</summary>
    Monthly = 2,
}

/// <summary>
/// A number series (Czech "evidenční řada"): the rule by which documents of one or more types
/// get their document number, e.g. <c>FAV{YYYY}_{N:5}</c> → <c>FAV2026_00005</c>.
/// Series are stored in the Squidex schema <c>number-series</c> and managed from the app;
/// the counters live in MongoDB so that numbers are allocated atomically.
/// </summary>
public sealed class NumberSeries
{
    /// <summary>Store id (the Squidex content id).</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Stable, language-neutral code, e.g. <c>FAV</c>. Fixed once the series exists; documents record it.</summary>
    public required string Code { get; init; }

    /// <summary>Localized display names: language → text.</summary>
    public IReadOnlyDictionary<string, string> Name { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Number format, see <see cref="NumberFormat"/>.</summary>
    public required string Format { get; init; }

    /// <summary>When the counter starts again.</summary>
    public NumberingReset Reset { get; init; } = NumberingReset.Yearly;

    /// <summary>
    /// First number of every counter period. Raising it later makes the counter jump to it
    /// (e.g. to continue numbering taken over from another system); lowering it has no effect
    /// on numbers already issued.
    /// </summary>
    public long StartNumber { get; init; } = 1;

    /// <summary>Document type codes the series may be used for (at least one).</summary>
    public IReadOnlyList<string> DocumentTypes { get; init; } = [];

    /// <summary>Whether new documents of the series' types get a number from it automatically.</summary>
    public bool IsDefault { get; init; }

    /// <summary>Inactive series issue no new numbers; numbers already issued stay.</summary>
    public bool IsActive { get; init; } = true;

    /// <summary>Position in lists (ascending).</summary>
    public int SortOrder { get; init; }

    /// <summary>Display name in the current UI culture (falls back to the code).</summary>
    public string DisplayName => Localization.Resolve(Name, CultureInfo.CurrentUICulture, null) ?? Code;

    /// <summary>Whether documents of <paramref name="documentType"/> may be numbered from this series.</summary>
    public bool AppliesTo(string documentType) => DocumentTypes.Contains(documentType, StringComparer.Ordinal);

    /// <inheritdoc />
    public override string ToString() => DisplayName;
}

/// <summary>Input for creating or changing a number series.</summary>
/// <param name="Code">Language-neutral code (letters, digits, <c>-</c>, <c>_</c>); ignored when changing a series.</param>
/// <param name="Name">Localized names (language → text).</param>
/// <param name="Format">Number format, e.g. <c>FAV{YYYY}_{N:5}</c>.</param>
/// <param name="Reset">When the counter starts again.</param>
/// <param name="StartNumber">First number of every counter period.</param>
/// <param name="DocumentTypes">Document type codes the series is for.</param>
/// <param name="IsDefault">Number new documents of these types automatically.</param>
/// <param name="IsActive">Whether new numbers can be issued.</param>
public sealed record NumberSeriesDefinition(
    string Code,
    IReadOnlyDictionary<string, string> Name,
    string Format,
    NumberingReset Reset,
    long StartNumber,
    IReadOnlyList<string> DocumentTypes,
    bool IsDefault = false,
    bool IsActive = true);

/// <summary>A document number issued from a series.</summary>
/// <param name="Series">Code of the series.</param>
/// <param name="Period">Counter period (<c>""</c>, <c>2026</c> or <c>2026-12</c>).</param>
/// <param name="Sequence">Position in the period's counter.</param>
/// <param name="Number">The formatted document number.</param>
public sealed record IssuedNumber(string Series, string Period, long Sequence, string Number);
