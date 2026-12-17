using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using global::Squidex.ClientLibrary;

namespace Docryx.DMS.Squidex;

/// <summary>Squidex content item of the <c>document-metadata</c> schema.</summary>
public sealed class MetadataContent : Content<MetadataData>;

/// <summary>Field data of the <c>document-metadata</c> schema (all fields invariant).</summary>
public sealed class MetadataData
{
    /// <summary>Docryx document id.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public string DocumentId { get; set; } = string.Empty;

    /// <summary>Metadata values (Squidex JSON field).</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public Dictionary<string, string> Values { get; set; } = [];

    /// <summary>Docryx user that appended the entry.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public string CreatedBy { get; set; } = string.Empty;
}

/// <summary>
/// Append-only <see cref="IMetadataStore"/> backed by a Squidex schema.
/// Only <c>CreateAsync</c> is ever used; updates and deletes are intentionally not exposed.
/// The schema should additionally deny update/delete for non-owner roles (see docs/squidex-setup.md).
/// </summary>
public sealed class SquidexMetadataStore : IMetadataStore
{
    private const int PageSize = 200;
    private readonly IContentsClient<MetadataContent, MetadataData> client;

    /// <summary>Creates the store with a client for the configured service account.</summary>
    public SquidexMetadataStore(IOptions<SquidexMetadataOptions> options)
    {
        var o = options.Value;
        var squidex = new SquidexClient(new SquidexOptions
        {
            Url = o.Url,
            AppName = o.AppName,
            ClientId = o.ServiceClientId,
            ClientSecret = o.ServiceClientSecret,
            IgnoreSelfSignedCertificates = o.IgnoreSelfSignedCertificates,
        });

        client = squidex.Contents<MetadataContent, MetadataData>(o.MetadataSchema);
    }

    /// <inheritdoc />
    public async Task<string> AppendAsync(string documentId, IReadOnlyDictionary<string, string> values, string createdBy, CancellationToken ct = default)
    {
        var data = new MetadataData
        {
            DocumentId = documentId,
            Values = new Dictionary<string, string>(values, StringComparer.Ordinal),
            CreatedBy = createdBy,
        };

        var created = await client.CreateAsync(data, new ContentCreateOptions { Publish = true }, ct: ct);
        return created.Id;
    }

    /// <inheritdoc />
    public async Task<MetadataEntry?> GetAsync(string entryId, CancellationToken ct = default)
    {
        try
        {
            return ToEntry(await client.GetAsync(entryId, ct: ct));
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
                OrderBy = "created asc",
                Skip = skip,
                Top = PageSize,
            }, ct: ct);

            result.AddRange(page.Items.Select(ToEntry));

            if (page.Items.Count < PageSize || result.Count >= page.Total)
            {
                return result;
            }
        }
    }

    private static MetadataEntry ToEntry(MetadataContent content) => new()
    {
        Id = content.Id,
        DocumentId = content.Data.DocumentId,
        Values = content.Data.Values,
        CreatedAt = content.Created,
        CreatedBy = content.Data.CreatedBy,
    };
}
