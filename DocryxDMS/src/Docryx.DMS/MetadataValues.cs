using System.Globalization;
using Docryx.DMS.Model;

namespace Docryx.DMS;

/// <summary>
/// Validates metadata values against their field type and converts them to the canonical
/// string form that is stored and hashed (numbers invariant without trailing zeros, dates
/// <c>yyyy-MM-dd</c>, booleans <c>true</c>/<c>false</c>).
/// </summary>
public static class MetadataValues
{
    /// <summary>
    /// Returns the canonical form of <paramref name="value"/>, or null when it is empty (which
    /// removes the value). Input in the user's culture (e.g. <c>1 200,50</c> or <c>18.12.2026</c>) is accepted.
    /// </summary>
    /// <exception cref="MetadataValueException">The value does not match the field type.</exception>
    public static string? Normalize(MetadataFieldType type, string code, string? value, CultureInfo? culture = null)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        value = value.Trim();
        culture ??= CultureInfo.CurrentCulture;
        return type switch
        {
            MetadataFieldType.Number =>
                // Canonical form first (no group separators, so "2,5" is never read as 25), then the user's culture.
                decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ||
                decimal.TryParse(RemoveSpaces(value), NumberStyles.Number, culture, out n)
                    ? FormatNumber(n)
                    : throw new MetadataValueException(code, value, type),
            MetadataFieldType.Date =>
                DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ||
                DateOnly.TryParse(value, culture, DateTimeStyles.None, out d)
                    ? FormatDate(d)
                    : throw new MetadataValueException(code, value, type),
            MetadataFieldType.Boolean => value.ToLowerInvariant() switch
            {
                "true" or "1" or "yes" or "ano" => "true",
                "false" or "0" or "no" or "ne" => "false",
                _ => throw new MetadataValueException(code, value, type),
            },
            _ => value,
        };
    }

    /// <summary>Formats a canonical stored value for display in <paramref name="culture"/> (dates and numbers).</summary>
    public static string ToDisplay(MetadataFieldType type, string? value, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return type switch
        {
            _ when string.IsNullOrEmpty(value) => string.Empty,
            MetadataFieldType.Number when decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) =>
                n.ToString(culture),
            MetadataFieldType.Date when DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) =>
                d.ToString("d", culture),
            _ => value!,
        };
    }

    private static string RemoveSpaces(string value) =>
        new(value.Where(c => !char.IsWhiteSpace(c) && c != '\u00A0' && c != '\u202F').ToArray());

    /// <summary>Canonical number: invariant culture, no trailing zeros.</summary>
    public static string FormatNumber(decimal value) =>
        (value / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);

    /// <summary>Canonical date: <c>yyyy-MM-dd</c>.</summary>
    public static string FormatDate(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>Raised when a metadata value does not match its field type.</summary>
public sealed class MetadataValueException(string field, string value, MetadataFieldType type)
    : ArgumentException($"Value '{value}' of field '{field}' is not a valid {type}.")
{
    /// <summary>The field code.</summary>
    public string Field { get; } = field;

    /// <summary>The rejected value.</summary>
    public string Value { get; } = value;

    /// <summary>The expected type.</summary>
    public MetadataFieldType Type { get; } = type;
}

/// <summary>Raised when a value key is not a field of the document type's data dictionary.</summary>
public sealed class UnknownMetadataFieldException(string field, string dictionary)
    : ArgumentException($"'{field}' is not a field of data dictionary '{dictionary}'.")
{
    /// <summary>The rejected key.</summary>
    public string Field { get; } = field;

    /// <summary>The dictionary that was checked.</summary>
    public string Dictionary { get; } = dictionary;
}
