using Docryx.AD.Squidex;
using Docryx.DMS.Settings;
using Newtonsoft.Json.Linq;
using global::Squidex.ClientLibrary;

namespace Docryx.DMS.Squidex;

/// <summary>
/// Configuration parameters in the Squidex schema <c>settings</c> (fields <c>path</c>, localized
/// <c>name</c>, <c>type</c>, <c>value</c> and <c>user</c>). Entries are created and patched.
/// </summary>
public sealed class SquidexSettingsStore(SquidexClientFactory factory) : ISettingsStore
{
    /// <summary>Name of the schema.</summary>
    public const string Schema = "settings";

    /// <inheritdoc />
    public async Task<IReadOnlyList<Setting>> ListAsync(CancellationToken ct = default)
    {
        try
        {
            var items = await factory.Client.DynamicContents(Schema).GetAllAsync(
                new ContentQuery { OrderBy = "data/path/iv asc" }, QueryContext.Default.Unpublished(), ct);
            return items.Select(ToSetting).Where(s => !string.IsNullOrWhiteSpace(s.Path)).ToList();
        }
        catch (SquidexException ex) when (ex.StatusCode == 404)
        {
            return []; // schema not imported yet: defaults apply
        }
    }

    /// <inheritdoc />
    public async Task<Setting> SaveAsync(Setting setting, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(setting);
        var data = ToData(setting);
        var client = factory.Client.DynamicContents(Schema);
        var saved = setting.Id is null
            ? await client.CreateAsync(data, new ContentCreateOptions { Publish = true }, ct: ct)
            : await client.PatchAsync(setting.Id, data, ct: ct);
        return ToSetting(saved);
    }

    internal static Setting ToSetting(DynamicContent content)
    {
        string? Text(string field) => content.Data.TryGetValue(field, out var f) && f is JObject o && o["iv"] is { Type: not JTokenType.Null } v ? v.ToString() : null;
        var name = content.Data.TryGetValue("name", out var n) && n is JObject names
            ? names.Properties().Where(p => p.Value.Type != JTokenType.Null).ToDictionary(p => p.Name, p => p.Value.ToString(), StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        return new Setting
        {
            Id = content.Id,
            Path = (Text("path") ?? string.Empty).Trim().Trim('/'),
            Name = name,
            Type = SettingValues.Parse(Text("type")),
            Value = Text("value"),
            User = string.IsNullOrWhiteSpace(Text("user")) ? null : Text("user")!.Trim(),
        };
    }

    internal static DynamicData ToData(Setting setting)
    {
        var name = new JObject();
        foreach (var (language, text) in setting.Name)
        {
            name[language] = text;
        }

        return new DynamicData
        {
            ["path"] = new JObject { ["iv"] = setting.Path },
            ["name"] = name,
            ["type"] = new JObject { ["iv"] = SettingValues.Code(setting.Type) },
            ["value"] = new JObject { ["iv"] = setting.Value is null ? JValue.CreateNull() : setting.Value },
            ["user"] = new JObject { ["iv"] = setting.User is null ? JValue.CreateNull() : setting.User },
        };
    }
}
