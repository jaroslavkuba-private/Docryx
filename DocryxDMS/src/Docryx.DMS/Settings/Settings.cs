using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Docryx.DMS.Settings;

/// <summary>Type of a configuration parameter.</summary>
public enum SettingType
{
    /// <summary>A node of the tree that only names the parameters below it; it has no value.</summary>
    Group,

    /// <summary>Whole number, e.g. <c>200</c>.</summary>
    Integer,

    /// <summary>Number with a decimal point, e.g. <c>12.5</c>.</summary>
    Decimal,

    /// <summary>Date, stored as <c>yyyy-MM-dd</c>.</summary>
    Date,

    /// <summary>Time of day, stored as <c>HH:mm</c> or <c>HH:mm:ss</c>.</summary>
    Time,

    /// <summary>Any text.</summary>
    Text,

    /// <summary>Yes/no, stored as <c>true</c>/<c>false</c>.</summary>
    Boolean,

    /// <summary>A list of values (or any other structure) as JSON, e.g. <c>["a", "b"]</c>.</summary>
    Json,
}

/// <summary>
/// One configuration parameter (Squidex schema <c>settings</c>). Parameters form a tree by their
/// <see cref="Path"/> (parts separated by <c>/</c>). A parameter without <see cref="User"/> applies to
/// the whole application; one with a user overrides it for that user only (e.g. window positions).
/// </summary>
public sealed record Setting
{
    /// <summary>Id of the entry (Squidex content id); null for a new one.</summary>
    public string? Id { get; init; }

    /// <summary>Place in the tree, e.g. <c>lookups/pageSize</c>.</summary>
    public required string Path { get; init; }

    /// <summary>Localized name: language → text.</summary>
    public IReadOnlyDictionary<string, string> Name { get; init; } = new Dictionary<string, string>();

    /// <summary>Type of the value.</summary>
    public SettingType Type { get; init; } = SettingType.Text;

    /// <summary>Value in canonical text form (see <see cref="SettingValues.Normalize"/>); null for a group or an empty value.</summary>
    public string? Value { get; init; }

    /// <summary>User the value applies to (Docryx user id), or null for the whole application.</summary>
    public string? User { get; init; }

    /// <summary>Path of the parent node, or null at the top of the tree.</summary>
    public string? Parent => Path.LastIndexOf('/') is var i and > 0 ? Path[..i] : null;

    /// <summary>Name in the current UI culture (falls back to the last part of the path).</summary>
    public string DisplayName => Localization.Resolve(Name, CultureInfo.CurrentUICulture, null) ?? Path[(Path.LastIndexOf('/') + 1)..];
}

/// <summary>Well-known parameters.</summary>
public static class SettingPaths
{
    /// <summary>Rows loaded at once by the lookup window (integer).</summary>
    public const string LookupPageSize = "lookups/pageSize";

    /// <summary>Group of window sizes and positions, saved per user (<c>windows/&lt;window&gt;</c>, JSON).</summary>
    public const string Windows = "windows";

    /// <summary>Path of the size and position of a window.</summary>
    public static string Window(string name) => $"{Windows}/{name}";
}

/// <summary>Parses and formats values of configuration parameters.</summary>
public static class SettingValues
{
    /// <summary>Code of a type as stored in Squidex (e.g. <c>integer</c>).</summary>
    public static string Code(SettingType type) => type.ToString().ToLowerInvariant();

    /// <summary>Type from its code; unknown codes are text.</summary>
    public static SettingType Parse(string? code) =>
        Enum.TryParse<SettingType>(code, ignoreCase: true, out var type) && Enum.IsDefined(type) ? type : SettingType.Text;

    /// <summary>
    /// Canonical text of <paramref name="value"/> for <paramref name="type"/>: integers and decimals
    /// invariant (a decimal comma is accepted), dates <c>yyyy-MM-dd</c> (also <c>d.M.yyyy</c>), times
    /// <c>HH:mm</c> or <c>HH:mm:ss</c>, booleans <c>true</c>/<c>false</c> (also ano/ne, 1/0), JSON compact.
    /// Empty values and groups give null.
    /// </summary>
    /// <exception cref="SettingValueException">The value does not match the type.</exception>
    public static string? Normalize(SettingType type, string path, string? value)
    {
        var text = value?.Trim();
        if (type == SettingType.Group || string.IsNullOrEmpty(text))
        {
            return null;
        }

        var invariant = CultureInfo.InvariantCulture;
        switch (type)
        {
            case SettingType.Integer when long.TryParse(text.Replace(" ", string.Empty, StringComparison.Ordinal), NumberStyles.AllowLeadingSign, invariant, out var n):
                return n.ToString(invariant);
            case SettingType.Decimal when decimal.TryParse(text.Replace(" ", string.Empty, StringComparison.Ordinal).Replace(',', '.'), NumberStyles.Number, invariant, out var d):
                return d.ToString(invariant);
            case SettingType.Date when DateOnly.TryParseExact(text, ["yyyy-MM-dd", "d.M.yyyy", "d. M. yyyy"], invariant, DateTimeStyles.None, out var date):
                return date.ToString("yyyy-MM-dd", invariant);
            case SettingType.Time when TimeOnly.TryParseExact(text, ["H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss"], invariant, DateTimeStyles.None, out var time):
                return time.ToString(time.Second == 0 ? "HH:mm" : "HH:mm:ss", invariant);
            case SettingType.Boolean:
                return text.ToLowerInvariant() switch
                {
                    "true" or "ano" or "yes" or "1" => "true",
                    "false" or "ne" or "no" or "0" => "false",
                    _ => throw new SettingValueException(path, type, text),
                };
            case SettingType.Json:
                try
                {
                    return JsonNode.Parse(text)?.ToJsonString() ?? throw new SettingValueException(path, type, text);
                }
                catch (JsonException)
                {
                    throw new SettingValueException(path, type, text);
                }

            case SettingType.Text:
                return value;
            default:
                throw new SettingValueException(path, type, text);
        }
    }
}

