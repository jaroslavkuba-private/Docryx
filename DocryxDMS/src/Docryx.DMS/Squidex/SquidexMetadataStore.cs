using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using global::Squidex.ClientLibrary;

namespace Docryx.DMS.Squidex;

/// <summary>Squidex content item of the <c>document-metadata</c> schema.</summary>
public sealed class MetadataContent : Content<MetadataData>;

/// <summary>
/// Field data of the <c>document-metadata</c> schema. All fields are invariant (language-neutral);
/// see DocryxDMS/squidex/document-metadata.schema.json.
/// </summary>
public sealed class MetadataData
{
#pragma warning disable CS1591 // Field-by-field mirror of the schema; documented in MetadataEntry.
    [JsonConverter(typeof(InvariantConverter))] public string DocumentId { get; set; } = string.Empty;
    [JsonConverter(typeof(InvariantConverter))] public double VersionNumber { get; set; }
    [JsonConverter(typeof(InvariantConverter))] public string Action { get; set; } = string.Empty;
    [JsonConverter(typeof(InvariantConverter))] public DateTimeOffset OccurredAt { get; set; }
    [JsonConverter(typeof(InvariantConverter))] public string ActorId { get; set; } = string.Empty;
    [JsonConverter(typeof(InvariantConverter))] public string ActorName { get; set; } = string.Empty;
    [JsonConverter(typeof(InvariantConverter))] public string? Reason { get; set; }
    [JsonConverter(typeof(InvariantConverter))] public List<string> ChangedFields { get; set; } = [];
    [JsonConverter(typeof(InvariantConverter))] public string Title { get; set; } = string.Empty;
    [JsonConverter(typeof(InvariantConverter))] public string DocumentType { get; set; } = string.Empty;
    [JsonConverter(typeof(InvariantConverter))] public string ContentId { get; set; } = string.Empty;
    [JsonConverter(typeof(InvariantConverter))] public string ContentFileName { get; set; } = string.Empty;
    [JsonConverter(typeof(InvariantConverter))] public string ContentMediaType { get; set; } = string.Empty;
    [JsonConverter(typeof(InvariantConverter))] public double ContentLength { get; set; }
    [JsonConverter(typeof(InvariantConverter))] public string ContentSha256 { get; set; } = string.Empty;
    [JsonConverter(typeof(InvariantConverter))] public Dictionary<string, string> Values { get; set; } = [];
    [JsonConverter(typeof(InvariantConverter))] public bool IsDeleted { get; set; }
    [JsonConverter(typeof(InvariantConverter))] public DateTimeOffset? CreatedAt { get; set; }
    [JsonConverter(typeof(InvariantConverter))] public string? CreatedBy { get; set; }
    [JsonConverter(typeof(InvariantConverter))] public DateTimeOffset? ModifiedAt { get; set; }
    [JsonConverter(typeof(InvariantConverter))] public string? ModifiedBy { get; set; }
    [JsonConverter(typeof(InvariantConverter))] public DateTimeOffset? DeletedAt { get; set; }
    [JsonConverter(typeof(InvariantConverter))] public string? DeletedBy { get; set; }
    [JsonConverter(typeof(InvariantConverter))] public string Hash { get; set; } = string.Empty;
#pragma warning restore CS1591
}

/// <summary>
/// Append-only <see cref="IMetadataStore"/> backed by a Squidex schema.
/// Only <c>CreateAsync</c> is ever used; updates and deletes are intentionally not exposed.
/// The service role should additionally be denied update/delete (see docs/squidex-setup.md in the repository root),
/// and any change made outside Docryx is detected by the entry hash.
/// </summary>
public sealed class SquidexMetadataStore(SquidexClientFactory factory, IOptions<SquidexMetadataOptions> options) : IMetadataStore
{
    private const int PageSize = 200;

    // Entries are created published; drafts are read too so that an entry is never "lost"
    // because of its Squidex status (its integrity is guarded by the hash, not by publishing).
    private static readonly QueryContext ReadContext = QueryContext.Default.Unpublished();
    private readonly IContentsClient<MetadataContent, MetadataData> client =
        factory.Client.Contents<MetadataContent, MetadataData>(options.Value.MetadataSchema);

    /// <inheritdoc />
    public async Task<string> AppendAsync(MetadataEntry entry, CancellationToken ct = default)
    {
        var created = await client.CreateAsync(ToData(entry), new ContentCreateOptions { Publish = true }, ct: ct);
        return created.Id;
    }

    /// <inheritdoc />
    public async Task<MetadataEntry?> GetAsync(string entryId, CancellationToken ct = default)
    {
        try
        {
            return ToEntry(await client.GetAsync(entryId, ReadContext, ct));
        }
        catch (SquidexException ex) when (ex.StatusCode == 404)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MetadataEntry>> GetHistoryAsync(string documentId, CancellationToken ct = default)
    {
        var result = new List<MetadataEntry>();
        var escaped = documentId.Replace("'", "''", StringComparison.Ordinal);

        for (var skip = 0; ; skip += PageSize)
        {
            var page = await client.GetAsync(new ContentQuery
            {
                Filter = $"data/documentId/iv eq '{escaped}'",
                OrderBy = "data/versionNumber/iv asc",
                Skip = skip,
                Top = PageSize,
            }, ReadContext, ct);

            result.AddRange(page.Items.Select(ToEntry));

            if (page.Items.Count < PageSize || result.Count >= page.Total)
            {
                return result;
            }
        }
    }

    internal static MetadataData ToData(MetadataEntry e) => new()
    {
        DocumentId = e.DocumentId,
        VersionNumber = e.VersionNumber,
        Action = e.Action.ToString(),
        OccurredAt = e.OccurredAt,
        ActorId = e.ActorId,
        ActorName = e.ActorName,
        Reason = e.Reason,
        ChangedFields = e.ChangedFields.ToList(),
        Title = e.Title,
        DocumentType = e.DocumentType,
        ContentId = e.Content.ContentId,
        ContentFileName = e.Content.FileName,
        ContentMediaType = e.Content.MediaType,
        ContentLength = e.Content.Length,
        ContentSha256 = e.Content.Sha256,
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

    internal static MetadataEntry ToEntry(MetadataContent content)
    {
        var d = content.Data;
        return new MetadataEntry
        {
            Id = content.Id,
            DocumentId = d.DocumentId,
            VersionNumber = (long)d.VersionNumber,
            Action = Enum.Parse<DocumentAction>(d.Action),
            OccurredAt = d.OccurredAt,
            ActorId = d.ActorId,
            ActorName = d.ActorName,
            Reason = d.Reason,
            ChangedFields = d.ChangedFields ?? [],
            Title = d.Title,
            DocumentType = d.DocumentType,
            Content = new ContentRef(d.ContentId, d.ContentFileName, d.ContentMediaType, (long)d.ContentLength, d.ContentSha256),
            Values = d.Values ?? [],
            IsDeleted = d.IsDeleted,
            CreatedAt = d.CreatedAt ?? d.OccurredAt,
            CreatedBy = d.CreatedBy ?? d.ActorName,
            ModifiedAt = d.ModifiedAt ?? d.OccurredAt,
            ModifiedBy = d.ModifiedBy ?? d.ActorName,
            DeletedAt = d.DeletedAt,
            DeletedBy = d.DeletedBy,
            Hash = d.Hash,
        };
    }
}
