using System.Globalization;
using System.Text;
using Docryx.DMS.Model;

namespace Docryx.DMS;

/// <summary>
/// Format of document numbers of a <see cref="NumberSeries"/>. A format is literal text with
/// placeholders in braces:
/// <list type="table">
///   <item><term><c>{YYYY}</c></term><description>four-digit year, e.g. 2026</description></item>
///   <item><term><c>{YY}</c></term><description>two-digit year, e.g. 26</description></item>
///   <item><term><c>{MM}</c></term><description>two-digit month, e.g. 03</description></item>
///   <item><term><c>{N}</c>, <c>{N:5}</c></term><description>the counter, optionally zero-padded to 5 digits</description></item>
/// </list>
/// Example: <c>FAV{YYYY}_{N:5}</c> gives <c>FAV2026_00005</c>.
/// </summary>
public static class NumberFormat
{
    /// <summary>Largest padding width of the counter.</summary>
    public const int MaxWidth = 12;

    /// <summary>
    /// Checks a format: exactly one counter, only known placeholders, and the year (and month)
    /// present when the counter restarts every year (month), so numbers of different periods
    /// can never be equal.
    /// </summary>
    /// <exception cref="InvalidNumberFormatException">The format is not valid.</exception>
    public static void Validate(string format, NumberingReset reset)
    {
        var tokens = Parse(format);
        var counters = tokens.Count(t => t.Kind == TokenKind.Counter);
        if (counters != 1)
        {
            throw new InvalidNumberFormatException(format, InvalidNumberFormatReason.CounterCount);
        }

        var hasYear = tokens.Any(t => t.Kind is TokenKind.Year4 or TokenKind.Year2);
        var hasMonth = tokens.Any(t => t.Kind == TokenKind.Month);
        if ((reset == NumberingReset.Yearly && !hasYear) || (reset == NumberingReset.Monthly && !(hasYear && hasMonth)))
        {
            throw new InvalidNumberFormatException(format, InvalidNumberFormatReason.PeriodMissing);
        }
    }

    /// <summary>Formats the number with counter value <paramref name="sequence"/> issued on <paramref name="date"/>.</summary>
    public static string Format(string format, DateOnly date, long sequence)
    {
        var result = new StringBuilder();
        foreach (var token in Parse(format))
        {
            result.Append(token.Kind switch
            {
                TokenKind.Literal => token.Text,
                TokenKind.Year4 => date.Year.ToString("D4", CultureInfo.InvariantCulture),
                TokenKind.Year2 => (date.Year % 100).ToString("D2", CultureInfo.InvariantCulture),
                TokenKind.Month => date.Month.ToString("D2", CultureInfo.InvariantCulture),
                _ => sequence.ToString("D" + token.Width.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture),
            });
        }

        return result.ToString();
    }

    /// <summary>
    /// Key of the counter period that <paramref name="date"/> belongs to: empty for
    /// <see cref="NumberingReset.Never"/>, <c>2026</c> for yearly and <c>2026-03</c> for monthly series.
    /// </summary>
    public static string Period(NumberingReset reset, DateOnly date) => reset switch
    {
        NumberingReset.Yearly => date.ToString("yyyy", CultureInfo.InvariantCulture),
        NumberingReset.Monthly => date.ToString("yyyy-MM", CultureInfo.InvariantCulture),
        _ => string.Empty,
    };

    private enum TokenKind
    {
        Literal,
        Year4,
        Year2,
        Month,
        Counter,
    }

    private readonly record struct Token(TokenKind Kind, string Text = "", int Width = 1);

    private static List<Token> Parse(string format)
    {
        if (string.IsNullOrWhiteSpace(format))
        {
            throw new InvalidNumberFormatException(format ?? string.Empty, InvalidNumberFormatReason.CounterCount);
        }

        var tokens = new List<Token>();
        var literal = new StringBuilder();
        for (var i = 0; i < format.Length; i++)
        {
            var c = format[i];
            if (c == '}')
            {
                throw new InvalidNumberFormatException(format, InvalidNumberFormatReason.UnknownPlaceholder);
            }

            if (c != '{')
            {
                if (char.IsControl(c))
                {
                    throw new InvalidNumberFormatException(format, InvalidNumberFormatReason.UnknownPlaceholder);
                }

                literal.Append(c);
                continue;
            }

            var end = format.IndexOf('}', i);
            if (end < 0)
            {
                throw new InvalidNumberFormatException(format, InvalidNumberFormatReason.UnknownPlaceholder);
            }

            if (literal.Length > 0)
            {
                tokens.Add(new Token(TokenKind.Literal, literal.ToString()));
                literal.Clear();
            }

            tokens.Add(ParsePlaceholder(format, format[(i + 1)..end]));
            i = end;
        }

        if (literal.Length > 0)
        {
            tokens.Add(new Token(TokenKind.Literal, literal.ToString()));
        }

        return tokens;
    }

    private static Token ParsePlaceholder(string format, string name)
    {
        switch (name)
        {
            case "YYYY":
                return new Token(TokenKind.Year4);
            case "YY":
                return new Token(TokenKind.Year2);
            case "MM":
                return new Token(TokenKind.Month);
            case "N":
                return new Token(TokenKind.Counter);
        }

        if (name.StartsWith("N:", StringComparison.Ordinal)
            && int.TryParse(name.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var width)
            && width is >= 1 and <= MaxWidth)
        {
            return new Token(TokenKind.Counter, Width: width);
        }

        throw new InvalidNumberFormatException(format, InvalidNumberFormatReason.UnknownPlaceholder);
    }
}

/// <summary>Why a number format was rejected.</summary>
public enum InvalidNumberFormatReason
{
    /// <summary>The format does not contain exactly one counter <c>{N}</c>.</summary>
    CounterCount,

    /// <summary>An unknown placeholder or a stray brace.</summary>
    UnknownPlaceholder,

    /// <summary>The counter restarts every year (month) but the format lacks the year (month).</summary>
    PeriodMissing,
}

/// <summary>Raised when a number format is not valid.</summary>
public sealed class InvalidNumberFormatException(string format, InvalidNumberFormatReason reason)
    : ArgumentException($"Number format '{format}' is not valid: {reason}.")
{
    /// <summary>The rejected format.</summary>
    public string Format { get; } = format;

    /// <summary>Why it was rejected.</summary>
    public InvalidNumberFormatReason Reason { get; } = reason;
}
