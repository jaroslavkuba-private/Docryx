using System.Globalization;

namespace Docryx.DMS.Structures;

/// <summary>Data type of a field of a content structure.</summary>
public enum StructureFieldType
{
    /// <summary>Free text (stored as a JSON string).</summary>
    Text,

    /// <summary>Decimal number (stored as a JSON number).</summary>
    Number,

    /// <summary>Calendar date (stored as a JSON string <c>yyyy-MM-dd</c>).</summary>
    Date,

    /// <summary>Yes/no (stored as a JSON boolean).</summary>
    Boolean,

    /// <summary>List of items (JSON array of objects), e.g. the lines of an invoice. Its item fields are in <see cref="StructureField.Fields"/>.</summary>
    Collection,

    /// <summary>
    /// Not a value: starts a group of the form (a titled box); the fields after it belong to the group
    /// until the next group. Squidex: a UI field with the Separator editor.
    /// </summary>
    Group,
}

/// <summary>
/// One field of a content structure. A field of type <see cref="StructureFieldType.Collection"/>
/// holds items; each item has the fields listed in <see cref="Fields"/> (one level of nesting,
/// like Squidex array fields).
/// </summary>
public sealed class StructureField
{
    /// <summary>Field name: the JSON property name, e.g. <c>unitPrice</c>. Letters, digits and '_' only, so formulas can use it.</summary>
    public required string Code { get; init; }

    /// <summary>Data type of the value.</summary>
    public StructureFieldType Type { get; init; }

    /// <summary>Whether a value is required (for a collection: at least one item).</summary>
    public bool IsRequired { get; init; }

    /// <summary>Localized labels: language → text.</summary>
    public IReadOnlyDictionary<string, string> Name { get; init; } = new Dictionary<string, string>();

    /// <summary>Text fields only: values offered in a list; empty = free text.</summary>
    public IReadOnlyList<string> AllowedValues { get; init; } = [];

    /// <summary>
    /// Text fields only: localized names of <see cref="AllowedValues"/> (value → language → text), from
    /// the <c>structure-fields</c> list entries <c>&lt;field&gt;:&lt;value&gt;</c>, e.g. <c>kind:mobile</c>.
    /// The stored value stays language-neutral.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> AllowedValueNames { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>();

    /// <summary>Text fields only: regular expression the value must match (e.g. an e-mail address), or null.</summary>
    public string? Pattern { get; init; }

    /// <summary>Text fields only: multi-line editor.</summary>
    public bool IsMultiline { get; init; }

    /// <summary>Number fields only: smallest allowed value.</summary>
    public decimal? MinValue { get; init; }

    /// <summary>Number fields only: largest allowed value.</summary>
    public decimal? MaxValue { get; init; }

    /// <summary>
    /// Number fields only: number of decimal places. Input with more decimal places is rejected,
    /// computed values are rounded to it, and values are shown with exactly this many decimals
    /// (e.g. <c>1 200,50</c>). Null = as entered; 0 = whole numbers.
    /// </summary>
    public int? Decimals { get; init; }

    /// <summary>
    /// Number fields only: largest number of digits in total, decimal places included (like SQL
    /// <c>decimal(digits, decimals)</c>), e.g. 12 with 2 decimals allows up to 9 999 999 999,99. Null = no limit.
    /// </summary>
    public int? Digits { get; init; }

    /// <summary>Groups only: number of columns the group's fields are laid out in (default 1).</summary>
    public int Columns { get; init; } = 1;

    /// <summary>Groups only: the group starts collapsed.</summary>
    public bool IsCollapsed { get; init; }

    /// <summary>
    /// Name of a lookup list (číselník, a Squidex schema such as <c>lookup-currencies</c>) the value
    /// can be picked from in the generic lookup window. A typed value must exist in the list when
    /// the data are saved, unless <see cref="IsLookupOpen"/> is set.
    /// </summary>
    public string? Lookup { get; init; }

