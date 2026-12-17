using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;
using MongoDB.Driver;

namespace Docryx.DMS.Mongo;

/// <summary>
/// MongoDB implementation of <see cref="IDocumentRepository"/>. Version numbers are
/// allocated with an atomic <c>$inc</c> on the header, so the series is strictly ascending
/// even with concurrent writers; the unique (documentId, number) index is a second guard.
/// </summary>
public sealed class MongoDocumentRepository(MongoContext context) : IDocumentRepository
{
    /// <inheritdoc />
    public Task InsertAsync(DocumentHeader header, CancellationToken ct = default) =>
        context.Documents.InsertOneAsync(header, cancellationToken: ct);

    /// <inheritdoc />
    public async Task<long> AllocateVersionAsync(string documentId, CancellationToken ct = default)
    {
        var updated = await context.Documents.FindOneAndUpdateAsync(
            Builders<DocumentHeader>.Filter.Eq(d => d.Id, documentId),
            Builders<DocumentHeader>.Update.Inc(d => d.LastVersion, 1),
            new FindOneAndUpdateOptions<DocumentHeader> { ReturnDocument = ReturnDocument.After },
            ct);

        return updated?.LastVersion ?? throw new DocumentNotFoundException(documentId);
    }

    /// <inheritdoc />
    public Task AppendVersionAsync(DocumentVersion version, CancellationToken ct = default) =>
        context.Versions.InsertOneAsync(version, cancellationToken: ct);

    /// <inheritdoc />
    public Task MoveCurrentAsync(DocumentVersion version, CancellationToken ct = default)
    {
        var filter = Builders<DocumentHeader>.Filter.And(
            Builders<DocumentHeader>.Filter.Eq(d => d.Id, version.DocumentId),
            Builders<DocumentHeader>.Filter.Lt(d => d.CurrentVersion, version.Number));

        var update = Builders<DocumentHeader>.Update
            .Set(d => d.CurrentVersion, version.Number)
            .Set(d => d.CurrentContentId, version.ContentId)
            .Set(d => d.CurrentMetadataId, version.MetadataId)
            .Set(d => d.Title, version.Title)
            .Set(d => d.DocumentType, version.DocumentType)
            .Set(d => d.IsDeleted, version.IsDeleted)
            .Set(d => d.ModifiedAt, version.CreatedAt)
            .Set(d => d.ModifiedBy, version.CreatedBy);

        return context.Documents.UpdateOneAsync(filter, update, cancellationToken: ct);
    }

    /// <inheritdoc />
    public async Task<DocumentHeader?> GetAsync(string documentId, CancellationToken ct = default) =>
        await context.Documents.Find(d => d.Id == documentId).FirstOrDefaultAsync(ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<DocumentHeader>> ListAsync(bool includeDeleted = false, int skip = 0, int take = 100, CancellationToken ct = default) =>
        await context.Documents.Find(includeDeleted
                ? Builders<DocumentHeader>.Filter.Empty
                : Builders<DocumentHeader>.Filter.Ne(d => d.IsDeleted, true))
            .SortByDescending(d => d.ModifiedAt)
            .Skip(skip)
            .Limit(take)
            .ToListAsync(ct);

    /// <inheritdoc />
    public async Task<DocumentVersion?> GetVersionAsync(string documentId, long number, CancellationToken ct = default) =>
        await context.Versions.Find(v => v.DocumentId == documentId && v.Number == number).FirstOrDefaultAsync(ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<DocumentVersion>> GetVersionsAsync(string documentId, CancellationToken ct = default) =>
        await context.Versions.Find(v => v.DocumentId == documentId).SortBy(v => v.Number).ToListAsync(ct);
}
