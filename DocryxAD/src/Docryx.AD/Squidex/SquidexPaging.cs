using Squidex.ClientLibrary;

namespace Docryx.AD.Squidex;

/// <summary>
/// Reads all content of a schema page by page. Squidex returns at most 200 items per request
/// (whatever <c>$top</c> asks for), so a list is complete only after reading until
/// <see cref="ContentsResult{TEntity, TData}.Total"/> items arrived.
/// </summary>
public static class SquidexPaging
{
    /// <summary>Items per request (the Squidex maximum by default).</summary>
    public const int PageSize = 200;

    /// <summary>
    /// All items matching <paramref name="query"/> (its <c>Skip</c> and <c>Top</c> are ignored).
    /// The order ends with the id, so paging is stable.
    /// </summary>
    public static async Task<List<TEntity>> GetAllAsync<TEntity, TData>(
        this IContentsClient<TEntity, TData> client, ContentQuery query, QueryContext? context = null, CancellationToken ct = default)
        where TEntity : Content<TData>
        where TData : class, new()
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(query);
        var order = string.IsNullOrWhiteSpace(query.OrderBy) ? "id asc"
            : query.OrderBy.Split(',').Any(p => p.Trim().StartsWith("id ", StringComparison.Ordinal)) ? query.OrderBy
            : query.OrderBy + ", id asc";
        var result = new List<TEntity>();
        while (true)
        {
            var page = await client.GetAsync(new ContentQuery
            {
                Filter = query.Filter,
                Search = query.Search,
                OrderBy = order,
                Skip = result.Count,
                Top = PageSize,
            }, context, ct);

            result.AddRange(page.Items);
            if (page.Items.Count == 0 || result.Count >= page.Total)
            {
                return result;
            }
        }
    }
}
