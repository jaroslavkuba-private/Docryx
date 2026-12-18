using System.Globalization;
using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;
using Newtonsoft.Json.Linq;
using global::Squidex.ClientLibrary;

namespace Docryx.DMS.Squidex;

/// <summary>
/// Append-only <see cref="IMetadataStore"/> backed by Squidex: every data dictionary is a Squidex
/// schema that contains the base fields (see <see cref="MetadataBaseFields"/>) plus its own typed
/// fields. Values whose key is a field of the schema are written to that field; the generic
/// <c>document-metadata</c> schema keeps other values in its <c>values</c> JSON field.
/// Only <c>CreateAsync</c> is ever used; updates and deletes are intentionally not exposed.
/// The service role should additionally be denied update/delete (see docs/squidex-setup.md),
/// and any change made outside Docryx is detected by the entry hash.
/// </summary>
public sealed class SquidexMetadataStore(SquidexClientFactory factory, IDataDictionaryProvider dictionaries) : IMetadataStore
{
    private const int PageSize = 200;

    // Entries are created published; drafts are read too so that an entry is never "lost"
    // because of its Squidex status (its integrity is guarded by the hash, not by publishing).
    private static readonly QueryContext ReadContext = QueryContext.Default.Unpublished();

    /// <inheritdoc />
    public async Task<string> AppendAsync(string dictionary, MetadataEntry entry, CancellationToken ct = default)
    {
        var definition = await dictionaries.GetAsync(dictionary, ct);
        var created = await Client(dictionary).CreateAsync(ToData(entry, definition), new ContentCreateOptions { Publish = true, Id = string.IsNullOrEmpty(entry.Id) ? null : entry.Id }, ct: ct);
        return created.Id;
    }

    /// <inheritdoc />
    public async Task<MetadataEntry?> GetAsync(string dictionary, string entryId, CancellationToken ct = default)
    {
        var definition = await dictionaries.GetAsync(dictionary, ct);
        try
        {
            return ToEntry(await Client(dictionary).GetAsync(entryId, ReadContext, ct), definition);
        }
        catch (SquidexException ex) when (ex.StatusCode == 404)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MetadataEntry>> GetHistoryAsync(string dictionary, string documentId, CancellationToken ct = default)
    {
        var definition = await dictionaries.GetAsync(dictionary, ct);
        var client = Client(dictionary);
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

            result.AddRange(page.Items.Select(c => ToEntry(c, definition)));

            if (page.Items.Count < PageSize || result.Count >= page.Total)
            {
                return result;
            }
        }
    }

    private IContentsClient<DynamicContent, DynamicData> Client(string dictionary) => factory.Client.DynamicContents(dictionary);

    // --- mapping ------------------------------------------------------------------------

    internal static DynamicData ToData(MetadataEntry e, DataDictionary dictionary)
    {
        var data = new DynamicData();
        void Set(string name, JToken? value)
        {
            if (value is not null && value.Type != JTokenType.Null)
            {
                data[name] = new JObject { ["iv"] = value };
            }
        }

        Set("documentId", e.DocumentId);
        Set("versionNumber", e.VersionNumber);
        Set("action", e.Action.ToString());
        Set("occurredAt", FormatTime(e.OccurredAt));
        Set("actorId", e.ActorId);
        Set("actorName", e.ActorName);
        Set("reason", e.Reason);
        Set("changedFields", new JArray(e.ChangedFields));
        Set("title", e.Title);
        Set("documentType", e.DocumentType);
        Set("contentId", e.Content.ContentId);
        Set("contentFileName", e.Content.FileName);
        Set("contentMediaType", e.Content.MediaType);
        Set("contentLength", e.Content.Length);
        Set("contentSha256", e.Content.Sha256);
        Set("contentStorage", e.Content.Storage);
        Set("contentLocation", e.Content.Location);
        Set("isDeleted", e.IsDeleted);
        Set("folderId", e.FolderId);
        if (e.Keywords.Count > 0)
        {
            Set("tags", new JArray(e.Keywords));
        }

        Set("documentNumber", e.DocumentNumber);
        Set("numberSeries", e.NumberSeries);
        if (e.Access.Count > 0)
        {
            Set("access", new JArray(e.Access.Select(a => new JObject
            {
                ["kind"] = a.Kind.ToString().ToLowerInvariant(),
                ["principal"] = a.Principal,
                ["level"] = a.Level.ToString().ToLowerInvariant(),
            })));
        }

        Set("createdAt", FormatTime(e.CreatedAt));
        Set("createdBy", e.CreatedBy);
        Set("modifiedAt", FormatTime(e.ModifiedAt));
        Set("modifiedBy", e.ModifiedBy);
        Set("deletedAt", e.DeletedAt is { } deletedAt ? FormatTime(deletedAt) : null);
        Set("deletedBy", e.DeletedBy);
        Set("hash", e.Hash);

        var free = new JObject();
        foreach (var (key, value) in e.Values)
        {
            if (dictionary.Find(key) is { } field)
            {
                Set(key, ToToken(field.Type, value));
            }
            else
            {
                free[key] = value;
            }
        }

        if (free.Count > 0)
        {
            if (!dictionary.AllowsFreeValues)
            {
                throw new UnknownMetadataFieldException(((JProperty)free.First!).Name, dictionary.Name);
            }

            Set("values", free);
        }

        return data;
    }

