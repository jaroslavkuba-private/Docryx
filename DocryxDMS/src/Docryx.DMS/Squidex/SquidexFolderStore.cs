using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using global::Squidex.ClientLibrary;

namespace Docryx.DMS.Squidex;

/// <summary>Squidex content item of the <c>folders</c> schema.</summary>
public sealed class FolderContent : Content<FolderData>;

/// <summary>Field data of the <c>folders</c> schema (all invariant).</summary>
public sealed class FolderData
{
    /// <summary>Folder name.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public string Name { get; set; } = string.Empty;

    /// <summary>Id of the parent folder (Squidex content id), empty for top level.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public string? ParentId { get; set; }

    /// <summary>Position among siblings.</summary>
    [JsonConverter(typeof(InvariantConverter))]
    public int? SortOrder { get; set; }
}

/// <summary><see cref="IFolderStore"/> backed by the Squidex schema <c>folders</c>.</summary>
public sealed class SquidexFolderStore(SquidexClientFactory factory, IOptions<SquidexMetadataOptions> options) : IFolderStore
{
    private const int PageSize = 500;
    private static readonly QueryContext ReadContext = QueryContext.Default.Unpublished();

    private IContentsClient<FolderContent, FolderData> Client =>
        factory.Client.Contents<FolderContent, FolderData>(options.Value.FoldersSchema);

    /// <inheritdoc />
    public async Task<IReadOnlyList<Folder>> ListAsync(CancellationToken ct = default)
    {
        var result = new List<Folder>();
        for (var skip = 0; ; skip += PageSize)
        {
            var page = await Client.GetAsync(new ContentQuery { Skip = skip, Top = PageSize }, ReadContext, ct);
            result.AddRange(page.Items.Select(ToFolder));
            if (page.Items.Count < PageSize || result.Count >= page.Total)
            {
                return result;
            }
        }
    }

    /// <inheritdoc />
    public async Task<Folder> CreateAsync(string name, string? parentId, int sortOrder, CancellationToken ct = default)
    {
        var created = await Client.CreateAsync(
            new FolderData { Name = name, ParentId = parentId, SortOrder = sortOrder },
            new ContentCreateOptions { Publish = true },
            ct: ct);
        return ToFolder(created);
    }

    /// <inheritdoc />
    public async Task RenameAsync(string folderId, string name, CancellationToken ct = default)
    {
        var current = await Client.GetAsync(folderId, ReadContext, ct);
        current.Data.Name = name;
        await Client.UpdateAsync(folderId, current.Data, ct: ct);
    }

    /// <inheritdoc />
    public Task DeleteAsync(string folderId, CancellationToken ct = default) =>
        Client.DeleteAsync(folderId, ct: ct);

    internal static Folder ToFolder(FolderContent content) => new()
    {
        Id = content.Id,
        Name = content.Data.Name,
        ParentId = string.IsNullOrWhiteSpace(content.Data.ParentId) ? null : content.Data.ParentId,
        SortOrder = content.Data.SortOrder ?? 0,
    };
}
