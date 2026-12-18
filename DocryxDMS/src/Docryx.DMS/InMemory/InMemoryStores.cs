using System.Collections.Concurrent;
using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;

namespace Docryx.DMS.InMemory;

/// <summary>
/// Process-local <see cref="IDocumentRepository"/> for tests and the desktop demo mode.
/// </summary>
public sealed class InMemoryDocumentRepository : IDocumentRepository
{
    private readonly ConcurrentDictionary<string, DocumentHeader> headers = new();
    private readonly ConcurrentDictionary<(string DocumentId, long Number), DocumentVersion> versions = new();
    private readonly Lock gate = new();

    /// <inheritdoc />
    public Task InsertAsync(DocumentHeader header, CancellationToken ct = default)
    {
        if (!headers.TryAdd(header.Id, header))
        {
            throw new InvalidOperationException($"Document '{header.Id}' already exists.");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<long> AllocateVersionAsync(string documentId, CancellationToken ct = default)
    {
        lock (gate)
        {
            var header = headers.TryGetValue(documentId, out var h) ? h : throw new DocumentNotFoundException(documentId);
            var next = header.LastVersion + 1;
            headers[documentId] = Clone(header, lastVersion: next);
            return Task.FromResult(next);
        }
    }

    /// <inheritdoc />
    public Task AppendVersionAsync(DocumentVersion version, CancellationToken ct = default)
    {
        if (!versions.TryAdd((version.DocumentId, version.Number), version))
        {
            throw new InvalidOperationException($"Version {version.Number} of '{version.DocumentId}' already exists.");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task MoveCurrentAsync(DocumentVersion version, CancellationToken ct = default)
    {
        lock (gate)
        {
            if (headers.TryGetValue(version.DocumentId, out var header) && header.CurrentVersion < version.Number)
            {
                headers[version.DocumentId] = Clone(header, current: version);
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<DocumentHeader?> GetAsync(string documentId, CancellationToken ct = default) =>
        Task.FromResult(headers.TryGetValue(documentId, out var h) ? h : null);

    /// <inheritdoc />
    public Task<IReadOnlyList<DocumentHeader>> ListAsync(bool includeDeleted = false, int skip = 0, int take = 100, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<DocumentHeader>>(
            headers.Values.Where(h => includeDeleted || !h.IsDeleted)
                .OrderByDescending(h => h.ModifiedAt).Skip(skip).Take(take).ToList());

    /// <inheritdoc />
    public Task<DocumentVersion?> GetVersionAsync(string documentId, long number, CancellationToken ct = default) =>
        Task.FromResult(versions.TryGetValue((documentId, number), out var v) ? v : null);

    /// <inheritdoc />
    public Task<IReadOnlyList<DocumentVersion>> GetVersionsAsync(string documentId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<DocumentVersion>>(
            versions.Values.Where(v => v.DocumentId == documentId).OrderBy(v => v.Number).ToList());

    private static DocumentHeader Clone(DocumentHeader h, long? lastVersion = null, DocumentVersion? current = null) => new()
    {
        Id = h.Id,
        Title = current?.Title ?? h.Title,
        DocumentType = current?.DocumentType ?? h.DocumentType,
        DataDictionary = h.DataDictionary,
        IsDeleted = current?.IsDeleted ?? h.IsDeleted,
        LastVersion = lastVersion ?? h.LastVersion,
        CurrentVersion = current?.Number ?? h.CurrentVersion,
        CurrentContentId = current?.ContentId ?? h.CurrentContentId,
        CurrentMetadataId = current?.MetadataId ?? h.CurrentMetadataId,
        CreatedAt = h.CreatedAt,
        CreatedBy = h.CreatedBy,
        ModifiedAt = current?.CreatedAt ?? h.ModifiedAt,
        ModifiedBy = current?.CreatedBy ?? h.ModifiedBy,
    };
}

/// <summary>Process-local <see cref="IContentStore"/>.</summary>
public sealed class InMemoryContentStore : IContentStore
{
    private readonly ConcurrentDictionary<string, byte[]> bytes = new();
    private readonly ConcurrentDictionary<string, ContentInfo> infos = new();

    /// <inheritdoc />
    public async Task UploadAsync(string contentId, string fileName, Stream data, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await data.CopyToAsync(buffer, ct);
        if (!bytes.TryAdd(contentId, buffer.ToArray()))
        {
            throw new InvalidOperationException($"Content '{contentId}' already exists.");
        }
    }

    /// <inheritdoc />
    public Task InsertInfoAsync(ContentInfo info, CancellationToken ct = default)
    {
        if (!infos.TryAdd(info.Id, info))
        {
            throw new InvalidOperationException($"Content '{info.Id}' already exists.");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<ContentInfo?> GetInfoAsync(string contentId, CancellationToken ct = default) =>
        Task.FromResult(infos.TryGetValue(contentId, out var info) ? info : null);

    /// <inheritdoc />
    public Task<Stream?> OpenReadAsync(string contentId, CancellationToken ct = default) =>
        Task.FromResult<Stream?>(bytes.TryGetValue(contentId, out var data) ? new MemoryStream(data, writable: false) : null);

    /// <summary>Number of stored blobs (for tests).</summary>
    internal int BlobCount => bytes.Count;
}

/// <summary>Process-local append-only <see cref="IMetadataStore"/>.</summary>
public sealed class InMemoryMetadataStore : IMetadataStore
{
    private readonly ConcurrentDictionary<string, (string Dictionary, MetadataEntry Entry)> items = new();

    /// <inheritdoc />
    public Task<string> AppendAsync(string dictionary, MetadataEntry entry, CancellationToken ct = default)
    {
        var id = IdGenerator.NewId();
        items[id] = (dictionary, Copy(entry, id));
        return Task.FromResult(id);
    }

    /// <inheritdoc />
    public Task<MetadataEntry?> GetAsync(string dictionary, string entryId, CancellationToken ct = default) =>
        Task.FromResult(items.TryGetValue(entryId, out var e) && e.Dictionary == dictionary ? e.Entry : null);

    /// <inheritdoc />
    public Task<IReadOnlyList<MetadataEntry>> GetHistoryAsync(string dictionary, string documentId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MetadataEntry>>(items.Values
            .Where(e => e.Dictionary == dictionary && e.Entry.DocumentId == documentId)
            .Select(e => e.Entry).OrderBy(e => e.VersionNumber).ToList());

    /// <summary>Number of entries stored in a dictionary (tests only).</summary>
    internal int CountIn(string dictionary) => items.Values.Count(e => e.Dictionary == dictionary);

    /// <summary>Replaces a stored entry, simulating tampering outside Docryx (tests only).</summary>
    internal void Tamper(string entryId, Func<MetadataEntry, MetadataEntry> change) =>
        items[entryId] = (items[entryId].Dictionary, change(items[entryId].Entry));

    internal static MetadataEntry Copy(MetadataEntry e, string id, string? title = null) => new()
    {
        Id = id,
        DocumentId = e.DocumentId,
        VersionNumber = e.VersionNumber,
        Action = e.Action,
        OccurredAt = e.OccurredAt,
        ActorId = e.ActorId,
        ActorName = e.ActorName,
        Reason = e.Reason,
        ChangedFields = e.ChangedFields.ToList(),
        Title = title ?? e.Title,
        DocumentType = e.DocumentType,
        Content = e.Content,
        Values = new Dictionary<string, string>(e.Values, StringComparer.Ordinal),
        IsDeleted = e.IsDeleted,
        CreatedAt = e.CreatedAt,
        CreatedBy = e.CreatedBy,
        ModifiedAt = e.ModifiedAt,
        ModifiedBy = e.ModifiedBy,
        DeletedAt = e.DeletedAt,
        DeletedBy = e.DeletedBy,
        Hash = e.Hash,
    };
}
