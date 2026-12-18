using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Docryx.DMS.Model;

namespace Docryx.DMS.Structures;

/// <summary>What is wrong with a value of structured data.</summary>
public enum StructuredDataProblem
{
    /// <summary>A required value is missing (or a required collection has no item).</summary>
    Required,

    /// <summary>The value does not match the field type.</summary>
    InvalidValue,

    /// <summary>The value is not one of the allowed values.</summary>
    NotAllowed,

    /// <summary>The number is below the minimum.</summary>
    TooSmall,

    /// <summary>The number is above the maximum.</summary>
    TooLarge,

    /// <summary>The collection has more items than allowed.</summary>
    TooManyItems,

    /// <summary>The text does not have the required format (pattern), e.g. an e-mail address.</summary>
    InvalidFormat,

    /// <summary>The number has more decimal places than allowed.</summary>
    TooManyDecimals,

    /// <summary>The number has more digits than allowed.</summary>
    TooManyDigits,

    /// <summary>The value is not in the field's lookup list (číselník).</summary>
    NotInLookup,
}

/// <summary>One problem found in structured data.</summary>
/// <param name="Path">Where: <c>partner</c>, <c>items</c> or <c>items[2].quantity</c> (items counted from 1).</param>
/// <param name="Field">The field definition.</param>
/// <param name="Problem">What is wrong.</param>
/// <param name="Value">The rejected value as text, if any.</param>
/// <param name="Item">Item number (from 1) for fields of a collection item, otherwise null.</param>
public sealed record StructuredDataError(string Path, StructureField Field, StructuredDataProblem Problem, string? Value = null, int? Item = null);

/// <summary>Result of <see cref="StructuredData.Normalize"/>.</summary>
/// <param name="Data">Canonical data with computed values (invalid values are left out).</param>
/// <param name="Errors">Problems found; empty when the data is valid.</param>
public sealed record StructuredDataResult(JsonObject Data, IReadOnlyList<StructuredDataError> Errors)
{
    /// <summary>Whether no problem was found.</summary>
    public bool IsValid => Errors.Count == 0;
}

/// <summary>Raised when structured data is not valid for its structure.</summary>
public sealed class StructuredDataException(string structure, IReadOnlyList<StructuredDataError> errors)
    : ArgumentException($"Data are not valid for structure '{structure}': " +
        string.Join("; ", errors.Select(e => $"{e.Path} {e.Problem}{(e.Value is null ? string.Empty : $" '{e.Value}'")}")))
{
    /// <summary>Name of the structure.</summary>
    public string Structure { get; } = structure;

    /// <summary>The problems.</summary>
    public IReadOnlyList<StructuredDataError> Errors { get; } = errors;
}

/// <summary>Raised when a content structure definition is not valid (bad field names, formulas, …).</summary>
public sealed class InvalidContentStructureException(string structure, string problem)
    : InvalidOperationException($"Content structure '{structure}' is not valid: {problem}")
{
    /// <summary>Name of the structure.</summary>
    public string Structure { get; } = structure;

    /// <summary>What is wrong.</summary>
    public string Problem { get; } = problem;
}

