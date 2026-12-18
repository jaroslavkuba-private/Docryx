using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using global::Squidex.ClientLibrary;

namespace Docryx.DMS.Squidex;

/// <summary>Squidex content item of a reference schema (<c>document-types</c>, <c>metadata-fields</c>).</summary>
public sealed class ReferenceContent : Content<ReferenceData>;

/// <summary>
/// Field data of a reference schema. <c>code</c>, <c>sortOrder</c> and <c>isActive</c> are invariant;
/// <c>name</c> is a <b>localized</b> Squidex field, so it arrives as language → text and is
/// translated directly in the Squidex UI.
/// </summary>
public sealed class ReferenceData
{
    /// <summary>Language-neutral code.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public string Code { get; set; } = string.Empty;

    /// <summary>Localized name (language → text).</summary>
    public Dictionary<string, string> Name { get; set; } = [];

    /// <summary>Position in lists.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public int? SortOrder { get; set; }

    /// <summary>Whether the entry can be chosen for new data.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public bool? IsActive { get; set; }

    /// <summary>Document types only: schema name of the data dictionary.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public string? DataDictionary { get; set; }

    /// <summary>Document types only: schema name of the content structure.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public string? ContentStructure { get; set; }
}

/// <summary>
/// Reads the reference lists from Squidex schemas and caches them for
/// <see cref="SquidexMetadataOptions.ReferenceCacheDuration"/>.
/// </summary>
public sealed class SquidexReferenceDataProvider(
    SquidexClientFactory factory,
    IOptions<SquidexMetadataOptions> options,
    TimeProvider? clock = null) : IReferenceDataProvider
{
    private readonly SquidexMetadataOptions options = options.Value;
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly Dictionary<string, (DateTimeOffset LoadedAt, IReadOnlyList<ReferenceItem> Items)> cache = [];
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <inheritdoc />
    public Task<IReadOnlyList<ReferenceItem>> GetDocumentTypesAsync(CancellationToken ct = default) =>
        GetAsync(options.DocumentTypesSchema, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<ReferenceItem>> GetMetadataFieldsAsync(CancellationToken ct = default) =>
        GetAsync(options.MetadataFieldsSchema, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<ReferenceItem>> GetStructureFieldsAsync(CancellationToken ct = default) =>
        GetAsync(options.StructureFieldsSchema, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<ReferenceItem>> GetLookupListsAsync(CancellationToken ct = default) =>
        GetAsync(options.LookupListsSchema, ct);

    private async Task<IReadOnlyList<ReferenceItem>> GetAsync(string schema, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (cache.TryGetValue(schema, out var cached) && clock.GetUtcNow() - cached.LoadedAt < options.ReferenceCacheDuration)
            {
                return cached.Items;
            }

            // Reference lists are small; one page of 500 entries is plenty. Drafts are included
            // (X-Unpublished): whether an entry can be used is controlled by isActive, not by the
            // Squidex publishing status, so entries created as drafts still appear.
            var result = await factory.Client.Contents<ReferenceContent, ReferenceData>(schema)
                .GetAsync(new ContentQuery { OrderBy = "data/sortOrder/iv asc", Top = 500 }, QueryContext.Default.Unpublished(), ct);

            IReadOnlyList<ReferenceItem> items = result.Items.Select(ToItem).ToList();
            cache[schema] = (clock.GetUtcNow(), items);
            return items;
        }
        finally
        {
            gate.Release();
        }
    }

    internal static ReferenceItem ToItem(ReferenceContent content) => new()
    {
        Code = content.Data.Code,
        Name = new Dictionary<string, string>(content.Data.Name ?? [], StringComparer.OrdinalIgnoreCase),
        SortOrder = content.Data.SortOrder ?? 0,
        IsActive = content.Data.IsActive ?? true,
        DataDictionary = string.IsNullOrWhiteSpace(content.Data.DataDictionary) ? null : content.Data.DataDictionary.Trim(),
        ContentStructure = string.IsNullOrWhiteSpace(content.Data.ContentStructure) ? null : content.Data.ContentStructure.Trim(),
    };
}