/// <summary>Raised when the value of a parameter does not match its type.</summary>
public sealed class SettingValueException(string path, SettingType type, string? value)
    : InvalidOperationException($"Setting '{path}': '{value}' is not a valid {SettingValues.Code(type)} value.")
{
    /// <summary>Path of the parameter.</summary>
    public string Path { get; } = path;

    /// <summary>Its type.</summary>
    public SettingType Type { get; } = type;

    /// <summary>The offending value.</summary>
    public string? Value { get; } = value;
}

/// <summary>Reads and writes configuration parameters.</summary>
public interface ISettingsStore
{
    /// <summary>All parameters, global and of every user.</summary>
    Task<IReadOnlyList<Setting>> ListAsync(CancellationToken ct = default);

    /// <summary>Creates (<see cref="Setting.Id"/> null) or replaces a parameter. Returns the saved one.</summary>
    Task<Setting> SaveAsync(Setting setting, CancellationToken ct = default);
}

/// <summary>
/// The parameters that apply to one user: the global ones, each overridden by the user's own entry
/// with the same path. Values that do not match their type fall back to the default.
/// </summary>
public sealed class SettingsView
{
    private readonly Dictionary<string, Setting> byPath;

    /// <summary>Creates the view of <paramref name="user"/> (null = global values only).</summary>
    public SettingsView(IEnumerable<Setting> all, string? user)
    {
        ArgumentNullException.ThrowIfNull(all);
        User = user;
        byPath = new Dictionary<string, Setting>(StringComparer.OrdinalIgnoreCase);
        var list = all.ToList();
        foreach (var setting in list.Where(s => string.IsNullOrWhiteSpace(s.User)))
        {
            byPath[setting.Path] = setting;
        }

        foreach (var setting in list.Where(s => user is not null && string.Equals(s.User, user, StringComparison.OrdinalIgnoreCase)))
        {
            byPath[setting.Path] = setting;
        }
    }

    /// <summary>The user, or null.</summary>
    public string? User { get; }