    /// <summary>
    /// The lookup list only suggests values: any text can be saved (Squidex tag <c>lookup-open</c>).
    /// </summary>
    public bool IsLookupOpen { get; init; }

    /// <summary>Column of <see cref="Lookup"/> whose value is put into the field (default <c>code</c>).</summary>
    public string LookupColumn { get; init; } = "code";

    /// <summary>
    /// Other fields filled from the picked entry: field on the same level (top level, or the same
    /// item of a collection) → column of the lookup list.
    /// </summary>
    public IReadOnlyDictionary<string, string> LookupFill { get; init; } = new Dictionary<string, string>();

    /// <summary>Whether the field offers a lookup list.</summary>
    public bool HasLookup => !string.IsNullOrWhiteSpace(Lookup);

    /// <summary>Collections only: largest number of items.</summary>
    public int? MaxItems { get; init; }

    /// <summary>
    /// Number fields only: formula that computes the value, e.g. <c>quantity * unitPrice</c> or
    /// <c>sum(items.total)</c>. Computed fields are read-only. See <see cref="Formula"/>.
    /// </summary>
    public string? Formula { get; init; }

    /// <summary>
    /// Top-level fields only: code of a metadata field of the document's data dictionary that is
    /// filled with this value whenever the structured content is saved (e.g. <c>amount</c>).
    /// </summary>
    public string? MetadataField { get; init; }

    /// <summary>Default value for new data (canonical form), or null.</summary>
    public string? DefaultValue { get; init; }

    /// <summary>Collections only: the fields of one item.</summary>
    public IReadOnlyList<StructureField> Fields { get; init; } = [];

    /// <summary>Display name of an allowed value in the current UI culture (falls back to the value).</summary>
    public string ValueDisplayName(string value) =>
        AllowedValueNames.TryGetValue(value, out var names) ? Localization.Resolve(names, CultureInfo.CurrentUICulture, null) ?? value : value;

    /// <summary>Whether this is a group, not a value.</summary>
    public bool IsGroup => Type == StructureFieldType.Group;

    /// <summary>Whether the value is computed by <see cref="Formula"/>.</summary>
    public bool IsComputed => !string.IsNullOrWhiteSpace(Formula);

    /// <summary>Label in the current UI culture (falls back to the code).</summary>
    public string DisplayName => Localization.Resolve(Name, CultureInfo.CurrentUICulture, null) ?? Code;

    /// <inheritdoc />
    public override string ToString() => DisplayName;
}

/// <summary>
/// A content structure: the definition of structured content (e.g. an invoice with its lines)
/// that is stored as JSON content of a document and edited in a generated form. Defined as a
/// Squidex schema (<c>struct-*</c>); document types name it in <c>contentStructure</c>.
/// </summary>
public sealed class ContentStructure
{
    /// <summary>Media type of structured content.</summary>
    public const string MediaType = "application/vnd.docryx.structured+json";

    /// <summary>JSON property that names the structure in stored content.</summary>
    public const string StructureProperty = "$structure";

    /// <summary>Name of the Squidex schema, e.g. <c>struct-invoice</c>.</summary>
    public required string Name { get; init; }

    /// <summary>Localized label of the structure.</summary>
    public IReadOnlyDictionary<string, string> Label { get; init; } = new Dictionary<string, string>();

    /// <summary>Top-level fields in schema order.</summary>
    public required IReadOnlyList<StructureField> Fields { get; init; }

    /// <summary>Label in the current UI culture (falls back to the schema name).</summary>
    public string DisplayName => Localization.Resolve(Label, CultureInfo.CurrentUICulture, null) ?? Name;

    /// <summary>Top-level fields that hold values (groups left out).</summary>
    public IEnumerable<StructureField> ValueFields => Fields.Where(f => !f.IsGroup);

    /// <summary>Finds a top-level value field by code, or null.</summary>
    public StructureField? Find(string code) =>
        ValueFields.FirstOrDefault(f => string.Equals(f.Code, code, StringComparison.Ordinal));
}
