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
    public Task<IReadOnlyList<DocumentHeader>> ListAsync(int skip = 0, int take = 100, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<DocumentHeader>>(
            headers.Values.OrderByDescending(h => h.ModifiedAt).Skip(skip).Take(take).ToList());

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
        Title = h.Title,
        DocumentType = h.DocumentType,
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
public sealed class InMemoryMetadataStore(TimeProvider? clock = null) : IMetadataStore
{
    private readonly ConcurrentDictionary<string, MetadataEntry> items = new();
    private readonly TimeProvider clock = clock ?? TimeProvider.System;

    /// <inheritdoc />
    public Task<string> AppendAsync(string documentId, IReadOnlyDictionary<string, string> values, string createdBy, CancellationToken ct = default)
    {
        var entry = new MetadataEntry
        {
            Id = IdGenerator.NewId(),
            DocumentId = documentId,
            Values = new Dictionary<string, string>(values, StringComparer.Ordinal),
            CreatedAt = clock.GetUtcNow(),
            CreatedBy = createdBy,
        };

        items[entry.Id] = entry;
        return Task.FromResult(entry.Id);
    }

    /// <inheritdoc />
    public Task<MetadataEntry?> GetAsync(string entryId, CancellationToken ct = default) =>
        Task.FromResult(items.TryGetValue(entryId, out var e) ? e : null);

    /// <inheritdoc />
    public Task<IReadOnlyList<MetadataEntry>> GetHistoryAsync(string documentId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MetadataEntry>>(
            items.Values.Where(e => e.DocumentId == documentId).OrderBy(e => e.Id, StringComparer.Ordinal).ToList());
}
