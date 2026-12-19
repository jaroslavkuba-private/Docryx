using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Docryx.AD;
using Docryx.DMS.Abstractions;
using Docryx.DMS.Lookups;
using Docryx.DMS.Model;

namespace Docryx.DMS.Structures;

/// <summary>Structured content of a document version together with its structure.</summary>
/// <param name="Structure">The structure (labels localized).</param>
/// <param name="Data">Canonical data.</param>
/// <param name="Content">Description of the stored content.</param>
public sealed record StructuredContent(ContentStructure Structure, JsonObject Data, ContentInfo Content);

/// <summary>Input for creating a document whose content is structured data.</summary>
/// <param name="Title">Document title.</param>
/// <param name="DocumentType">Code of a document type that has a content structure.</param>
/// <param name="Data">The data (canonical JSON or text typed in the user's culture).</param>
/// <param name="Metadata">Further metadata values; values filled from the data win.</param>
/// <param name="Comment">Optional comment for version 1.</param>
/// <param name="FolderId">Folder of the document, or null for the root.</param>
/// <param name="Keywords">Keywords.</param>
/// <param name="NumberSeries">Number series, as in <see cref="NewDocument.NumberSeries"/>.</param>
public sealed record NewStructuredDocument(
    string Title,
    string DocumentType,
    JsonObject Data,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? Comment = null,
    string? FolderId = null,
    IReadOnlyList<string>? Keywords = null,
    string? NumberSeries = null);

