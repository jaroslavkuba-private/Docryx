using System.Globalization;
using Docryx.DMS.Structures;
using Microsoft.Extensions.Options;
using global::Squidex.ClientLibrary;

namespace Docryx.DMS.Squidex;

/// <summary>
/// Reads content structures from Squidex schema definitions (<c>struct-*</c>). Supported field types:
/// String (text; allowed values = list, TextArea editor = multi-line), Number (min/max), DateTime
/// (date), Boolean and Array (collection of items with nested fields). Field tags add behaviour:
/// <c>formula:&lt;expression&gt;</c> computes a number, <c>metadata:&lt;code&gt;</c> fills a metadata
/// field of the document, a UI field with the Separator editor starts a group of the form
/// (tags <c>columns:&lt;n&gt;</c> and <c>collapsed</c>), <c>decimals:&lt;n&gt;</c> and <c>digits:&lt;n&gt;</c> format a number,
/// <c>lookup:&lt;schema&gt;/&lt;column&gt;</c> offers a lookup list and <c>fill:&lt;field&gt;=&lt;column&gt;</c>
/// fills another field from the picked entry. A References field to a lookup list (drop-down in the
/// Squidex editor) is a text field whose list comes from its <c>lookup:</c> tag and default from
/// <c>default:&lt;value&gt;</c>. Hidden fields are ignored. Definitions are cached for
/// <see cref="SquidexMetadataOptions.ReferenceCacheDuration"/>.
/// </summary>
public sealed class SquidexContentStructureProvider(
    SquidexClientFactory factory,
    IOptions<SquidexMetadataOptions> options,
    TimeProvider? clock = null) : IContentStructureProvider
{
    /// <summary>Tag prefix of a formula.</summary>
    public const string FormulaTag = "formula:";

    /// <summary>Tag prefix of the metadata field filled from the value.</summary>
    public const string MetadataTag = "metadata:";

    /// <summary>Tag prefix of the number of columns of a group.</summary>
    public const string ColumnsTag = "columns:";

    /// <summary>Tag of a group that starts collapsed.</summary>
    public const string CollapsedTag = "collapsed";

    /// <summary>Tag prefix of the number of decimal places of a number.</summary>
    public const string DecimalsTag = "decimals:";

    /// <summary>Tag prefix of the largest number of digits of a number.</summary>
    public const string DigitsTag = "digits:";

    /// <summary>Tag prefix of the lookup list: <c>lookup:&lt;schema&gt;</c> or <c>lookup:&lt;schema&gt;/&lt;column&gt;</c>.</summary>
    public const string LookupTag = "lookup:";

    /// <summary>Tag of a field whose lookup list only suggests values (any text can be saved).</summary>
    public const string LookupOpenTag = "lookup-open";

    /// <summary>Tag prefix of the default value of a lookup reference field: <c>default:&lt;value&gt;</c>.</summary>
    public const string DefaultTag = "default:";

    /// <summary>Tag prefix of a field filled from the picked lookup entry: <c>fill:&lt;field&gt;=&lt;column&gt;</c>.</summary>
    public const string FillTag = "fill:";

    private readonly SquidexMetadataOptions options = options.Value;
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly Dictionary<string, (DateTimeOffset LoadedAt, ContentStructure Structure)> cache = [];
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <inheritdoc />
    public async Task<ContentStructure> GetAsync(string name, CancellationToken ct = default)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (cache.TryGetValue(name, out var cached) && clock.GetUtcNow() - cached.LoadedAt < options.ReferenceCacheDuration)
            {
                return cached.Structure;
            }

            SchemaDto schema;
            try
            {
                schema = await factory.Client.Schemas.GetSchemaAsync(name, ct);
            }
            catch (SquidexException ex) when (ex.StatusCode == 404)
            {
                throw new UnknownContentStructureException(name);
            }

            var structure = ToStructure(schema);
            StructuredData.Check(structure);
            cache[name] = (clock.GetUtcNow(), structure);
            return structure;
        }
        finally
        {
            gate.Release();
        }
    }

    internal static ContentStructure ToStructure(SchemaDto schema) => new()
    {
        Name = schema.Name,
        Label = Label(schema.Properties?.Label),
        Fields = schema.Fields
            .Where(f => !f.IsHidden)
            .Select(f => ToField(f.Name, f.Properties, f.Nested?.Where(n => !n.IsHidden).Select(n => ToField(n.Name, n.Properties, null))))
            .OfType<StructureField>()
            .ToList(),
    };

    private static StructureField? ToField(string name, FieldPropertiesDto properties, IEnumerable<StructureField?>? nested)
    {
        StructureFieldType? type = properties switch
        {
            StringFieldPropertiesDto => StructureFieldType.Text,
            NumberFieldPropertiesDto => StructureFieldType.Number,
            DateTimeFieldPropertiesDto => StructureFieldType.Date,
            BooleanFieldPropertiesDto => StructureFieldType.Boolean,
            ArrayFieldPropertiesDto => StructureFieldType.Collection,
            UIFieldPropertiesDto => StructureFieldType.Group,

            // A reference to a lookup list (a drop-down in the Squidex editor); the document stores the picked value as text.
            ReferencesFieldPropertiesDto => StructureFieldType.Text,
            _ => null,
        };

        if (type is null)
        {
            return null;
        }

        var tags = properties.Tags ?? [];
        string? Tag(string prefix) => tags.FirstOrDefault(t => t.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) is { } tag
            ? tag[prefix.Length..].Trim()
            : null;

        var lookup = Tag(LookupTag)?.Split('/', 2, StringSplitOptions.TrimEntries);
        var fill = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var tag in tags.Where(t => t.StartsWith(FillTag, StringComparison.OrdinalIgnoreCase)))
        {
            var parts = tag[FillTag.Length..].Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts is [{ Length: > 0 } target, { Length: > 0 } column])
            {
                fill[target] = column;
            }
        }

        return new StructureField
        {
            Lookup = lookup is [{ Length: > 0 } schemaName, ..] ? schemaName : null,
            LookupColumn = lookup is [_, { Length: > 0 } lookupColumn] ? lookupColumn : "code",
            LookupFill = fill,
            IsLookupOpen = tags.Any(t => string.Equals(t.Trim(), LookupOpenTag, StringComparison.OrdinalIgnoreCase)),
            Code = name,
            Type = type.Value,
            IsRequired = properties.IsRequired,
            Name = Label(properties.Label),
            Formula = Tag(FormulaTag),
            MetadataField = Tag(MetadataTag),
            AllowedValues = (properties as StringFieldPropertiesDto)?.AllowedValues ?? [],
            Pattern = (properties as StringFieldPropertiesDto)?.Pattern is { Length: > 0 } pattern ? pattern : null,
            IsMultiline = properties is StringFieldPropertiesDto { Editor: StringFieldEditor.TextArea },
            MinValue = (properties as NumberFieldPropertiesDto)?.MinValue is { } min ? (decimal)min : null,
            MaxValue = (properties as NumberFieldPropertiesDto)?.MaxValue is { } max ? (decimal)max : null,
            MaxItems = (properties as ArrayFieldPropertiesDto)?.MaxItems,
            Columns = Integer(Tag(ColumnsTag)) ?? 1,
            IsCollapsed = tags.Any(t => string.Equals(t.Trim(), CollapsedTag, StringComparison.OrdinalIgnoreCase)),
            Decimals = Integer(Tag(DecimalsTag)),
            Digits = Integer(Tag(DigitsTag)),
            DefaultValue = properties switch
            {
                StringFieldPropertiesDto { DefaultValue: { Length: > 0 } s } => s,
                NumberFieldPropertiesDto { DefaultValue: { } n } => ((decimal)n).ToString(CultureInfo.InvariantCulture),
                BooleanFieldPropertiesDto { DefaultValue: { } b } => b ? "true" : "false",
                ReferencesFieldPropertiesDto => Tag(DefaultTag) is { Length: > 0 } d ? d : null,
                _ => null,
            },
            Fields = nested?.OfType<StructureField>().ToList() ?? [],
        };
    }

    private static int? Integer(string? text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static Dictionary<string, string> Label(string? label) =>
        string.IsNullOrWhiteSpace(label) ? [] : new Dictionary<string, string> { [Localization.MasterLanguage] = label };
}
