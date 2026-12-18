using Docryx.AD;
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
    IAccessControl access,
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
        access.Demand(user, DocryxPermissions.DocumentsWrite);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
        var documentType = (await GetDocumentTypesAsync(ct)).RequireActive(request.DocumentType);

        var dictionary = await LoadDictionaryAsync(DictionaryName(documentType.DataDictionary), ct);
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

        await documents.InsertAsync(header, ct);
        var content = await StoreContentAsync(user, header.Id, request.Content, ct);

        var changed = new List<string> { "title", "documentType", "content" };
        changed.AddRange(values.Keys.Order(StringComparer.Ordinal).Select(k => ValuePrefix + k));

        await CommitAsync(user, header.Id, dictionary.Name, previous: null, DocumentAction.Created, request.Comment, changed,
            header.Title, header.DocumentType, content, values, isDeleted: false, ct);
        return await RequireAsync(header.Id, ct);
    }

    /// <summary>Adds a new immutable content as the current one; metadata is carried over.</summary>
    public async Task<DocumentVersion> AddContentAsync(
        DocryxUser user, string documentId, ContentUpload content, string? comment = null, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsWrite);
        var (dictionaryName, current) = await RequireCurrentAsync(documentId, mustBeActive: true, ct);
        var stored = await StoreContentAsync(user, documentId, content, ct);

        return await CommitAsync(user, documentId, dictionaryName, current, DocumentAction.ContentAdded, comment, ["content"],
            current.Title, current.DocumentType, stored, current.Values, isDeleted: false, ct);
    }

    /// <summary>
    /// Appends a metadata entry with the given changes. The new entry is a full snapshot of the
    /// resulting state; earlier entries are never touched, so the full history stays available.
    /// </summary>
    public async Task<DocumentVersion> AddMetadataAsync(
        DocryxUser user, string documentId, MetadataChange change, string? comment = null, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.MetadataWrite);
        ArgumentNullException.ThrowIfNull(change);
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

                documentType = type.Code;
                changed.Add("documentType");
            }
        }

        var values = new Dictionary<string, string>(current.Values, StringComparer.Ordinal);
        if (change.Values is { Count: > 0 })
        {
            ApplyValues(await LoadDictionaryAsync(dictionaryName, ct), values, change.Values, changed);
        }

        if (changed.Count == 0)
        {
            throw new ArgumentException("The change does not modify anything.", nameof(change));
        }

        return await CommitAsync(user, documentId, dictionaryName, current, DocumentAction.MetadataChanged, comment, changed,
            title, documentType, current.Content, values, isDeleted: false, ct);
    }

    /// <summary>
    /// Marks a document as deleted. Deletion is a metadata entry like any other change:
    /// content, metadata and the version history are kept and the document can be restored.
    /// </summary>
    public async Task<DocumentVersion> DeleteAsync(DocryxUser user, string documentId, string reason, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsDelete);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var (dictionaryName, current) = await RequireCurrentAsync(documentId, mustBeActive: true, ct);

        return await CommitAsync(user, documentId, dictionaryName, current, DocumentAction.Deleted, reason, ["isDeleted"],
            current.Title, current.DocumentType, current.Content, current.Values, isDeleted: true, ct);
    }

    /// <summary>Restores a deleted document (again recorded as a new metadata entry).</summary>
    public async Task<DocumentVersion> RestoreAsync(DocryxUser user, string documentId, string reason, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsDelete);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var (dictionaryName, current) = await RequireCurrentAsync(documentId, mustBeActive: false, ct);
        if (!current.IsDeleted)
        {
            throw new InvalidOperationException($"Document '{documentId}' is not deleted.");
        }

        return await CommitAsync(user, documentId, dictionaryName, current, DocumentAction.Restored, reason, ["isDeleted"],
            current.Title, current.DocumentType, current.Content, current.Values, isDeleted: false, ct);
    }

    /// <summary>
    /// Checks the integrity of a document: every version's metadata entry must exist and match the
    /// hash recorded in MongoDB, and (optionally) every content's bytes must match its SHA-256.
    /// </summary>
    public async Task<VerificationResult> VerifyAsync(DocryxUser user, string documentId, bool verifyContent = true, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsRead);
        var problems = new List<string>();
        var checkedContent = new HashSet<string>(StringComparer.Ordinal);
        var header = await RequireAsync(documentId, ct);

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
    public Task<DocumentHeader?> GetAsync(DocryxUser user, string documentId, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsRead);
        return documents.GetAsync(documentId, ct);
    }

    /// <summary>Lists documents, most recently modified first. Deleted documents are hidden unless asked for.</summary>
    public Task<IReadOnlyList<DocumentHeader>> ListAsync(
        DocryxUser user, bool includeDeleted = false, int skip = 0, int take = 100, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsRead);
        return documents.ListAsync(includeDeleted, skip, take, ct);
    }

    /// <summary>Returns the full version series of a document in ascending order.</summary>
    public Task<IReadOnlyList<DocumentVersion>> GetVersionsAsync(DocryxUser user, string documentId, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsRead);
        return documents.GetVersionsAsync(documentId, ct);
    }

    /// <summary>Returns a metadata entry of a document: the current one, or the one with <paramref name="metadataId"/>.</summary>
    public async Task<MetadataEntry?> GetMetadataAsync(DocryxUser user, string documentId, string? metadataId = null, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsRead);
        var header = await RequireAsync(documentId, ct);
        var id = metadataId ?? header.CurrentMetadataId;
        return id is null ? null : await metadata.GetAsync(DictionaryName(header.DataDictionary), id, ct);
    }

    /// <summary>Returns all metadata entries of a document, oldest first.</summary>
    public async Task<IReadOnlyList<MetadataEntry>> GetMetadataHistoryAsync(DocryxUser user, string documentId, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsRead);
        var header = await RequireAsync(documentId, ct);
        return await metadata.GetHistoryAsync(DictionaryName(header.DataDictionary), documentId, ct);
    }

    /// <summary>
    /// Direct content access by content id, without going through the document header.
    /// </summary>
    /// <remarks>Loads all bytes into memory; prefer <see cref="OpenContentAsync"/> for large files.</remarks>
    public Task<DocumentContent?> GetContentAsync(DocryxUser user, string contentId, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.ContentRead);
        return LoadContentAsync(contentId, ct);
    }

    /// <summary>
    /// Direct streaming access by content id. The caller must dispose the returned value.
    /// </summary>
    public Task<ContentStream?> OpenContentAsync(DocryxUser user, string contentId, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.ContentRead);
        return OpenAsync(contentId, ct);
    }

    /// <summary>Returns the description of a content (name, type, size, hash) without its bytes.</summary>
    public Task<ContentInfo?> GetContentInfoAsync(DocryxUser user, string contentId, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.ContentRead);
        return contents.GetInfoAsync(contentId, ct);
    }

    /// <summary>Returns the content of the current version of a document.</summary>
    public async Task<DocumentContent?> GetCurrentContentAsync(DocryxUser user, string documentId, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.ContentRead);
        var header = await RequireAsync(documentId, ct);
        return header.CurrentContentId is null ? null : await LoadContentAsync(header.CurrentContentId, ct);
    }

    /// <summary>Returns the content of a specific version of a document.</summary>
    public async Task<DocumentContent?> GetVersionContentAsync(DocryxUser user, string documentId, long number, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.ContentRead);
        var version = await documents.GetVersionAsync(documentId, number, ct);
        return version is null ? null : await LoadContentAsync(version.ContentId, ct);
    }

    private async Task<ContentRef> StoreContentAsync(DocryxUser user, string documentId, ContentUpload upload, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(upload);
        ArgumentException.ThrowIfNullOrWhiteSpace(upload.FileName);
        ArgumentNullException.ThrowIfNull(upload.Content);

        var contentId = IdGenerator.NewId();

        // Bytes are streamed into the store; size and hash are computed on the way through.
        await using var hashing = new LimitedHashingStream(upload.Content, options.MaxContentBytes);
        await contents.UploadAsync(contentId, upload.FileName, hashing, ct);

        var info = new ContentInfo
        {
            Id = contentId,
            DocumentId = documentId,
            FileName = upload.FileName,
            MediaType = string.IsNullOrWhiteSpace(upload.MediaType) ? "application/octet-stream" : upload.MediaType,
            Length = hashing.BytesRead,
            Sha256 = hashing.Sha256,
            CreatedAt = clock.GetUtcNow(),
            CreatedBy = user.Id,
        };

        await contents.InsertInfoAsync(info, ct);
        return new ContentRef(info.Id, info.FileName, info.MediaType, info.Length, info.Sha256);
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

        return await contents.OpenReadAsync(contentId, ct) is { } stream ? new ContentStream(info, stream) : null;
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
        bool isDeleted,
        CancellationToken ct)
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

    private async Task<DocumentHeader> RequireAsync(string documentId, CancellationToken ct) =>
        await documents.GetAsync(documentId, ct) ?? throw new DocumentNotFoundException(documentId);

}
