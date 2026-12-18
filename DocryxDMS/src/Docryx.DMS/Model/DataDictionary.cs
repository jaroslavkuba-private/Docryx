using System.Globalization;

namespace Docryx.DMS.Model;

/// <summary>Data type of a metadata field of a data dictionary.</summary>
public enum MetadataFieldType
{
    /// <summary>Free text.</summary>
    Text,

    /// <summary>Decimal number, stored in invariant format (e.g. <c>1200.5</c>).</summary>
    Number,

    /// <summary>Calendar date, stored as <c>yyyy-MM-dd</c>.</summary>
    Date,

    /// <summary>Yes/no, stored as <c>true</c> or <c>false</c>.</summary>
    Boolean,
}

/// <summary>
/// One metadata field of a data dictionary, e.g. the due date of an invoice. The code is the
/// field name in the dictionary's Squidex schema; <see cref="Name"/> holds localized labels.
/// </summary>
public sealed class MetadataFieldDefinition
{
    /// <summary>Field name (key of the value), e.g. <c>due-date</c>.</summary>
    public required string Code { get; init; }

    /// <summary>Data type of the value.</summary>
    public MetadataFieldType Type { get; init; }

    /// <summary>Whether a value is required.</summary>
    public bool IsRequired { get; init; }

    /// <summary>Localized labels: language → text (from the <c>metadata-fields</c> list or the schema field label).</summary>
    public IReadOnlyDictionary<string, string> Name { get; init; } = new Dictionary<string, string>();

    /// <summary>Label in the current UI culture (falls back to the code).</summary>
    public string DisplayName => Localization.Resolve(Name, CultureInfo.CurrentUICulture, null) ?? Code;

    /// <inheritdoc />
    public override string ToString() => DisplayName;
}

/// <summary>
/// A data dictionary: the Squidex schema in which the metadata entries of one or more document
/// types are stored, together with the fields it defines in addition to the base fields.
/// </summary>
public sealed class DataDictionary
{
    /// <summary>Name of the Squidex schema, e.g. <c>dms-invoices</c>.</summary>
    public required string Name { get; init; }

    /// <summary>The dictionary's own fields, in schema order (base fields are not listed).</summary>
    public required IReadOnlyList<MetadataFieldDefinition> Fields { get; init; }

    /// <summary>
    /// Whether values with keys that are not fields are accepted (stored in a <c>values</c> JSON field).
    /// True for the generic <c>document-metadata</c> schema.
    /// </summary>
    public bool AllowsFreeValues { get; init; }

    /// <summary>
    /// MongoDB collection (content table) holding the content of documents of this dictionary,
    /// one row <c>{ _id, Content }</c> per stored content; null = the shared GridFS bucket.
    /// In Squidex: schema tag <c>table:&lt;name&gt;</c>, e.g. <c>table:dms_invoices</c>.
    /// </summary>
    public string? ContentTable { get; init; }

    /// <summary>Prefix of the Squidex schema tag that names <see cref="ContentTable"/>.</summary>
    public const string TableTag = "table:";

    /// <summary>Finds a field by code, or null.</summary>
    public MetadataFieldDefinition? Find(string code) =>
        Fields.FirstOrDefault(f => string.Equals(f.Code, code, StringComparison.Ordinal));
}

/// <summary>Names of the base fields every data dictionary schema contains (Squidex field names).</summary>
public static class MetadataBaseFields
{
    /// <summary>Base field names; a schema field with one of these names is never a dictionary field.</summary>
    public static IReadOnlySet<string> Names { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "documentId", "versionNumber", "action", "occurredAt", "actorId", "actorName", "reason", "changedFields",
        "title", "documentType", "contentId", "contentFileName", "contentMediaType", "contentLength", "contentSha256", "contentStorage", "contentLocation",
        "isDeleted", "folderId", "tags", "access", "documentNumber", "numberSeries", "createdAt", "createdBy", "modifiedAt", "modifiedBy", "deletedAt", "deletedBy", "hash",
        "values",
    };
}
