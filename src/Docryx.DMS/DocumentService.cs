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
/// Write order: content → metadata → version number → version row → current pointer.
/// If a step fails, earlier writes stay as unreferenced rows (harmless orphans) and the
/// current pointer still points to the previous, consistent version.
/// </remarks>
public sealed class DocumentService(
    IDocumentRepository documents,
    IContentStore contents,
    IMetadataStore metadata,
    IReferenceDataProvider referenceData,
    IAccessControl access,
    IOptions<DmsOptions> options,
    TimeProvider? clock = null)
{
    private readonly DmsOptions options = options.Value;
    private readonly TimeProvider clock = clock ?? TimeProvider.System;

    /// <summary>
    /// The fixed list of document types (maintained in Squidex), ordered, including inactive ones
    /// so that existing documents can still show their type name.
    /// </summary>
    public async Task<ReferenceCatalog> GetDocumentTypesAsync(CancellationToken ct = default) =>
        new("document-types", await referenceData.GetDocumentTypesAsync(ct));

    /// <summary>Known metadata fields with localized labels (maintained in Squidex).</summary>
    public async Task<ReferenceCatalog> GetMetadataFieldsAsync(CancellationToken ct = default) =>
        new("metadata-fields", await referenceData.GetMetadataFieldsAsync(ct));

    /// <summary>Creates a document together with version 1.</summary>
    public async Task<DocumentHeader> CreateAsync(DocryxUser user, NewDocument request, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsWrite);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
        var documentType = (await GetDocumentTypesAsync(ct)).RequireActive(request.DocumentType);

        var now = clock.GetUtcNow();
        var header = new DocumentHeader
        {
            Id = IdGenerator.NewId(),
            Title = request.Title.Trim(),
            DocumentType = documentType.Code,
            CreatedAt = now,
            CreatedBy = user.Id,
            ModifiedAt = now,
            ModifiedBy = user.Id,
        };

        await documents.InsertAsync(header, ct);

        var contentId = await StoreContentAsync(user, header.Id, request.Content, ct);
        var metadataId = await metadata.AppendAsync(
            header.Id, Copy(request.Metadata), user.Id, ct);

        await AppendVersionAsync(user, header.Id, contentId, metadataId, VersionChange.Created, request.Comment, ct);
        return await RequireAsync(header.Id, ct);
    }

    /// <summary>Adds a new content version; metadata is carried over from the current version.</summary>
    public async Task<DocumentVersion> AddContentAsync(
        DocryxUser user, string documentId, ContentUpload content, string? comment = null, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsWrite);
        var header = await RequireAsync(documentId, ct);

        var contentId = await StoreContentAsync(user, documentId, content, ct);
        var metadataId = header.CurrentMetadataId
            ?? await metadata.AppendAsync(documentId, new Dictionary<string, string>(), user.Id, ct);

        return await AppendVersionAsync(user, documentId, contentId, metadataId, VersionChange.Content, comment, ct);
    }

    /// <summary>
    /// Appends a metadata entry. The new entry is a full snapshot: the current values
    /// combined with <paramref name="values"/> (new keys are added, given keys win).
    /// Earlier entries are never touched, so the full history stays available.
    /// </summary>
    public async Task<DocumentVersion> AddMetadataAsync(
        DocryxUser user, string documentId, IReadOnlyDictionary<string, string> values, string? comment = null, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.MetadataWrite);
        ArgumentNullException.ThrowIfNull(values);

        var header = await RequireAsync(documentId, ct);
        if (header.CurrentContentId is null)
        {
            throw new InvalidOperationException($"Document '{documentId}' has no version yet.");
        }

        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        if (header.CurrentMetadataId is not null && await metadata.GetAsync(header.CurrentMetadataId, ct) is { } current)
        {
            foreach (var (key, value) in current.Values)
            {
                merged[key] = value;
            }
        }

        foreach (var (key, value) in values)
        {
            merged[key] = value;
        }

        var metadataId = await metadata.AppendAsync(documentId, merged, user.Id, ct);
        return await AppendVersionAsync(user, documentId, header.CurrentContentId, metadataId, VersionChange.Metadata, comment, ct);
    }

    /// <summary>Loads a document header or returns null.</summary>
    public Task<DocumentHeader?> GetAsync(DocryxUser user, string documentId, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsRead);
        return documents.GetAsync(documentId, ct);
    }

    /// <summary>Lists documents, most recently modified first.</summary>
    public Task<IReadOnlyList<DocumentHeader>> ListAsync(DocryxUser user, int skip = 0, int take = 100, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsRead);
        return documents.ListAsync(skip, take, ct);
    }

    /// <summary>Returns the full version series of a document in ascending order.</summary>
    public Task<IReadOnlyList<DocumentVersion>> GetVersionsAsync(DocryxUser user, string documentId, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsRead);
        return documents.GetVersionsAsync(documentId, ct);
    }

    /// <summary>Returns a single metadata entry.</summary>
    public Task<MetadataEntry?> GetMetadataAsync(DocryxUser user, string metadataId, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsRead);
        return metadata.GetAsync(metadataId, ct);
    }

    /// <summary>Returns all metadata entries of a document, oldest first.</summary>
    public Task<IReadOnlyList<MetadataEntry>> GetMetadataHistoryAsync(DocryxUser user, string documentId, CancellationToken ct = default)
    {
        access.Demand(user, DocryxPermissions.DocumentsRead);
        return metadata.GetHistoryAsync(documentId, ct);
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

    private async Task<string> StoreContentAsync(DocryxUser user, string documentId, ContentUpload upload, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(upload);
        ArgumentException.ThrowIfNullOrWhiteSpace(upload.FileName);
        ArgumentNullException.ThrowIfNull(upload.Content);

        var contentId = IdGenerator.NewId();

        // Bytes are streamed into the store; size and hash are computed on the way through.
        await using var hashing = new LimitedHashingStream(upload.Content, options.MaxContentBytes);
        await contents.UploadAsync(contentId, upload.FileName, hashing, ct);

        await contents.InsertInfoAsync(new ContentInfo
        {
            Id = contentId,
            DocumentId = documentId,
            FileName = upload.FileName,
            MediaType = string.IsNullOrWhiteSpace(upload.MediaType) ? "application/octet-stream" : upload.MediaType,
            Length = hashing.BytesRead,
            Sha256 = hashing.Sha256,
            CreatedAt = clock.GetUtcNow(),
            CreatedBy = user.Id,
        }, ct);

        return contentId;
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

    private async Task<DocumentVersion> AppendVersionAsync(
        DocryxUser user, string documentId, string contentId, string metadataId, VersionChange change, string? comment, CancellationToken ct)
    {
        var number = await documents.AllocateVersionAsync(documentId, ct);
        var version = new DocumentVersion
        {
            Id = IdGenerator.NewId(),
            DocumentId = documentId,
            Number = number,
            ContentId = contentId,
            MetadataId = metadataId,
            Change = change,
            Comment = comment,
            CreatedAt = clock.GetUtcNow(),
            CreatedBy = user.Id,
        };

        await documents.AppendVersionAsync(version, ct);
        await documents.MoveCurrentAsync(version, ct);
        return version;
    }

    private async Task<DocumentHeader> RequireAsync(string documentId, CancellationToken ct) =>
        await documents.GetAsync(documentId, ct) ?? throw new DocumentNotFoundException(documentId);

    private static Dictionary<string, string> Copy(IReadOnlyDictionary<string, string>? values) =>
        values is null ? new(StringComparer.Ordinal) : new(values, StringComparer.Ordinal);
}
