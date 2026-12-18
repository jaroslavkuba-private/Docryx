using Docryx.AD;
using Docryx.AD.Access;
using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;
using Microsoft.Extensions.Options;

namespace Docryx.DMS;

/// <summary>
/// Application service of DocryxDMS. Every change appends a new row to the document's
/// ascending version series and then moves the header's pointer to that row.
/// </summary>
/// <remarks>
/// Write order: content → version number → metadata entry → version row → current pointer.
/// If a step fails, earlier writes stay as unreferenced rows (harmless orphans) and the
/// current pointer still points to the previous, consistent version.
/// </remarks>
public sealed class DocumentService(
    IDocumentRepository documents,
    IContentStore contents,
    IMetadataStore metadata,
    IReferenceDataProvider referenceData,
    IDataDictionaryProvider dictionaries,
    IFolderStore folders,
    INumberSeriesStore numberSeries,
    INumberCounterStore numberCounters,
    IAccessControl access,
    IAccessPolicyProvider policy,
    IOptions<DmsOptions> options,
    TimeProvider? clock = null)
{
    private readonly DmsOptions options = options.Value;
    private readonly TimeProvider clock = clock ?? TimeProvider.System;

    /// <summary>Prefix of metadata value names in <see cref="MetadataEntry.ChangedFields"/>.</summary>
    public const string ValuePrefix = "values.";

    /// <summary>
    /// The fixed list of document types (maintained in Squidex), ordered, including inactive ones
    /// so that existing documents can still show their type name.
    /// </summary>
    public async Task<ReferenceCatalog> GetDocumentTypesAsync(CancellationToken ct = default) =>
        new("document-types", await referenceData.GetDocumentTypesAsync(ct));

    /// <summary>Known metadata fields with localized labels (maintained in Squidex).</summary>
    public async Task<ReferenceCatalog> GetMetadataFieldsAsync(CancellationToken ct = default) =>
        new("metadata-fields", await referenceData.GetMetadataFieldsAsync(ct));

    /// <summary>
    /// The data dictionary of a document type: the Squidex schema its metadata is stored in and
    /// the fields it defines, with labels localized from the <c>metadata-fields</c> list
    /// (falling back to the schema field label, then the code).
    /// </summary>
    public async Task<DataDictionary> GetDataDictionaryAsync(string documentType, CancellationToken ct = default)
    {
        var type = (await GetDocumentTypesAsync(ct)).Find(documentType)
            ?? throw new UnknownReferenceException("document-types", documentType, []);
        return await LoadDictionaryAsync(DictionaryName(type.DataDictionary), ct);
    }

    /// <summary>Creates a document together with version 1.</summary>
    public async Task<DocumentHeader> CreateAsync(DocryxUser user, NewDocument request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
        var documentType = (await GetDocumentTypesAsync(ct)).RequireActive(request.DocumentType);
        var typeLevel = await LevelAsync(user, documentType.Code, [], ct);
        DocumentAccess.Demand(user, typeLevel, AccessLevel.Edit, $"document type '{documentType.Code}'");
        var rights = await NormalizeAccessAsync(request.Access, ct);
        if (rights.Count > 0)
        {
            DocumentAccess.Demand(user, typeLevel, AccessLevel.Delete, $"rights of document type '{documentType.Code}'");
        }

        var dictionary = await LoadDictionaryAsync(DictionaryName(documentType.DataDictionary), ct);
        var folderId = await RequireFolderAsync(request.FolderId, ct);
        var tags = NormalizeKeywords(request.Keywords);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        ApplyValues(dictionary, values, request.Metadata, changed: null);

        var now = clock.GetUtcNow();
        var header = new DocumentHeader
        {
            Id = IdGenerator.NewId(),
            Title = request.Title.Trim(),
            DocumentType = documentType.Code,
            DataDictionary = dictionary.Name,
            CreatedAt = now,
            CreatedBy = user.Id,
            ModifiedAt = now,
            ModifiedBy = user.Id,
        };

        var series = await ResolveSeriesAsync(request.NumberSeries, documentType.Code, ct);

        await documents.InsertAsync(header, ct);
        var content = await StoreContentAsync(user, header.Id, request.Content, dictionary.ContentTable, ct);

        // The number is issued as late as possible, so a failed upload does not leave a gap in the series.
        var issued = series is null ? null : await IssueNumberAsync(series, ct);

        var changed = new List<string> { "title", "documentType", "content" };
        if (issued is not null)
        {
            changed.Add("documentNumber");
        }

        if (folderId is not null)
        {
            changed.Add("folderId");
        }

        if (tags.Count > 0)
        {
            changed.Add("tags");
        }

        if (rights.Count > 0)
        {
            changed.Add("access");
        }

        changed.AddRange(values.Keys.Order(StringComparer.Ordinal).Select(k => ValuePrefix + k));

        await CommitAsync(user, header.Id, dictionary.Name, previous: null, DocumentAction.Created, request.Comment, changed,
            header.Title, header.DocumentType, content, values, folderId, tags, rights, isDeleted: false, ct, issued);
        return await RequireAsync(header.Id, ct);
    }

    /// <summary>Adds a new immutable content as the current one; metadata is carried over.</summary>
    public Task<DocumentVersion> AddContentAsync(
        DocryxUser user, string documentId, ContentUpload content, string? comment = null, CancellationToken ct = default) =>
        AddContentAsync(user, documentId, content, comment, values: null, ct);

    /// <summary>
    /// Adds a new immutable content as the current one and, in the same version, changes metadata
    /// values (key → value; an empty value removes the key). Used when values are derived from the
    /// content, e.g. the total of a structured invoice.
    /// </summary>
    public async Task<DocumentVersion> AddContentAsync(
        DocryxUser user, string documentId, ContentUpload content, string? comment,
        IReadOnlyDictionary<string, string>? values, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        await RequireLevelAsync(user, documentId, AccessLevel.Edit, ct);
        var (dictionaryName, current) = await RequireCurrentAsync(documentId, mustBeActive: true, ct);

        // Values are validated before the content is stored, so invalid input leaves nothing behind.
        var changed = new List<string> { "content" };
        var newValues = new Dictionary<string, string>(current.Values, StringComparer.Ordinal);
        var dictionary = await LoadDictionaryAsync(dictionaryName, ct);
        if (values is { Count: > 0 })
        {
            ApplyValues(dictionary, newValues, values, changed);
        }

        var stored = await StoreContentAsync(user, documentId, content, dictionary.ContentTable, ct);
        return await CommitAsync(user, documentId, dictionaryName, current, DocumentAction.ContentAdded, comment, changed,
            current.Title, current.DocumentType, stored, newValues, current.FolderId, current.Keywords, current.Access, isDeleted: false, ct);
    }

    /// <summary>
    /// Appends a metadata entry with the given changes. The new entry is a full snapshot of the
    /// resulting state; earlier entries are never touched, so the full history stays available.
    /// </summary>
    public async Task<DocumentVersion> AddMetadataAsync(
        DocryxUser user, string documentId, MetadataChange change, string? comment = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        var level = (await RequireLevelAsync(user, documentId, AccessLevel.Edit, ct)).Level;
        var (dictionaryName, current) = await RequireCurrentAsync(documentId, mustBeActive: true, ct);

        var changed = new List<string>();
        var title = current.Title;
        if (change.Title is { } newTitle && !string.IsNullOrWhiteSpace(newTitle) && newTitle.Trim() != current.Title)
        {
            title = newTitle.Trim();
            changed.Add("title");
        }

        var documentType = current.DocumentType;
        if (change.DocumentType is { } newType)
        {
            var type = (await GetDocumentTypesAsync(ct)).RequireActive(newType);
            if (type.Code != current.DocumentType)
            {
                // Metadata entries of a document all live in one dictionary (schema).
                if (DictionaryName(type.DataDictionary) != dictionaryName)
                {
                    throw new ArgumentException(
                        $"Type '{type.Code}' uses data dictionary '{DictionaryName(type.DataDictionary)}', " +
                        $"but the document is stored in '{dictionaryName}'.", nameof(change));
                }

                // The user must be allowed to edit documents of the new type as well.
                DocumentAccess.Demand(user, await LevelAsync(user, type.Code, current.Access, ct), AccessLevel.Edit, $"document type '{type.Code}'");
                documentType = type.Code;
                changed.Add("documentType");
            }
        }

        var values = new Dictionary<string, string>(current.Values, StringComparer.Ordinal);
        if (change.Values is { Count: > 0 })
        {
            ApplyValues(await LoadDictionaryAsync(dictionaryName, ct), values, change.Values, changed);
        }

        var folderId = current.FolderId;
        if (change.FolderId is not null)
        {
            var target = await RequireFolderAsync(change.FolderId, ct);
            if (target != current.FolderId)
            {
                folderId = target;
                changed.Add("folderId");
            }
        }

        var tags = current.Keywords;
        if (change.Keywords is not null)
        {
            var newTags = NormalizeKeywords(change.Keywords);
            if (!newTags.SequenceEqual(current.Keywords, StringComparer.Ordinal))
            {
                tags = newTags;
                changed.Add("tags");
            }
        }

        var rights = current.Access;
        if (change.Access is not null)
        {
            var newRights = await NormalizeAccessAsync(change.Access, ct);
            if (!newRights.SequenceEqual(current.Access))
            {
                DocumentAccess.Demand(user, level, AccessLevel.Delete, $"rights of document '{documentId}'");
                rights = newRights;
                changed.Add("access");
            }
        }

        if (changed.Count == 0)
        {
            throw new ArgumentException("The change does not modify anything.", nameof(change));
        }

        return await CommitAsync(user, documentId, dictionaryName, current, DocumentAction.MetadataChanged, comment, changed,
            title, documentType, current.Content, values, folderId, tags, rights, isDeleted: false, ct);
    }

    /// <summary>
    /// Marks a document as deleted. Deletion is a metadata entry like any other change:
    /// content, metadata and the version history are kept and the document can be restored.
    /// </summary>
    public async Task<DocumentVersion> DeleteAsync(DocryxUser user, string documentId, string reason, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        await RequireLevelAsync(user, documentId, AccessLevel.Delete, ct);
        var (dictionaryName, current) = await RequireCurrentAsync(documentId, mustBeActive: true, ct);

        return await CommitAsync(user, documentId, dictionaryName, current, DocumentAction.Deleted, reason, ["isDeleted"],
            current.Title, current.DocumentType, current.Content, current.Values, current.FolderId, current.Keywords, current.Access, isDeleted: true, ct);
    }

    /// <summary>Restores a deleted document (again recorded as a new metadata entry).</summary>
    public async Task<DocumentVersion> RestoreAsync(DocryxUser user, string documentId, string reason, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        await RequireLevelAsync(user, documentId, AccessLevel.Delete, ct);
        var (dictionaryName, current) = await RequireCurrentAsync(documentId, mustBeActive: false, ct);
        if (!current.IsDeleted)
        {
            throw new InvalidOperationException($"Document '{documentId}' is not deleted.");
        }

        return await CommitAsync(user, documentId, dictionaryName, current, DocumentAction.Restored, reason, ["isDeleted"],
            current.Title, current.DocumentType, current.Content, current.Values, current.FolderId, current.Keywords, current.Access, isDeleted: false, ct);
    }

    /// <summary>
    /// Checks the integrity of a document: every version's metadata entry must exist and match the
    /// hash recorded in MongoDB, and (optionally) every content's bytes must match its SHA-256.
    /// </summary>
    public async Task<VerificationResult> VerifyAsync(DocryxUser user, string documentId, bool verifyContent = true, CancellationToken ct = default)
    {
        var (header, _) = await RequireLevelAsync(user, documentId, AccessLevel.Read, ct);
        var problems = new List<string>();
        var checkedContent = new HashSet<string>(StringComparer.Ordinal);

        foreach (var version in await documents.GetVersionsAsync(documentId, ct))
        {
            var entry = await metadata.GetAsync(DictionaryName(header.DataDictionary), version.MetadataId, ct);
            if (entry is null)
            {
                problems.Add($"v{version.Number}: metadata entry {version.MetadataId} is missing.");
            }
            else if (MetadataHasher.Compute(entry) is var actual && (actual != entry.Hash || actual != version.MetadataHash))
            {
                problems.Add($"v{version.Number}: metadata entry {version.MetadataId} was modified.");
            }

            if (verifyContent && checkedContent.Add(version.ContentId))
            {
                await using var content = await OpenAsync(version.ContentId, ct);
                if (content is null)
                {
                    problems.Add($"v{version.Number}: content {version.ContentId} is missing.");
                    continue;
                }

                await using var hashing = new LimitedHashingStream(content.Stream, long.MaxValue);
                await hashing.CopyToAsync(Stream.Null, ct);
                if (hashing.Sha256 != version.ContentSha256 || hashing.Sha256 != content.Info.Sha256)
                {
                    problems.Add($"v{version.Number}: content {version.ContentId} was modified.");
                }
            }
        }

        return new VerificationResult(documentId, problems);
    }

    /// <summary>Loads a document header or returns null.</summary>
    public async Task<DocumentHeader?> GetAsync(DocryxUser user, string documentId, CancellationToken ct = default)
    {
        if (await documents.GetAsync(documentId, ct) is not { } header)
        {
            return null;
        }

        DocumentAccess.Demand(user, await LevelAsync(user, header.DocumentType, header.Access, ct), AccessLevel.Read, $"document '{documentId}'");
        return header;
    }

    /// <summary>The access level of the user to a document (for enabling actions in a UI).</summary>
    public async Task<AccessLevel> GetAccessLevelAsync(DocryxUser user, string documentId, CancellationToken ct = default)
    {
        var header = await RequireAsync(documentId, ct);
        return await LevelAsync(user, header.DocumentType, header.Access, ct);
    }

    /// <summary>All Docryx roles (for choosing a role in document rights).</summary>
    public Task<IReadOnlyList<AccessRole>> GetAccessRolesAsync(CancellationToken ct = default) => policy.GetRolesAsync(ct);

    /// <summary>Lists documents, most recently modified first, filtered by folder, search text (title or keyword) and deleted state.</summary>
    public async Task<IReadOnlyList<DocumentHeader>> ListAsync(DocryxUser user, DocumentQuery? query = null, CancellationToken ct = default)
    {
        // Documents the user may not read are left out (a page can therefore hold fewer items than requested).
        var result = new List<DocumentHeader>();
        foreach (var header in await documents.ListAsync(query ?? new DocumentQuery(), ct))
        {
            if (await LevelAsync(user, header.DocumentType, header.Access, ct) >= AccessLevel.Read)
            {
                result.Add(header);
            }
        }

        return result;
    }

    // --- number series (evidenční řady) -----------------------------------------------------

    /// <summary>All number series, including inactive ones, ordered.</summary>
    public async Task<IReadOnlyList<NumberSeries>> GetNumberSeriesAsync(DocryxUser user, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsRead);
        return Ordered(await numberSeries.ListAsync(ct));
    }

    /// <summary>
    /// Active number series that documents of <paramref name="documentType"/> can be numbered from;
    /// the default series (if any) comes first.
    /// </summary>
    public async Task<IReadOnlyList<NumberSeries>> GetNumberSeriesForTypeAsync(DocryxUser user, string documentType, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsRead);
        return Ordered(await numberSeries.ListAsync(ct))
            .Where(s => s.IsActive && s.AppliesTo(documentType))
            .OrderBy(s => s.IsDefault ? 0 : 1)
            .ToList();
    }

    /// <summary>Creates a number series.</summary>
    public async Task<NumberSeries> CreateNumberSeriesAsync(DocryxUser user, NumberSeriesDefinition definition, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.NumberSeriesManage);
        ArgumentNullException.ThrowIfNull(definition);
        var code = definition.Code?.Trim() ?? string.Empty;
        if (!IsValidSeriesCode(code))
        {
            throw new InvalidNumberSeriesException(InvalidNumberSeriesReason.Code, code);
        }

        var all = await numberSeries.ListAsync(ct);
        if (all.Any(s => string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidNumberSeriesException(InvalidNumberSeriesReason.CodeTaken, code);
        }

        var series = await ValidateSeriesAsync(code, string.Empty, definition, all, all.Count == 0 ? 10 : all.Max(s => s.SortOrder) + 10, ct);
        return await numberSeries.CreateAsync(series, ct);
    }

    /// <summary>
    /// Changes a number series. The code stays; a new format or start number applies to numbers
    /// issued from now on. Numbers already issued never change.
    /// </summary>
    public async Task<NumberSeries> UpdateNumberSeriesAsync(DocryxUser user, string code, NumberSeriesDefinition definition, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.NumberSeriesManage);
        ArgumentNullException.ThrowIfNull(definition);
        var all = await numberSeries.ListAsync(ct);
        var existing = all.FirstOrDefault(s => string.Equals(s.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new UnknownReferenceException("number-series", code, all.Select(s => s.Code));

        var series = await ValidateSeriesAsync(existing.Code, existing.Id, definition, all, existing.SortOrder, ct);
        await numberSeries.UpdateAsync(series, ct);
        return series;
    }

    /// <summary>The number the series would issue now (nothing is reserved; another user may take it first).</summary>
    public async Task<string> PreviewNextNumberAsync(DocryxUser user, string code, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsRead);
        var series = await RequireSeriesAsync(code, ct);
        var date = Today();
        var last = await numberCounters.GetLastAsync(series.Code, NumberFormat.Period(series.Reset, date), ct) ?? 0;
        return NumberFormat.Format(series.Format, date, Math.Max(last, series.StartNumber - 1) + 1);
    }

    /// <summary>Formats a sample number without a stored series (e.g. to preview a format while editing it).</summary>
    public string PreviewFormat(string format, NumberingReset reset, long sequence = 1)
    {
        NumberFormat.Validate(format, reset);
        return NumberFormat.Format(format, Today(), Math.Max(1, sequence));
    }

    /// <summary>
    /// Gives a document that has no number yet a number from a series (null = the default series of
    /// its type). Recorded as a new metadata entry; the number can never be changed afterwards.
    /// </summary>
    public async Task<DocumentVersion> AssignNumberAsync(
        DocryxUser user, string documentId, string? seriesCode = null, string? comment = null, CancellationToken ct = default)
    {
        await RequireLevelAsync(user, documentId, AccessLevel.Edit, ct);
        var (dictionaryName, current) = await RequireCurrentAsync(documentId, mustBeActive: true, ct);
        if (current.DocumentNumber is not null)
        {
            throw new DocumentAlreadyNumberedException(documentId, current.DocumentNumber);
        }

        var series = await ResolveSeriesAsync(seriesCode, current.DocumentType, ct)
            ?? throw new UnknownReferenceException("number-series", seriesCode, []);
        var issued = await IssueNumberAsync(series, ct);

        return await CommitAsync(user, documentId, dictionaryName, current, DocumentAction.MetadataChanged, comment, ["documentNumber"],
            current.Title, current.DocumentType, current.Content, current.Values, current.FolderId, current.Keywords, current.Access, isDeleted: false, ct, issued);
    }

    private static List<NumberSeries> Ordered(IEnumerable<NumberSeries> series) =>
        series.OrderBy(s => s.SortOrder).ThenBy(s => s.Code, StringComparer.Ordinal).ToList();

    private static bool IsValidSeriesCode(string code) =>
        code.Length is >= 1 and <= 32 && code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private async Task<NumberSeries> ValidateSeriesAsync(
        string code, string id, NumberSeriesDefinition d, IReadOnlyList<NumberSeries> all, int sortOrder, CancellationToken ct)
    {
        var names = (d.Name ?? new Dictionary<string, string>())
            .Where(p => !string.IsNullOrWhiteSpace(p.Key) && !string.IsNullOrWhiteSpace(p.Value))
            .ToDictionary(p => p.Key.Trim(), p => p.Value.Trim(), StringComparer.OrdinalIgnoreCase);
        if (names.Count == 0)
        {
            throw new InvalidNumberSeriesException(InvalidNumberSeriesReason.Name, code);
        }

        var format = d.Format?.Trim() ?? string.Empty;
        NumberFormat.Validate(format, d.Reset);
        if (d.StartNumber < 1)
        {
            throw new InvalidNumberSeriesException(InvalidNumberSeriesReason.StartNumber, code);
        }

        // Every type must exist in the document type list (inactive types are allowed: old documents).
        var catalog = await GetDocumentTypesAsync(ct);
        var types = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var raw in d.DocumentTypes ?? [])
        {
            if (!string.IsNullOrWhiteSpace(raw))
            {
                types.Add((catalog.Find(raw.Trim()) ?? throw new UnknownReferenceException("document-types", raw, catalog.Active.Select(t => t.Code))).Code);
            }
        }

        if (types.Count == 0)
        {
            throw new InvalidNumberSeriesException(InvalidNumberSeriesReason.DocumentTypes, code);
        }

        // A document type can have only one active default series, otherwise the automatic choice is ambiguous.
        if (d.IsDefault && d.IsActive && all.FirstOrDefault(s =>
                s.IsDefault && s.IsActive && !string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase)
                && s.DocumentTypes.Any(types.Contains)) is { } other)
        {
            throw new NumberSeriesDefaultConflictException(code, other.Code, other.DocumentTypes.First(types.Contains));
        }

        return new NumberSeries
        {
            Id = id,
            Code = code,
            Name = names,
            Format = format,
            Reset = d.Reset,
            StartNumber = d.StartNumber,
            DocumentTypes = types.ToList(),
            IsDefault = d.IsDefault,
            IsActive = d.IsActive,
            SortOrder = sortOrder,
        };
    }

    private async Task<NumberSeries> RequireSeriesAsync(string code, CancellationToken ct)
    {
        var all = await numberSeries.ListAsync(ct);
        return all.FirstOrDefault(s => string.Equals(s.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new UnknownReferenceException("number-series", code, all.Select(s => s.Code));
    }

    /// <summary>
    /// The series a new number comes from: <paramref name="requested"/> empty = none; null = the
    /// default series of the type (or none); otherwise that series, which must be active and allowed for the type.
    /// </summary>
    private async Task<NumberSeries?> ResolveSeriesAsync(string? requested, string documentType, CancellationToken ct)
    {
        if (requested is not null && string.IsNullOrWhiteSpace(requested))
        {
            return null;
        }

        var usable = Ordered(await numberSeries.ListAsync(ct)).Where(s => s.IsActive && s.AppliesTo(documentType)).ToList();
        if (requested is null)
        {
            return usable.FirstOrDefault(s => s.IsDefault);
        }

        return usable.FirstOrDefault(s => string.Equals(s.Code, requested.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new UnknownReferenceException("number-series", requested, usable.Select(s => s.Code));
    }

    /// <summary>Allocates the next counter value of the series and formats the document number.</summary>
    private async Task<IssuedNumber> IssueNumberAsync(NumberSeries series, CancellationToken ct)
    {
        var date = Today();
        var period = NumberFormat.Period(series.Reset, date);
        var sequence = await numberCounters.NextAsync(series.Code, period, series.StartNumber, ct);
        var number = NumberFormat.Format(series.Format, date, sequence);

        // Can only happen after the format or start number was changed so that it repeats an old number.
        if (await documents.FindByNumberAsync(number, ct) is { } holder)
        {
            throw new DocumentNumberTakenException(number, holder);
        }

        return new IssuedNumber(series.Code, period, sequence, number);
    }

    /// <summary>Today's date in <see cref="DmsOptions.NumberingTimeZone"/>.</summary>
    private DateOnly Today()
    {
        var zone = string.IsNullOrWhiteSpace(options.NumberingTimeZone)
            ? TimeZoneInfo.Local
            : TimeZoneInfo.FindSystemTimeZoneById(options.NumberingTimeZone);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime);
    }

    // --- folders and keywords -----------------------------------------------------------------

    /// <summary>The folder tree.</summary>
    public async Task<FolderTree> GetFoldersAsync(DocryxUser user, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsRead);
        return new FolderTree(await folders.ListAsync(ct));
    }

    /// <summary>Creates a folder under <paramref name="parentId"/> (null = top level).</summary>
    public async Task<Folder> CreateFolderAsync(DocryxUser user, string name, string? parentId = null, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsWrite);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var tree = new FolderTree(await folders.ListAsync(ct));
        parentId = string.IsNullOrWhiteSpace(parentId) ? null : parentId;
        if (parentId is not null && tree.Find(parentId) is null)
        {
            throw new FolderNotFoundException(parentId);
        }

        var siblings = tree.Children(parentId);
        RequireUniqueName(siblings, name.Trim(), exceptId: null);
        return await folders.CreateAsync(name.Trim(), parentId, siblings.Count == 0 ? 10 : siblings.Max(f => f.SortOrder) + 10, ct);
    }

    /// <summary>Renames a folder.</summary>
    public async Task RenameFolderAsync(DocryxUser user, string folderId, string name, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsWrite);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var tree = new FolderTree(await folders.ListAsync(ct));
        var folder = tree.Find(folderId) ?? throw new FolderNotFoundException(folderId);
        RequireUniqueName(tree.Children(folder.ParentId), name.Trim(), exceptId: folder.Id);
        await folders.RenameAsync(folderId, name.Trim(), ct);
    }

    /// <summary>Deletes a folder that has no subfolders and no documents (deleted documents included).</summary>
    public async Task DeleteFolderAsync(DocryxUser user, string folderId, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsDelete);
        var tree = new FolderTree(await folders.ListAsync(ct));
        _ = tree.Find(folderId) ?? throw new FolderNotFoundException(folderId);
        if (tree.Children(folderId).Count > 0 || await documents.CountInFolderAsync(folderId, ct) > 0)
        {
            throw new FolderNotEmptyException(folderId);
        }

        await folders.DeleteAsync(folderId, ct);
    }

    /// <summary>Keywords already used on documents (for suggestions), sorted.</summary>
    public Task<IReadOnlyList<string>> GetKeywordsAsync(CancellationToken ct = default) => documents.GetKeywordsAsync(ct);

    private static void RequireUniqueName(IEnumerable<Folder> siblings, string name, string? exceptId)
    {
        if (siblings.Any(f => f.Id != exceptId && string.Equals(f.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            throw new FolderNameTakenException(name);
        }
    }

    /// <summary>Returns the folder id to store: null for the root, otherwise an existing folder id.</summary>
    private async Task<string?> RequireFolderAsync(string? folderId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(folderId))
        {
            return null;
        }

        return new FolderTree(await folders.ListAsync(ct)).Find(folderId.Trim())?.Id ?? throw new FolderNotFoundException(folderId);
    }

    /// <summary>Longest allowed keyword.</summary>
    public const int MaxKeywordLength = 60;

    /// <summary>
    /// Normalizes free keywords: trims them, collapses inner whitespace, drops empty ones and
    /// duplicates (case-insensitive, the first spelling wins). Returns them sorted.
    /// </summary>
    public static IReadOnlyList<string> NormalizeKeywords(IEnumerable<string>? input)
    {
        var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var result = new List<string>();
        foreach (var raw in input ?? [])
        {
            var word = string.Join(' ', (raw ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (word.Length == 0)
            {
                continue;
            }

            if (word.Length > MaxKeywordLength)
            {
                throw new ArgumentException($"Keyword '{word}' is longer than {MaxKeywordLength} characters.", nameof(input));
            }

            if (seen.Add(word))
            {
                result.Add(word);
            }
        }

        result.Sort(StringComparer.CurrentCultureIgnoreCase);
        return result;
    }

    /// <summary>Returns the full version series of a document in ascending order.</summary>
    public async Task<IReadOnlyList<DocumentVersion>> GetVersionsAsync(DocryxUser user, string documentId, CancellationToken ct = default)
    {
        await RequireLevelAsync(user, documentId, AccessLevel.Read, ct);
        return await documents.GetVersionsAsync(documentId, ct);
    }

    /// <summary>Returns a metadata entry of a document: the current one, or the one with <paramref name="metadataId"/>.</summary>
    public async Task<MetadataEntry?> GetMetadataAsync(DocryxUser user, string documentId, string? metadataId = null, CancellationToken ct = default)
    {
        var (header, _) = await RequireLevelAsync(user, documentId, AccessLevel.Read, ct);
        var id = metadataId ?? header.CurrentMetadataId;
        return id is null ? null : await metadata.GetAsync(DictionaryName(header.DataDictionary), id, ct);
    }

    /// <summary>Returns all metadata entries of a document, oldest first.</summary>
    public async Task<IReadOnlyList<MetadataEntry>> GetMetadataHistoryAsync(DocryxUser user, string documentId, CancellationToken ct = default)
    {
        var (header, _) = await RequireLevelAsync(user, documentId, AccessLevel.Read, ct);
        return await metadata.GetHistoryAsync(DictionaryName(header.DataDictionary), documentId, ct);
    }

    /// <summary>
    /// Direct content access by content id, without going through the document header.
    /// </summary>
    /// <remarks>Loads all bytes into memory; prefer <see cref="OpenContentAsync"/> for large files.</remarks>
    public async Task<DocumentContent?> GetContentAsync(DocryxUser user, string contentId, CancellationToken ct = default)
    {
        return await RequireContentAccessAsync(user, contentId, ct) is null ? null : await LoadContentAsync(contentId, ct);
    }

    /// <summary>
    /// Direct streaming access by content id. The caller must dispose the returned value.
    /// </summary>
    public async Task<ContentStream?> OpenContentAsync(DocryxUser user, string contentId, CancellationToken ct = default)
    {
        return await RequireContentAccessAsync(user, contentId, ct) is null ? null : await OpenAsync(contentId, ct);
    }

    /// <summary>Returns the description of a content (name, type, size, hash) without its bytes.</summary>
    public Task<ContentInfo?> GetContentInfoAsync(DocryxUser user, string contentId, CancellationToken ct = default) =>
        RequireContentAccessAsync(user, contentId, ct);

    /// <summary>Returns the content of the current version of a document.</summary>
    public async Task<DocumentContent?> GetCurrentContentAsync(DocryxUser user, string documentId, CancellationToken ct = default)
    {
        var (header, _) = await RequireLevelAsync(user, documentId, AccessLevel.Read, ct);
        return header.CurrentContentId is null ? null : await LoadContentAsync(header.CurrentContentId, ct);
    }

    /// <summary>Returns the content of a specific version of a document.</summary>
    public async Task<DocumentContent?> GetVersionContentAsync(DocryxUser user, string documentId, long number, CancellationToken ct = default)
    {
        await RequireLevelAsync(user, documentId, AccessLevel.Read, ct);
        var version = await documents.GetVersionAsync(documentId, number, ct);
        return version is null ? null : await LoadContentAsync(version.ContentId, ct);
    }

    private async Task<ContentRef> StoreContentAsync(DocryxUser user, string documentId, ContentUpload upload, string? table, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(upload);
        ArgumentException.ThrowIfNullOrWhiteSpace(upload.FileName);
        ArgumentNullException.ThrowIfNull(upload.Content);

        var contentId = IdGenerator.NewId();

        // Bytes are streamed into the store; size and hash are computed on the way through.
        await using var hashing = new LimitedHashingStream(upload.Content, options.MaxContentBytes);
        var mediaType = string.IsNullOrWhiteSpace(upload.MediaType) ? "application/octet-stream" : upload.MediaType;
        var (storage, location) = await contents.UploadAsync(contentId, upload.FileName, mediaType, table, hashing, ct);

        var info = new ContentInfo
        {
            Id = contentId,
            DocumentId = documentId,
            FileName = upload.FileName,
            MediaType = mediaType,
            Storage = storage,
            Location = location,
            Length = hashing.BytesRead,
            Sha256 = hashing.Sha256,
            CreatedAt = clock.GetUtcNow(),
            CreatedBy = user.Id,
        };

        await contents.InsertInfoAsync(info, ct);
        return new ContentRef(info.Id, info.FileName, info.MediaType, info.Length, info.Sha256, info.Storage, info.Location);
    }

    private async Task<DocumentContent?> LoadContentAsync(string contentId, CancellationToken ct)
    {
        await using var content = await OpenAsync(contentId, ct);
        if (content is null)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        await content.Stream.CopyToAsync(buffer, ct);
        var info = content.Info;
        return new DocumentContent
        {
            Id = info.Id,
            DocumentId = info.DocumentId,
            FileName = info.FileName,
            MediaType = info.MediaType,
            Length = info.Length,
            Sha256 = info.Sha256,
            CreatedAt = info.CreatedAt,
            CreatedBy = info.CreatedBy,
            Data = buffer.ToArray(),
        };
    }

    private async Task<ContentStream?> OpenAsync(string contentId, CancellationToken ct)
    {
        if (await contents.GetInfoAsync(contentId, ct) is not { } info)
        {
            return null;
        }

        return await contents.OpenReadAsync(info, ct) is { } stream ? new ContentStream(info, stream) : null;
    }

    /// <summary>
    /// Writes one change: reserves the next version number, appends the metadata entry
    /// (who/when/what + resulting state + hash), appends the version row and moves the pointer.
    /// </summary>
    private async Task<DocumentVersion> CommitAsync(
        DocryxUser user,
        string documentId,
        string dictionary,
        MetadataEntry? previous,
        DocumentAction action,
        string? reason,
        IReadOnlyList<string> changedFields,
        string title,
        string documentType,
        ContentRef content,
        IReadOnlyDictionary<string, string> values,
        string? folderId,
        IReadOnlyList<string> tags,
        IReadOnlyList<AccessEntry> rights,
        bool isDeleted,
        CancellationToken ct,
        IssuedNumber? issued = null)
    {
        var number = await documents.AllocateVersionAsync(documentId, ct);
        var occurredAt = MetadataHasher.Normalize(clock.GetUtcNow());

        // Base audit fields: created stays as it was; modified moves only on content or metadata
        // edits; deleted is set by deletion and cleared by restore (the history keeps it).
        var edits = action is DocumentAction.Created or DocumentAction.ContentAdded or DocumentAction.MetadataChanged;
        var (deletedAt, deletedBy) = action switch
        {
            DocumentAction.Deleted => ((DateTimeOffset?)occurredAt, (string?)user.DisplayName),
            DocumentAction.Restored => (null, null),
            _ => (previous?.DeletedAt, previous?.DeletedBy),
        };

        var entry = new MetadataEntry
        {
            // A version that adds content shares its id with the content, so the row
            // { _id, Content } of the content table links straight to this Squidex entry.
            Id = action is DocumentAction.Created or DocumentAction.ContentAdded ? content.ContentId : string.Empty,
            DocumentId = documentId,
            VersionNumber = number,
            Action = action,
            OccurredAt = occurredAt,
            ActorId = user.Id,
            ActorName = user.DisplayName,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            ChangedFields = changedFields,
            Title = title,
            DocumentType = documentType,
            Content = content,
            Values = new Dictionary<string, string>(values, StringComparer.Ordinal),
            IsDeleted = isDeleted,
            FolderId = folderId,
            Keywords = tags,
            // A document number never changes once issued: every later entry carries it over.
            DocumentNumber = issued?.Number ?? previous?.DocumentNumber,
            NumberSeries = issued?.Series ?? previous?.NumberSeries,
            Access = rights,
            CreatedAt = previous?.CreatedAt ?? occurredAt,
            CreatedBy = previous?.CreatedBy ?? user.DisplayName,
            ModifiedAt = edits || previous is null ? occurredAt : previous.ModifiedAt,
            ModifiedBy = edits || previous is null ? user.DisplayName : previous.ModifiedBy,
            DeletedAt = deletedAt,
            DeletedBy = deletedBy,
            Hash = string.Empty,
        };

        var hash = MetadataHasher.Compute(entry);
        var metadataId = await metadata.AppendAsync(dictionary, WithHash(entry, hash), ct);

        var version = new DocumentVersion
        {
            Id = IdGenerator.NewId(),
            DocumentId = documentId,
            Number = number,
            Action = action,
            ContentId = content.ContentId,
            ContentSha256 = content.Sha256,
            MetadataId = metadataId,
            MetadataHash = hash,
            Title = title,
            DocumentType = documentType,
            IsDeleted = isDeleted,
            FolderId = folderId,
            Keywords = tags,
            DocumentNumber = entry.DocumentNumber,
            NumberSeries = entry.NumberSeries,
            Access = rights,
            Comment = entry.Reason,
            CreatedAt = occurredAt,
            CreatedBy = user.Id,
        };

        await documents.AppendVersionAsync(version, ct);
        await documents.MoveCurrentAsync(version, ct);
        return version;
    }

    private static MetadataEntry WithHash(MetadataEntry e, string hash) => new()
    {
        Id = e.Id,
        DocumentId = e.DocumentId,
        VersionNumber = e.VersionNumber,
        Action = e.Action,
        OccurredAt = e.OccurredAt,
        ActorId = e.ActorId,
        ActorName = e.ActorName,
        Reason = e.Reason,
        ChangedFields = e.ChangedFields,
        Title = e.Title,
        DocumentType = e.DocumentType,
        Content = e.Content,
        Values = e.Values,
        IsDeleted = e.IsDeleted,
        FolderId = e.FolderId,
        Keywords = e.Keywords,
        DocumentNumber = e.DocumentNumber,
        NumberSeries = e.NumberSeries,
        Access = e.Access,
        CreatedAt = e.CreatedAt,
        CreatedBy = e.CreatedBy,
        ModifiedAt = e.ModifiedAt,
        ModifiedBy = e.ModifiedBy,
        DeletedAt = e.DeletedAt,
        DeletedBy = e.DeletedBy,
        Hash = hash,
    };

    private async Task<(string Dictionary, MetadataEntry Entry)> RequireCurrentAsync(string documentId, bool mustBeActive, CancellationToken ct)
    {
        var header = await RequireAsync(documentId, ct);
        if (mustBeActive && header.IsDeleted)
        {
            throw new DocumentDeletedException(documentId);
        }

        var dictionary = DictionaryName(header.DataDictionary);
        if (header.CurrentMetadataId is null || await metadata.GetAsync(dictionary, header.CurrentMetadataId, ct) is not { } current)
        {
            throw new InvalidOperationException($"Document '{documentId}' has no current metadata entry.");
        }

        return (dictionary, current);
    }

    private string DictionaryName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? options.DefaultDataDictionary : name.Trim();

    private async Task<DataDictionary> LoadDictionaryAsync(string name, CancellationToken ct)
    {
        var dictionary = await dictionaries.GetAsync(name, ct);
        var labels = await GetMetadataFieldsAsync(ct);
        return new DataDictionary
        {
            Name = dictionary.Name,
            AllowsFreeValues = dictionary.AllowsFreeValues,
            ContentTable = dictionary.ContentTable,
            Fields = dictionary.Fields.Select(f => new MetadataFieldDefinition
            {
                Code = f.Code,
                Type = f.Type,
                IsRequired = f.IsRequired,
                Name = labels.Find(f.Code) is { } item && item.Name.Count > 0 ? item.Name : f.Name,
            }).ToList(),
        };
    }

    /// <summary>
    /// Validates <paramref name="input"/> against the dictionary and applies it to <paramref name="values"/>:
    /// values are converted to canonical form, empty values remove the key. Changed keys are added to
    /// <paramref name="changed"/>.
    /// </summary>
    private static void ApplyValues(
        DataDictionary dictionary, Dictionary<string, string> values, IReadOnlyDictionary<string, string>? input, List<string>? changed)
    {
        foreach (var (rawKey, rawValue) in input ?? new Dictionary<string, string>())
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(rawKey);
            var key = rawKey.Trim();
            var field = dictionary.Find(key);
            if (field is null && !dictionary.AllowsFreeValues)
            {
                throw new UnknownMetadataFieldException(key, dictionary.Name);
            }

            var value = MetadataValues.Normalize(field?.Type ?? MetadataFieldType.Text, key, rawValue);
            var had = values.TryGetValue(key, out var old);
            if (value is null)
            {
                if (had)
                {
                    values.Remove(key);
                    changed?.Add(ValuePrefix + key);
                }
            }
            else if (!had || old != value)
            {
                values[key] = value;
                changed?.Add(ValuePrefix + key);
            }
        }
    }

    /// <summary>Content is readable when its document is readable; returns the content info or null.</summary>
    private async Task<ContentInfo?> RequireContentAccessAsync(DocryxUser user, string contentId, CancellationToken ct)
    {
        if (await contents.GetInfoAsync(contentId, ct) is not { } info)
        {
            return null;
        }

        await RequireLevelAsync(user, info.DocumentId, AccessLevel.Read, ct);
        return info;
    }

    private async Task<AccessLevel> LevelAsync(DocryxUser user, string documentType, IReadOnlyList<AccessEntry> rights, CancellationToken ct)
    {
        if (user.Has(DocryxPermissions.AccessManage))
        {
            return AccessLevel.Delete;
        }

        var userRoles = await policy.GetUserRolesAsync(user.Id, ct);
        var roles = userRoles.Count == 0 ? [] : await policy.GetRolesAsync(ct);
        return DocumentAccess.Evaluate(user, userRoles, roles, documentType, rights);
    }

    private async Task<(DocumentHeader Header, AccessLevel Level)> RequireLevelAsync(
        DocryxUser user, string documentId, AccessLevel required, CancellationToken ct)
    {
        var header = await RequireAsync(documentId, ct);
        var level = await LevelAsync(user, header.DocumentType, header.Access, ct);
        DocumentAccess.Demand(user, level, required, $"document '{documentId}'");
        return (header, level);
    }

    /// <summary>
    /// Validates document rights: principals must be set, roles must exist. Returns them deduplicated
    /// (last entry for the same principal wins) and sorted, so equal sets compare equal.
    /// </summary>
    private async Task<IReadOnlyList<AccessEntry>> NormalizeAccessAsync(IEnumerable<AccessEntry>? input, CancellationToken ct)
    {
        var result = new Dictionary<(PrincipalKind, string), AccessEntry>();
        IReadOnlyList<AccessRole>? roles = null;
        foreach (var entry in input ?? [])
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.Principal);
            var principal = entry.Principal.Trim();
            if (entry.Kind == PrincipalKind.Role)
            {
                roles ??= await policy.GetRolesAsync(ct);
                principal = roles.FirstOrDefault(r => string.Equals(r.Code, principal, StringComparison.OrdinalIgnoreCase))?.Code
                    ?? throw new UnknownReferenceException("access-roles", principal, roles.Select(r => r.Code));
            }

            result[(entry.Kind, principal.ToLowerInvariant())] = entry with { Principal = principal };
        }

        return result.Values.OrderBy(e => e.Kind).ThenBy(e => e.Principal, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private async Task<DocumentHeader> RequireAsync(string documentId, CancellationToken ct) =>
        await documents.GetAsync(documentId, ct) ?? throw new DocumentNotFoundException(documentId);

}