/// <summary>
/// Documents whose content is structured data (e.g. an invoice with items). The data are stored as
/// immutable JSON content (<see cref="ContentStructure.MediaType"/>): every save is a new content
/// version, and metadata fields mapped from the data are updated in the same version.
/// Permissions are those of <see cref="DocumentService"/>.
/// </summary>
public sealed class StructuredDocumentService(
    DocumentService documents,
    IContentStructureProvider structures,
    IReferenceDataProvider referenceData,
    LookupService? lookups = null)
{
    /// <summary>
    /// The content structure of a document type with field labels localized from the
    /// <c>structure-fields</c> list (falling back to the schema label, then the field name);
    /// null when the type has none.
    /// </summary>
    public async Task<ContentStructure?> GetStructureAsync(string documentType, CancellationToken ct = default)
    {
        var type = (await documents.GetDocumentTypesAsync(ct)).Find(documentType)
            ?? throw new UnknownReferenceException("document-types", documentType, []);
        return string.IsNullOrWhiteSpace(type.ContentStructure) ? null : await LoadAsync(type.ContentStructure.Trim(), ct);
    }

    /// <summary>Creates a document with structured content as version 1.</summary>
    /// <exception cref="NotStructuredException">The document type has no content structure.</exception>
    /// <exception cref="StructuredDataException">The data are not valid.</exception>
    public async Task<DocumentHeader> CreateAsync(DocryxUser user, NewStructuredDocument request, CultureInfo? culture = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
        var structure = await GetStructureAsync(request.DocumentType, ct) ?? throw new NotStructuredException(request.DocumentType);
        var data = StructuredData.Require(structure, request.Data, culture);
        await RequireLookupsAsync(structure, data, ct);

        var metadata = new Dictionary<string, string>(request.Metadata ?? new Dictionary<string, string>(), StringComparer.Ordinal);
        foreach (var (key, value) in await MappedValuesAsync(structure, data, request.DocumentType, ct))
        {
            metadata[key] = value;
        }

        return await documents.CreateAsync(user, new NewDocument(
            request.Title,
            request.DocumentType,
            ToUpload(request.Title, data),
            metadata,
            request.Comment,
            request.FolderId,
            request.Keywords,
            NumberSeries: request.NumberSeries), ct);
    }

    /// <summary>
    /// Saves changed data as a new content version (metadata filled from the data is updated in the
    /// same version). Returns null when the data are the same as the current content.
    /// </summary>
    /// <exception cref="NotStructuredException">The document's type has no content structure.</exception>
    /// <exception cref="StructuredDataException">The data are not valid.</exception>
    public async Task<DocumentVersion?> SaveAsync(
        DocryxUser user, string documentId, JsonObject data, string? comment = null, CultureInfo? culture = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        var header = await documents.GetAsync(user, documentId, ct) ?? throw new DocumentNotFoundException(documentId);
        var structure = await GetStructureAsync(header.DocumentType, ct) ?? throw new NotStructuredException(header.DocumentType);
        var normalized = StructuredData.Require(structure, data, culture);
        await RequireLookupsAsync(structure, normalized, ct);

        var bytes = StructuredData.Serialize(normalized);
        if (header.CurrentContentId is { } currentId &&
            await documents.GetContentInfoAsync(user, currentId, ct) is { } current &&
            current.MediaType == ContentStructure.MediaType &&
            current.Sha256 == Convert.ToHexStringLower(SHA256.HashData(bytes)))
        {
            return null;
        }

        var values = await MappedValuesAsync(structure, normalized, header.DocumentType, ct);
        return await documents.AddContentAsync(user, documentId, Upload(header.Title, bytes), comment, values, ct);
    }

    /// <summary>Throws when a value of a lookup field is not in its lookup list.</summary>
    private async Task RequireLookupsAsync(ContentStructure structure, JsonObject data, CancellationToken ct)
    {
        if (lookups is null)
        {
            return;
        }

        var tables = new Dictionary<string, LookupTable>(StringComparer.Ordinal);
        foreach (var name in Names(structure.Fields).Distinct(StringComparer.Ordinal))
        {
            tables[name] = await lookups.GetAsync(name, ct);
        }

        // Large lists are loaded page by page: fetch just the entries the data refer to.
        foreach (var group in StructuredData.LookupValues(structure, data).GroupBy(v => (v.Field.Lookup!, v.Field.LookupColumn)))
        {
            var (name, column) = group.Key;
            tables[name] = await lookups.ResolveAsync(tables[name], column, group.Select(v => v.Value), ct);
        }

        var errors = StructuredData.CheckLookups(structure, data, tables.GetValueOrDefault);
        if (errors.Count > 0)
        {
            throw new StructuredDataException(structure.Name, errors);
        }

        static IEnumerable<string> Names(IEnumerable<StructureField> fields) => fields.SelectMany(f =>
            f.HasLookup && !f.IsLookupOpen ? [f.Lookup!] : Names(f.Fields));
    }

    /// <summary>
    /// Reads the structured content of the current version (or of version <paramref name="version"/>).
    /// Returns null when that content is not structured (e.g. a scanned PDF).
    /// </summary>
    public async Task<StructuredContent?> GetAsync(DocryxUser user, string documentId, long? version = null, CancellationToken ct = default)
    {
        var content = version is { } number
            ? await documents.GetVersionContentAsync(user, documentId, number, ct)
            : await documents.GetCurrentContentAsync(user, documentId, ct);
        if (content is null || content.MediaType != ContentStructure.MediaType)
        {
            return null;
        }

        var (name, data) = StructuredData.Deserialize(content.Data);
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var structure = await LoadAsync(name, ct);
        return new StructuredContent(structure, data, content);
    }

    /// <summary>Content upload with the stored form of canonical data.</summary>
    public static ContentUpload ToUpload(string title, JsonObject data) => Upload(title, StructuredData.Serialize(data));

    private static ContentUpload Upload(string title, byte[] bytes)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var name = new string(title.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return ContentUpload.FromBytes($"{(name.Length == 0 ? "data" : name)}.json", ContentStructure.MediaType, bytes);
    }

    /// <summary>Values for metadata fields mapped from the data, limited to what the type's data dictionary accepts.</summary>
    private async Task<IReadOnlyDictionary<string, string>> MappedValuesAsync(
        ContentStructure structure, JsonObject data, string documentType, CancellationToken ct)
    {
        var mapped = StructuredData.ExtractMetadata(structure, data);
        if (mapped.Count == 0)
        {
            return mapped;
        }

        var dictionary = await documents.GetDataDictionaryAsync(documentType, ct);
        return mapped.Where(p => dictionary.AllowsFreeValues || dictionary.Find(p.Key) is not null)
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
    }

    private async Task<ContentStructure> LoadAsync(string name, CancellationToken ct)
    {
        var structure = await structures.GetAsync(name, ct);
        StructuredData.Check(structure);
        var labels = await referenceData.GetStructureFieldsAsync(ct);

        StructureField Localize(StructureField field) => new()
        {
            Code = field.Code,
            Type = field.Type,
            IsRequired = field.IsRequired,
            Name = labels.FirstOrDefault(l => string.Equals(l.Code, field.Code, StringComparison.Ordinal)) is { Name.Count: > 0 } item
                ? item.Name
                : field.Name,
            AllowedValues = field.AllowedValues,
            AllowedValueNames = field.AllowedValues
                .Select(v => (Value: v, Item: labels.FirstOrDefault(l => string.Equals(l.Code, $"{field.Code}:{v}", StringComparison.Ordinal))))
                .Where(x => x.Item is { Name.Count: > 0 })
                .ToDictionary(x => x.Value, x => (IReadOnlyDictionary<string, string>)x.Item!.Name, StringComparer.Ordinal),
            Pattern = field.Pattern,
            IsMultiline = field.IsMultiline,
            MinValue = field.MinValue,
            MaxValue = field.MaxValue,
            MaxItems = field.MaxItems,
            Columns = field.Columns,
            IsCollapsed = field.IsCollapsed,
            Lookup = field.Lookup,
            LookupColumn = field.LookupColumn,
            LookupFill = field.LookupFill,
            IsLookupOpen = field.IsLookupOpen,
            Decimals = field.Decimals,
            Digits = field.Digits,
            Formula = field.Formula,
            MetadataField = field.MetadataField,
            DefaultValue = field.DefaultValue,
            Fields = field.Fields.Select(Localize).ToList(),
        };

        return new ContentStructure { Name = structure.Name, Label = structure.Label, Fields = structure.Fields.Select(Localize).ToList() };
    }
}