/// <summary>
/// Works with structured content: checks structure definitions, converts input (also text typed
/// in the user's culture) to canonical JSON, computes formula fields, serializes the stored form
/// and fills metadata from it.
/// </summary>
/// <remarks>
/// Stored form (UTF-8 JSON): <c>{"$structure": "struct-invoice", "number": "…", "items": [{…}, …], "total": 1210}</c>.
/// Numbers are JSON numbers, dates <c>yyyy-MM-dd</c> strings, booleans JSON booleans. Fields follow
/// the structure's order; properties that are not fields (e.g. from an older version of the
/// structure) are kept after them so no data is lost.
/// </remarks>
public static class StructuredData
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Checks a structure definition: field names, nesting and formulas (fields they use must exist,
    /// be numbers and, if computed, be declared before the formula).
    /// </summary>
    /// <exception cref="InvalidContentStructureException">The definition is not valid.</exception>
    public static void Check(ContentStructure structure)
    {
        ArgumentNullException.ThrowIfNull(structure);
        CheckFields(structure, structure.Fields, parent: null);
    }

    private static void CheckLookup(ContentStructure structure, StructureField field, IReadOnlyList<StructureField> siblings, StructureField? parent)
    {
        var where = parent is null ? field.Code : $"{parent.Code}.{field.Code}";
        if (field.Type is StructureFieldType.Collection or StructureFieldType.Group || field.IsComputed)
        {
            Fail(structure, $"field '{where}' cannot have a lookup list (only text, number, date or yes/no fields typed by the user).");
        }

        if (!IsName(field.LookupColumn))
        {
            Fail(structure, $"field '{where}': lookup column '{field.LookupColumn}' is not a valid field name.");
        }

        foreach (var (target, column) in field.LookupFill)
        {
            var other = siblings.FirstOrDefault(f => f.Code == target && !f.IsGroup);
            if (other is null || other == field || other.Type == StructureFieldType.Collection || other.IsComputed)
            {
                Fail(structure, $"field '{where}' fills '{target}', which is not another editable field on the same level.");
            }

            if (!IsName(column))
            {
                Fail(structure, $"field '{where}': lookup column '{column}' is not a valid field name.");
            }
        }
    }

    private static void CheckFields(ContentStructure structure, IReadOnlyList<StructureField> fields, StructureField? parent)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            if (field.IsGroup)
            {
                if (parent is not null)
                {
                    Fail(structure, $"group '{field.Code}' cannot be inside collection '{parent.Code}'.");
                }

                if (field.Columns is < 1 or > 6)
                {
                    Fail(structure, $"group '{field.Code}': columns must be 1 to 6.");
                }

                if (!seen.Add(field.Code))
                {
                    Fail(structure, $"field '{field.Code}' is defined twice.");
                }

                continue;
            }

            if (!IsName(field.Code) || field.Code == ContentStructure.StructureProperty)
            {
                Fail(structure, $"field name '{field.Code}' must start with a letter and contain only letters, digits and '_'.");
            }

            if (!seen.Add(field.Code))
            {
                Fail(structure, $"field '{field.Code}' is defined twice.");
            }

            if (field.Type == StructureFieldType.Collection)
            {
                if (parent is not null)
                {
                    Fail(structure, $"collection '{parent.Code}.{field.Code}' cannot be nested in another collection.");
                }

                if (field.Fields.Count == 0)
                {
                    Fail(structure, $"collection '{field.Code}' has no fields.");
                }

                CheckFields(structure, field.Fields, field);
            }

            if (field.IsComputed)
            {
                if (field.Type != StructureFieldType.Number)
                {
                    Fail(structure, $"field '{field.Code}' has a formula but is not a number.");
                }

                CheckFormula(structure, field, fields, parent);
            }

            if (field.Type != StructureFieldType.Number && (field.Decimals is not null || field.Digits is not null))
            {
                Fail(structure, $"field '{field.Code}' has decimals or digits but is not a number.");
            }

            if (field.Pattern is { Length: > 0 } pattern)
            {
                try
                {
                    _ = new System.Text.RegularExpressions.Regex(pattern);
                }
                catch (ArgumentException)
                {
                    Fail(structure, $"field '{field.Code}': pattern '{pattern}' is not a valid regular expression.");
                }
            }

            if (field.HasLookup)
            {
                CheckLookup(structure, field, fields, parent);
            }
            else if (field.LookupFill.Count > 0)
            {
                Fail(structure, $"field '{field.Code}' fills other fields but has no lookup list.");
            }

            if (field.Decimals is < 0 or > 10)
            {
                Fail(structure, $"field '{field.Code}': decimals must be 0 to 10.");
            }

            if (field.Digits is < 1 or > 28 || (field.Digits is { } digits && digits <= (field.Decimals ?? 0)))
            {
                Fail(structure, $"field '{field.Code}': digits must be 1 to 28 and more than the decimals.");
            }

            if (field.MetadataField is not null && parent is not null)
            {
                Fail(structure, $"item field '{parent.Code}.{field.Code}' cannot fill metadata.");
            }
        }
    }

    private static void CheckFormula(ContentStructure structure, StructureField field, IReadOnlyList<StructureField> siblings, StructureField? parent)
    {
        Formula formula;
        try
        {
            formula = Formula.Parse(field.Formula!);
        }
        catch (FormulaException ex)
        {
            throw new InvalidContentStructureException(structure.Name, $"field '{field.Code}': {ex.Message}");
        }

        var before = siblings.TakeWhile(f => f != field).ToList();
        foreach (var name in formula.Fields)
        {
            var target = siblings.FirstOrDefault(f => f.Code == name) ?? (parent is null ? null : structure.Find(name));
            if (target is null || target.Type != StructureFieldType.Number)
            {
                Fail(structure, $"formula of '{field.Code}' uses '{name}', which is not a number field.");
            }

            if (target.IsComputed && siblings.Contains(target) && !before.Contains(target))
            {
                Fail(structure, $"formula of '{field.Code}' uses the computed field '{name}', which must be defined before it.");
            }

            if (parent is not null && !siblings.Contains(target) && target.IsComputed)
            {
                Fail(structure, $"formula of item field '{field.Code}' cannot use the computed top-level field '{name}'.");
            }
        }

        foreach (var (collectionName, itemField) in formula.Aggregates)
        {
            var collection = structure.Find(collectionName);
            if (parent is not null || collection is not { Type: StructureFieldType.Collection })
            {
                Fail(structure, $"formula of '{field.Code}' aggregates '{collectionName}', which is not a top-level collection.");
            }

            if (itemField is not null && collection.Fields.FirstOrDefault(f => f.Code == itemField) is not { Type: StructureFieldType.Number })
            {
                Fail(structure, $"formula of '{field.Code}' sums '{collectionName}.{itemField}', which is not a number field.");
            }
        }
    }

    /// <summary>New data with default values and computed fields.</summary>
    public static JsonObject CreateEmpty(ContentStructure structure) => Normalize(structure, new JsonObject()).Data;

    /// <summary>
    /// Converts <paramref name="input"/> to canonical form and computes formula fields. Values may be
    /// canonical JSON or text typed in <paramref name="culture"/> (e.g. <c>1 200,50</c>, <c>18.12.2026</c>).
    /// Problems are reported, not thrown; invalid values are left out of the result.
    /// </summary>
    public static StructuredDataResult Normalize(ContentStructure structure, JsonObject input, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(structure);
        ArgumentNullException.ThrowIfNull(input);
        culture ??= CultureInfo.CurrentCulture;
        var errors = new List<StructuredDataError>();
        var output = new JsonObject { [ContentStructure.StructureProperty] = structure.Name };

        foreach (var field in structure.ValueFields)
        {
            if (field.Type == StructureFieldType.Collection)
            {
                var items = new JsonArray();
                var position = 0;
                foreach (var raw in input[field.Code] as JsonArray ?? [])
                {
                    position++;
                    var item = new JsonObject();
                    var source = raw as JsonObject ?? [];
                    foreach (var itemField in field.Fields)
                    {
                        SetValue(item, itemField, source[itemField.Code], culture, errors, $"{field.Code}[{position}].{itemField.Code}", position);
                    }

                    KeepUnknown(source, item, field.Fields);
                    items.Add(item);
                }

                if (field.IsRequired && items.Count == 0)
                {
                    errors.Add(new StructuredDataError(field.Code, field, StructuredDataProblem.Required));
                }

                if (field.MaxItems is { } max && items.Count > max)
                {
                    errors.Add(new StructuredDataError(field.Code, field, StructuredDataProblem.TooManyItems, items.Count.ToString(CultureInfo.InvariantCulture)));
                }

                output[field.Code] = items;
            }
            else
            {
                SetValue(output, field, input[field.Code], culture, errors, field.Code, item: null);
            }
        }

        KeepUnknown(input, output, structure.Fields);
        Compute(structure, output);

        // Computed values are rounded to their decimals, but can still be too long.
        foreach (var field in structure.ValueFields)
        {
            if (field.Type == StructureFieldType.Collection)
            {
                var position = 0;
                foreach (var item in (output[field.Code] as JsonArray ?? []).OfType<JsonObject>())
                {
                    position++;
                    foreach (var itemField in field.Fields.Where(f => f.IsComputed))
                    {
                        CheckDigits(itemField, NumberOf(item[itemField.Code]), errors, $"{field.Code}[{position}].{itemField.Code}", position);
                    }
                }
            }
            else if (field.IsComputed)
            {
                CheckDigits(field, NumberOf(output[field.Code]), errors, field.Code, item: null);
            }
        }

        // Required computed values are checked after computing.
        foreach (var field in structure.ValueFields.Where(f => f.IsComputed && f.IsRequired && output[f.Code] is null))
        {
            errors.Add(new StructuredDataError(field.Code, field, StructuredDataProblem.Required));
        }

        return new StructuredDataResult(output, errors);
    }

    /// <summary>
    /// Values of the checked lookup fields in <paramref name="data"/> (fields with tag <c>lookup-open</c>
    /// and empty values left out), e.g. to load them from a large list before <see cref="CheckLookups"/>.
    /// </summary>
    public static IReadOnlyList<(StructureField Field, string Value)> LookupValues(ContentStructure structure, JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(structure);
        ArgumentNullException.ThrowIfNull(data);
        var values = new List<(StructureField, string)>();

        void Add(StructureField field, JsonNode? node)
        {
            if (field.HasLookup && !field.IsLookupOpen && ToCanonicalText(field, node) is { Length: > 0 } value)
            {
                values.Add((field, value));
            }
        }

        foreach (var field in structure.ValueFields)
        {
            if (field.Type != StructureFieldType.Collection)
            {
                Add(field, data[field.Code]);
                continue;
            }

            foreach (var item in data[field.Code] as JsonArray ?? [])
            {
                foreach (var child in field.Fields.Where(f => !f.IsGroup))
                {
                    Add(child, item?[child.Code]);
                }
            }
        }

        return values;
    }

    /// <summary>
    /// Checks that values of fields with a lookup list (except <see cref="StructureField.IsLookupOpen"/>)
    /// exist in that list. <paramref name="tables"/> gives a loaded list by name; fields whose list it
    /// does not give (null) are not checked.
    /// </summary>
    public static IReadOnlyList<StructuredDataError> CheckLookups(
        ContentStructure structure, JsonObject data, Func<string, Lookups.LookupTable?> tables)
    {
        ArgumentNullException.ThrowIfNull(structure);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(tables);
        var errors = new List<StructuredDataError>();

        void Check(StructureField field, JsonNode? node, string path, int? item)
        {
            if (!field.HasLookup || field.IsLookupOpen || ToCanonicalText(field, node) is not { Length: > 0 } value ||
                tables(field.Lookup!) is not { } table || table.Contains(field.LookupColumn, value))
            {
                return;
            }

            errors.Add(new StructuredDataError(path, field, StructuredDataProblem.NotInLookup, value, item));
        }

        foreach (var field in structure.ValueFields)
        {
            if (field.Type != StructureFieldType.Collection)
            {
                Check(field, data[field.Code], field.Code, null);
                continue;
            }

            var items = data[field.Code] as JsonArray ?? [];
            for (var i = 0; i < items.Count; i++)
            {
                foreach (var child in field.Fields.Where(f => !f.IsGroup))
                {
                    Check(child, items[i]?[child.Code], $"{field.Code}[{i + 1}].{child.Code}", i + 1);
                }
            }
        }

        return errors;
    }

    /// <summary>Like <see cref="Normalize"/>, but throws when the data are not valid.</summary>
    /// <exception cref="StructuredDataException">Some values are missing or invalid.</exception>
    public static JsonObject Require(ContentStructure structure, JsonObject input, CultureInfo? culture = null)
    {
        var result = Normalize(structure, input, culture);
        return result.IsValid ? result.Data : throw new StructuredDataException(structure.Name, result.Errors);
    }

    /// <summary>
    /// Recomputes all formula fields of canonical <paramref name="data"/> in place: first the item
    /// fields of every collection, then the top-level fields, each in definition order.
    /// </summary>
    public static void Compute(ContentStructure structure, JsonObject data)
    {
        foreach (var collection in structure.ValueFields.Where(f => f.Type == StructureFieldType.Collection))
        {
            if (collection.Fields.All(f => !f.IsComputed) || data[collection.Code] is not JsonArray items)
            {
                continue;
            }

            foreach (var item in items.OfType<JsonObject>())
            {
                foreach (var field in collection.Fields.Where(f => f.IsComputed))
                {
                    var value = Formula.Parse(field.Formula!).Evaluate(
                        name => collection.Fields.Any(f => f.Code == name) ? NumberOf(item[name]) : NumberOf(data[name]),
                        (_, _) => []);
                    item[field.Code] = ToNode(Round(field, value));
                }
            }
        }

        foreach (var field in structure.ValueFields.Where(f => f.IsComputed))
        {
            var value = Formula.Parse(field.Formula!).Evaluate(
                name => NumberOf(data[name]),
                (collection, itemField) => (data[collection] as JsonArray ?? []).Select(i =>
                    itemField is null ? 1m : NumberOf((i as JsonObject)?[itemField])));
            data[field.Code] = ToNode(Round(field, value));
        }
    }

    /// <summary>
    /// Formats a number for display in <paramref name="culture"/>: with group separators and exactly
    /// <see cref="StructureField.Decimals"/> decimal places when they are set (e.g. <c>1 200,50</c>).
    /// </summary>
    public static string FormatNumber(StructureField field, decimal value, CultureInfo? culture = null) =>
        field.Decimals is { } decimals
            ? value.ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), culture ?? CultureInfo.CurrentCulture)
            : value.ToString(culture ?? CultureInfo.CurrentCulture);

    /// <summary>Number of decimal places of a value (without trailing zeros).</summary>
    public static int DecimalPlaces(decimal value) =>
        MetadataValues.FormatNumber(value) is var text && text.IndexOf('.', StringComparison.Ordinal) is var dot and >= 0 ? text.Length - dot - 1 : 0;

    /// <summary>Number of digits before the decimal point (0 counts as none).</summary>
    public static int IntegerDigits(decimal value)
    {
        var whole = decimal.Truncate(Math.Abs(value));
        return whole == 0 ? 0 : whole.ToString(CultureInfo.InvariantCulture).Length;
    }

    private static decimal? Round(StructureField field, decimal? value) =>
        value is { } n && field.Decimals is { } decimals ? Math.Round(n, decimals, MidpointRounding.AwayFromZero) : value;

    private static void CheckDigits(StructureField field, decimal? value, List<StructuredDataError> errors, string path, int? item)
    {
        if (value is { } n && field.Digits is { } digits && IntegerDigits(n) > digits - (field.Decimals ?? 0))
        {
            errors.Add(new StructuredDataError(path, field, StructuredDataProblem.TooManyDigits, MetadataValues.FormatNumber(n), item));
        }
    }

    /// <summary>
    /// Metadata values filled from the data (fields with <see cref="StructureField.MetadataField"/>),
    /// in canonical text form; an empty value is returned as <see cref="string.Empty"/> (removes the metadata value).
    /// </summary>
    public static IReadOnlyDictionary<string, string> ExtractMetadata(ContentStructure structure, JsonObject data)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in structure.ValueFields.Where(f => !string.IsNullOrWhiteSpace(f.MetadataField) && f.Type != StructureFieldType.Collection))
        {
            values[field.MetadataField!.Trim()] = ToCanonicalText(field, data[field.Code]) ?? string.Empty;
        }

        return values;
    }

    /// <summary>Serializes canonical data to the stored form (UTF-8 JSON).</summary>
    public static byte[] Serialize(JsonObject data) => Encoding.UTF8.GetBytes(data.ToJsonString(WriteOptions));

    /// <summary>Reads stored structured content. Returns the structure name and the data.</summary>
    /// <exception cref="JsonException">The bytes are not a JSON object.</exception>
    public static (string? Structure, JsonObject Data) Deserialize(ReadOnlySpan<byte> json)
    {
        var data = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("Structured content must be a JSON object.");
        return (data[ContentStructure.StructureProperty]?.GetValue<string>(), data);
    }

    /// <summary>Value of a field as text in <paramref name="culture"/> for display and editing (empty when missing).</summary>
    public static string ToDisplay(StructureField field, JsonNode? value, CultureInfo? culture = null) =>
        field.Type == StructureFieldType.Number && NumberOf(value) is { } number
            ? FormatNumber(field, number, culture)
            : MetadataValues.ToDisplay(MetadataType(field.Type), ToCanonicalText(field, value), culture);

    /// <summary>Value of a field in canonical text form (as metadata values are stored), or null when empty.</summary>
    public static string? ToCanonicalText(StructureField field, JsonNode? value) => value switch
    {
        null => null,
        JsonValue v when field.Type == StructureFieldType.Number && v.TryGetValue<decimal>(out var n) => MetadataValues.FormatNumber(n),
        JsonValue v when field.Type == StructureFieldType.Boolean && v.TryGetValue<bool>(out var b) => b ? "true" : "false",
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        _ => value.ToJsonString(),
    };

    private static void SetValue(
        JsonObject target, StructureField field, JsonNode? raw, CultureInfo culture, List<StructuredDataError> errors, string path, int? item)
    {
        if (field.IsComputed)
        {
            return; // computed later
        }

        string? text = raw switch
        {
            null => null,
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            JsonValue v when v.TryGetValue<bool>(out var b) => b ? "true" : "false",
            JsonValue v when v.TryGetValue<decimal>(out var n) => n.ToString(CultureInfo.InvariantCulture),
            _ => raw.ToJsonString(),
        };

        // A missing value (not an empty one: the user may clear a field) gets the default.
        if (raw is null && field.DefaultValue is not null)
        {
            text = field.DefaultValue;
        }

        string? canonical;
        try
        {
            canonical = MetadataValues.Normalize(MetadataType(field.Type), field.Code, text, culture);
        }
        catch (MetadataValueException)
        {
            errors.Add(new StructuredDataError(path, field, StructuredDataProblem.InvalidValue, text, item));
            return;
        }

        if (canonical is null)
        {
            if (field.IsRequired)
            {
                errors.Add(new StructuredDataError(path, field, StructuredDataProblem.Required, Item: item));
            }

            return;
        }

        if (field.Type == StructureFieldType.Text && field.AllowedValues.Count > 0 && !field.AllowedValues.Contains(canonical, StringComparer.Ordinal))
        {
            errors.Add(new StructuredDataError(path, field, StructuredDataProblem.NotAllowed, canonical, item));
            return;
        }

        if (field.Type == StructureFieldType.Text && !string.IsNullOrEmpty(field.Pattern) &&
            !System.Text.RegularExpressions.Regex.IsMatch(canonical, field.Pattern, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)))
        {
            errors.Add(new StructuredDataError(path, field, StructuredDataProblem.InvalidFormat, canonical, item));
            return;
        }

        JsonNode node = field.Type switch
        {
            StructureFieldType.Number => JsonValue.Create(decimal.Parse(canonical, CultureInfo.InvariantCulture)),
            StructureFieldType.Boolean => JsonValue.Create(canonical == "true"),
            _ => JsonValue.Create(canonical),
        };

        if (field.Type == StructureFieldType.Number)
        {
            var number = decimal.Parse(canonical, CultureInfo.InvariantCulture);
            if (field.Decimals is { } decimals && DecimalPlaces(number) > decimals)
            {
                errors.Add(new StructuredDataError(path, field, StructuredDataProblem.TooManyDecimals, text, item));
                return;
            }

            if (field.Digits is { } digits && IntegerDigits(number) > digits - (field.Decimals ?? 0))
            {
                errors.Add(new StructuredDataError(path, field, StructuredDataProblem.TooManyDigits, text, item));
                return;
            }

            if (field.MinValue is { } min && number < min)
            {
                errors.Add(new StructuredDataError(path, field, StructuredDataProblem.TooSmall, canonical, item));
            }
            else if (field.MaxValue is { } max && number > max)
            {
                errors.Add(new StructuredDataError(path, field, StructuredDataProblem.TooLarge, canonical, item));
            }
        }

        target[field.Code] = node;
    }

    private static void KeepUnknown(JsonObject source, JsonObject target, IReadOnlyList<StructureField> fields)
    {
        foreach (var (key, value) in source)
        {
            if (key != ContentStructure.StructureProperty && fields.All(f => f.Code != key) && !target.ContainsKey(key))
            {
                target[key] = value?.DeepClone();
            }
        }
    }

    private static decimal? NumberOf(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<decimal>(out var n) ? n : null;

    private static JsonNode? ToNode(decimal? value) =>
        value is { } n ? JsonValue.Create(decimal.Parse(MetadataValues.FormatNumber(n), CultureInfo.InvariantCulture)) : null;

    private static MetadataFieldType MetadataType(StructureFieldType type) => type switch
    {
        StructureFieldType.Number => MetadataFieldType.Number,
        StructureFieldType.Date => MetadataFieldType.Date,
        StructureFieldType.Boolean => MetadataFieldType.Boolean,
        _ => MetadataFieldType.Text,
    };

    private static bool IsName(string code) =>
        code.Length > 0 && char.IsAsciiLetter(code[0]) && code.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void Fail(ContentStructure structure, string problem) =>
        throw new InvalidContentStructureException(structure.Name, problem);
}