    /// <summary>All parameters that apply, sorted by path (the tree in order).</summary>
    public IReadOnlyList<Setting> All => byPath.Values.OrderBy(s => s.Path, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The parameter at <paramref name="path"/>, or null.</summary>
    public Setting? Get(string path) => byPath.GetValueOrDefault(path);

    /// <summary>Parameters directly below <paramref name="path"/> (null = top of the tree).</summary>
    public IReadOnlyList<Setting> Children(string? path) =>
        All.Where(s => string.Equals(s.Parent, path, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Text value, or <paramref name="fallback"/>.</summary>
    public string? GetText(string path, string? fallback = null) => Get(path)?.Value ?? fallback;

    /// <summary>Whole number, or <paramref name="fallback"/>.</summary>
    public long GetInteger(string path, long fallback) => Value(path, SettingType.Integer) is { } v ? long.Parse(v, CultureInfo.InvariantCulture) : fallback;

    /// <summary>Decimal number, or <paramref name="fallback"/>.</summary>
    public decimal GetDecimal(string path, decimal fallback) => Value(path, SettingType.Decimal) is { } v ? decimal.Parse(v, CultureInfo.InvariantCulture) : fallback;

    /// <summary>Yes/no, or <paramref name="fallback"/>.</summary>
    public bool GetBoolean(string path, bool fallback) => Value(path, SettingType.Boolean) is { } v ? v == "true" : fallback;

    /// <summary>Date, or <paramref name="fallback"/>.</summary>
    public DateOnly? GetDate(string path, DateOnly? fallback = null) =>
        Value(path, SettingType.Date) is { } v ? DateOnly.ParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture) : fallback;

    /// <summary>Time of day, or <paramref name="fallback"/>.</summary>
    public TimeOnly? GetTime(string path, TimeOnly? fallback = null) =>
        Value(path, SettingType.Time) is { } v ? TimeOnly.Parse(v, CultureInfo.InvariantCulture) : fallback;

    /// <summary>JSON value, or null.</summary>
    public JsonNode? GetJson(string path) => Value(path, SettingType.Json) is { } v ? JsonNode.Parse(v) : null;

    // Value normalized for the wanted type (an integer parameter can be read as decimal, etc.); null when missing or invalid.
    private string? Value(string path, SettingType type)
    {
        if (Get(path) is not { Value: { } value } setting)
        {
            return null;
        }

        try
        {
            return SettingValues.Normalize(type, setting.Path, value);
        }
        catch (SettingValueException)
        {
            return null;
        }
    }
}

/// <summary>
/// Configuration of the application: a tree of typed parameters, global and per user (Squidex
/// schema <c>settings</c>). Global values are edited in Squidex; user values (e.g. window sizes and
/// positions) are saved by the application.
/// </summary>
public sealed class SettingsService(ISettingsStore store)
{
    /// <summary>The parameters that apply to <paramref name="user"/> (null = global only).</summary>
    public async Task<SettingsView> LoadAsync(string? user, CancellationToken ct = default) =>
        new(await store.ListAsync(ct), string.IsNullOrWhiteSpace(user) ? null : user);

    /// <summary>
    /// Saves a parameter of <paramref name="user"/> (null = global): updates the entry with the same
    /// path and user, or creates it. The value is checked against <paramref name="type"/>.
    /// </summary>
    /// <exception cref="SettingValueException">The value does not match the type.</exception>
    public async Task<Setting> SaveAsync(
        string? user, string path, SettingType type, string? value, IReadOnlyDictionary<string, string>? name = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        path = path.Trim().Trim('/');
        user = string.IsNullOrWhiteSpace(user) ? null : user.Trim();
        var normalized = SettingValues.Normalize(type, path, value);
        var all = await store.ListAsync(ct);
        var existing = all.FirstOrDefault(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase) &&
                                               string.Equals(s.User ?? string.Empty, user ?? string.Empty, StringComparison.OrdinalIgnoreCase));
        var global = all.FirstOrDefault(s => string.IsNullOrWhiteSpace(s.User) && string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));
        return await store.SaveAsync(new Setting
        {
            Id = existing?.Id,
            Path = path,
            Name = name ?? existing?.Name ?? global?.Name ?? new Dictionary<string, string>(),
            Type = type,
            Value = normalized,
            User = user,
        }, ct);
    }
}

/// <summary>Settings kept in memory (tests, offline demo), starting with the starter settings.</summary>
public sealed class InMemorySettingsStore : ISettingsStore
{
    private readonly Lock gate = new();
    private readonly List<Setting> settings;

    /// <summary>Creates the store with <paramref name="initial"/> or the starter settings.</summary>
    public InMemorySettingsStore(IEnumerable<Setting>? initial = null) =>
        settings = (initial ?? DefaultSettings).Select((s, i) => s with { Id = s.Id ?? $"setting-{i + 1}" }).ToList();

    /// <summary>Starter settings; they match DocryxDMS/squidex/settings.seed.json.</summary>
    public static IReadOnlyList<Setting> DefaultSettings { get; } =
    [
        new() { Path = "lookups", Type = SettingType.Group, Name = Names("Lookup lists", "Číselníky") },
        new()
        {
            Path = SettingPaths.LookupPageSize, Type = SettingType.Integer, Value = "200",
            Name = Names("Rows loaded at once in the lookup window", "Počet řádků načtených najednou v okně číselníku"),
        },
        new() { Path = SettingPaths.Windows, Type = SettingType.Group, Name = Names("Windows (size and position, saved per user)", "Okna (velikost a poloha, ukládá se pro každého uživatele)") },
    ];

    /// <inheritdoc />
    public Task<IReadOnlyList<Setting>> ListAsync(CancellationToken ct = default)
    {
        lock (gate)
        {
            return Task.FromResult<IReadOnlyList<Setting>>(settings.ToList());
        }
    }

    /// <inheritdoc />
    public Task<Setting> SaveAsync(Setting setting, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(setting);
        lock (gate)
        {
            var saved = setting with { Id = setting.Id ?? Guid.NewGuid().ToString("N") };
            var index = settings.FindIndex(s => s.Id == saved.Id);
            if (index >= 0)
            {
                settings[index] = saved;
            }
            else
            {
                settings.Add(saved);
            }

            return Task.FromResult(saved);
        }
    }

    private static Dictionary<string, string> Names(string en, string cs) => new(StringComparer.OrdinalIgnoreCase) { ["en"] = en, ["cs"] = cs };
}
