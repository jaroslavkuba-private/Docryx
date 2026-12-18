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
    public Task<IReadOnlyList<DocumentHeader>> ListAsync(DocumentQuery query, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<DocumentHeader>>(headers.Values
            .Where(h => query.IncludeDeleted || !h.IsDeleted)
            .Where(h => query.FolderId is null || (h.FolderId ?? string.Empty) == query.FolderId)
            .Where(h => SearchFolding.Matches(h.Title, h.Keywords, query.Search))
            .OrderByDescending(h => h.ModifiedAt).Skip(query.Skip).Take(query.Take).ToList());

    /// <inheritdoc />
    public Task<string?> FindByNumberAsync(string documentNumber, CancellationToken ct = default) =>
        Task.FromResult(headers.Values.FirstOrDefault(h => h.DocumentNumber == documentNumber)?.Id);

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> GetKeywordsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<string>>(headers.Values.Where(h => !h.IsDeleted).SelectMany(h => h.Keywords)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList());

    /// <inheritdoc />
    public Task<long> CountInFolderAsync(string folderId, CancellationToken ct = default) =>
        Task.FromResult((long)headers.Values.Count(h => h.FolderId == folderId));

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
        FolderId = current is null ? h.FolderId : current.FolderId,
        Keywords = current?.Keywords ?? h.Keywords,
        DocumentNumber = current is null ? h.DocumentNumber : current.DocumentNumber,
        NumberSeries = current is null ? h.NumberSeries : current.NumberSeries,
        Access = current?.Access ?? h.Access,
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
    private readonly ConcurrentDictionary<(string Bucket, string Id), byte[]> bytes = new();
    private readonly ConcurrentDictionary<(string Table, string Id), MongoDB.Bson.BsonValue> rows = new();
    private readonly ConcurrentDictionary<string, ContentInfo> infos = new();

    /// <inheritdoc />
    public async Task<(string Storage, string? Location)> UploadAsync(
        string contentId, string fileName, string mediaType, string? table, Stream data, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await data.CopyToAsync(buffer, ct);
        var all = buffer.ToArray();

        // Decided the way the Mongo store decides, so tests cover it.
        if (table is not null && ContentRows.IsText(mediaType, fileName) && all.Length <= ContentRows.MaxBytes &&
            ContentRows.Encode(all, mediaType) is { } value)
        {
            if (!rows.TryAdd((table, contentId), value))
            {
                throw new InvalidOperationException($"Content '{contentId}' already exists.");
            }

            return (ContentRows.TableStorage, table);
        }

        if (!bytes.TryAdd((table ?? string.Empty, contentId), all))
        {
            throw new InvalidOperationException($"Content '{contentId}' already exists.");
        }

        return (ContentRows.GridFsStorage, table);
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
    public Task<Stream?> OpenReadAsync(ContentInfo info, CancellationToken ct = default) =>
        Task.FromResult<Stream?>(info.Storage == ContentRows.TableStorage
            ? rows.TryGetValue((info.Location!, info.Id), out var row) ? new MemoryStream(ContentRows.Decode(row), writable: false) : null
            : bytes.TryGetValue((info.Location ?? string.Empty, info.Id), out var data) ? new MemoryStream(data, writable: false) : null);

    /// <summary>Whether the GridFS bucket <paramref name="bucket"/> (null = default) holds the content (tests only).</summary>
    internal bool InBucket(string? bucket, string contentId) => bytes.ContainsKey((bucket ?? string.Empty, contentId));

    /// <summary>The <c>Content</c> value of a table row, or null (tests only).</summary>
    internal MongoDB.Bson.BsonValue? Row(string table, string contentId) => rows.GetValueOrDefault((table, contentId));

    /// <summary>Number of stored contents, in the bucket and in table rows (for tests).</summary>
    internal int BlobCount => bytes.Count + rows.Count;
}

/// <summary>Process-local append-only <see cref="IMetadataStore"/>.</summary>
public sealed class InMemoryMetadataStore : IMetadataStore
{
    private readonly ConcurrentDictionary<string, (string Dictionary, MetadataEntry Entry)> items = new();

    /// <inheritdoc />
    public Task<string> AppendAsync(string dictionary, MetadataEntry entry, CancellationToken ct = default)
    {
        var id = string.IsNullOrEmpty(entry.Id) ? IdGenerator.NewId() : entry.Id;
        if (!items.TryAdd(id, (dictionary, Copy(entry, id))))
        {
            throw new InvalidOperationException($"Metadata entry '{id}' already exists.");
        }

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
        FolderId = e.FolderId,
        Keywords = e.Keywords.ToList(),
        DocumentNumber = e.DocumentNumber,
        NumberSeries = e.NumberSeries,
        Access = e.Access.ToList(),
        CreatedAt = e.CreatedAt,
        CreatedBy = e.CreatedBy,
        ModifiedAt = e.ModifiedAt,
        ModifiedBy = e.ModifiedBy,
        DeletedAt = e.DeletedAt,
        DeletedBy = e.DeletedBy,
        Hash = e.Hash,
    };
}

/// <summary>Process-local <see cref="IFolderStore"/>.</summary>
public sealed class InMemoryFolderStore : IFolderStore
{
    private readonly ConcurrentDictionary<string, Folder> items = new();

    /// <inheritdoc />
    public Task<IReadOnlyList<Folder>> ListAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Folder>>(items.Values.ToList());

    /// <inheritdoc />
    public Task<Folder> CreateAsync(string name, string? parentId, int sortOrder, CancellationToken ct = default)
    {
        var folder = new Folder { Id = IdGenerator.NewId(), Name = name, ParentId = parentId, SortOrder = sortOrder };
        items[folder.Id] = folder;
        return Task.FromResult(folder);
    }

    /// <inheritdoc />
    public Task RenameAsync(string folderId, string name, CancellationToken ct = default)
    {
        var f = items[folderId];
        items[folderId] = new Folder { Id = f.Id, Name = name, ParentId = f.ParentId, SortOrder = f.SortOrder };
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DeleteAsync(string folderId, CancellationToken ct = default)
    {
        items.TryRemove(folderId, out _);
        return Task.CompletedTask;
    }
}

/// <summary>Process-local <see cref="INumberSeriesStore"/>, optionally pre-filled.</summary>
public sealed class InMemoryNumberSeriesStore(IEnumerable<NumberSeries>? initial = null) : INumberSeriesStore
{
    private readonly ConcurrentDictionary<string, NumberSeries> items =
        new((initial ?? []).Select(s => KeyValuePair.Create(s.Id.Length > 0 ? s.Id : s.Code, WithId(s, s.Id.Length > 0 ? s.Id : s.Code))));

    /// <inheritdoc />
    public Task<IReadOnlyList<NumberSeries>> ListAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<NumberSeries>>(items.Values.OrderBy(s => s.SortOrder).ThenBy(s => s.Code, StringComparer.Ordinal).ToList());

    /// <inheritdoc />
    public Task<NumberSeries> CreateAsync(NumberSeries series, CancellationToken ct = default)
    {
        var created = WithId(series, IdGenerator.NewId());
        items[created.Id] = created;
        return Task.FromResult(created);
    }

    /// <inheritdoc />
    public Task UpdateAsync(NumberSeries series, CancellationToken ct = default)
    {
        if (!items.ContainsKey(series.Id))
        {
            throw new InvalidOperationException($"Number series '{series.Id}' does not exist.");
        }

        items[series.Id] = series;
        return Task.CompletedTask;
    }

    internal static NumberSeries WithId(NumberSeries s, string id) => new()
    {
        Id = id,
        Code = s.Code,
        Name = s.Name,
        Format = s.Format,
        Reset = s.Reset,
        StartNumber = s.StartNumber,
        DocumentTypes = s.DocumentTypes,
        IsDefault = s.IsDefault,
        IsActive = s.IsActive,
        SortOrder = s.SortOrder,
    };
}

/// <summary>Process-local <see cref="INumberCounterStore"/>.</summary>
public sealed class InMemoryNumberCounterStore : INumberCounterStore
{
    private readonly Dictionary<(string Series, string Period), long> counters = [];
    private readonly Lock gate = new();

    /// <inheritdoc />
    public Task<long> NextAsync(string series, string period, long startNumber, CancellationToken ct = default)
    {
        lock (gate)
        {
            var last = counters.GetValueOrDefault((series, period));
            var next = Math.Max(last, startNumber - 1) + 1;
            counters[(series, period)] = next;
            return Task.FromResult(next);
        }
    }

    /// <inheritdoc />
    public Task<long?> GetLastAsync(string series, string period, CancellationToken ct = default)
    {
        lock (gate)
        {
            return Task.FromResult(counters.TryGetValue((series, period), out var last) ? (long?)last : null);
        }
    }
}