    internal static MetadataEntry ToEntry(DynamicContent content, DataDictionary dictionary)
    {
        var d = content.Data;
        JToken? Get(string name) => d.TryGetValue(name, out var field) && field is JObject o && o["iv"] is { Type: not JTokenType.Null } v ? v : null;
        string Str(string name) => Get(name)?.Value<string>() ?? string.Empty;
        string? OptStr(string name) => Get(name)?.Value<string>();

        var occurredAt = ReadTime(Get("occurredAt")) ?? default;
        var actorName = Str("actorName");

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Get("values") is JObject free)
        {
            foreach (var p in free.Properties())
            {
                values[p.Name] = p.Value.Type == JTokenType.String ? p.Value.Value<string>()! : p.Value.ToString(Newtonsoft.Json.Formatting.None);
            }
        }

        foreach (var field in dictionary.Fields)
        {
            if (Get(field.Code) is { } token && FromToken(field.Type, token) is { } value)
            {
                values[field.Code] = value;
            }
        }

        return new MetadataEntry
        {
            Id = content.Id,
            DocumentId = Str("documentId"),
            VersionNumber = Get("versionNumber")?.Value<long>() ?? 0,
            Action = Enum.Parse<DocumentAction>(Str("action")),
            OccurredAt = occurredAt,
            ActorId = Str("actorId"),
            ActorName = actorName,
            Reason = OptStr("reason"),
            ChangedFields = Get("changedFields") is JArray changed ? changed.Values<string>().OfType<string>().ToList() : [],
            Title = Str("title"),
            DocumentType = Str("documentType"),
            Content = new ContentRef(Str("contentId"), Str("contentFileName"), Str("contentMediaType"),
                Get("contentLength")?.Value<long>() ?? 0, Str("contentSha256"),
                string.IsNullOrEmpty(OptStr("contentStorage")) ? null : OptStr("contentStorage"),
                string.IsNullOrEmpty(OptStr("contentLocation")) ? null : OptStr("contentLocation")),
            Values = values,
            IsDeleted = Get("isDeleted")?.Value<bool>() ?? false,
            FolderId = string.IsNullOrEmpty(OptStr("folderId")) ? null : OptStr("folderId"),
            Keywords = Get("tags") is JArray tags ? tags.Values<string>().OfType<string>().ToList() : [],
            DocumentNumber = string.IsNullOrEmpty(OptStr("documentNumber")) ? null : OptStr("documentNumber"),
            NumberSeries = string.IsNullOrEmpty(OptStr("numberSeries")) ? null : OptStr("numberSeries"),
            Access = Get("access") is JArray access
                ? access.OfType<JObject>().Select(a => new global::Docryx.AD.Access.AccessEntry(
                    Enum.Parse<global::Docryx.AD.Access.PrincipalKind>(a.Value<string>("kind") ?? "user", ignoreCase: true),
                    a.Value<string>("principal") ?? string.Empty,
                    global::Docryx.AD.Squidex.SquidexAccessPolicyProvider.ParseLevel(a.Value<string>("level")))).ToList()
                : [],
            // Entries written before the base audit fields existed fall back to the entry's own facts.
            CreatedAt = ReadTime(Get("createdAt")) ?? occurredAt,
            CreatedBy = OptStr("createdBy") ?? actorName,
            ModifiedAt = ReadTime(Get("modifiedAt")) ?? occurredAt,
            ModifiedBy = OptStr("modifiedBy") ?? actorName,
            DeletedAt = ReadTime(Get("deletedAt")),
            DeletedBy = OptStr("deletedBy"),
            Hash = Str("hash"),
        };
    }

    private static string FormatTime(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static DateTimeOffset? ReadTime(JToken? token) => token switch
    {
        null => null,
        { Type: JTokenType.Date } => token.Value<DateTime>() is var dt
            ? new DateTimeOffset(dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime())
            : null,
        _ => DateTimeOffset.Parse(token.Value<string>()!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal),
    };

    private static JToken ToToken(MetadataFieldType type, string value) => type switch
    {
        MetadataFieldType.Number => decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture),
        MetadataFieldType.Date => value + "T00:00:00Z",
        MetadataFieldType.Boolean => bool.Parse(value),
        _ => value,
    };

    private static string? FromToken(MetadataFieldType type, JToken token) => type switch
    {
        MetadataFieldType.Number => MetadataValues.FormatNumber(token.Value<decimal>()),
        MetadataFieldType.Date => ReadTime(token) is { } time ? MetadataValues.FormatDate(DateOnly.FromDateTime(time.UtcDateTime)) : null,
        MetadataFieldType.Boolean => token.Value<bool>() ? "true" : "false",
        _ => token.Value<string>(),
    };
}
