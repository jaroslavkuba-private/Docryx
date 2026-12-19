using Docryx.AD.Access;
using Newtonsoft.Json.Linq;

namespace Docryx.AD.Squidex;

/// <summary>
/// Squidex JSON form of document rights, as stored in the <c>access</c> field of the metadata schemas:
/// an array of <c>{ "kind": "user|role", "principal": "...", "level": "none|read|edit|delete" }</c>.
/// </summary>
public static class AccessEntryJson
{
    /// <summary>Writes rights as a JSON array.</summary>
    public static JArray ToJson(IEnumerable<AccessEntry> rights) =>
        new(rights.Select(a => new JObject
        {
            ["kind"] = a.Kind.ToString().ToLowerInvariant(),
            ["principal"] = a.Principal,
            ["level"] = a.Level.ToString().ToLowerInvariant(),
        }));

    /// <summary>Reads rights from a JSON array; anything else is an empty list.</summary>
    public static IReadOnlyList<AccessEntry> Parse(JToken? token) =>
        token is JArray array
            ? array.OfType<JObject>().Select(a => new AccessEntry(
                AccessEntries.ParseKind(a.Value<string>("kind")),
                a.Value<string>("principal") ?? string.Empty,
                AccessEntries.ParseLevel(a.Value<string>("level")))).ToList()
            : [];
}
