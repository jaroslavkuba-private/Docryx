using Docryx.AD.Access;
using Newtonsoft.Json;
using global::Squidex.ClientLibrary;

namespace Docryx.AD.Squidex;

/// <summary>Squidex content item of the <c>access-roles</c> schema.</summary>
public sealed class AccessRoleContent : Content<AccessRoleData>;

/// <summary>Field data of <c>access-roles</c>: code, localized name, active flag and rules (array field).</summary>
public sealed class AccessRoleData
{
#pragma warning disable CS1591 // Mirror of the schema, documented on AccessRole.
    [JsonConverter(typeof(InvariantConverter))] public string Code { get; set; } = string.Empty;
    public Dictionary<string, string> Name { get; set; } = [];
    [JsonConverter(typeof(InvariantConverter))] public bool? IsActive { get; set; }
    [JsonConverter(typeof(InvariantConverter))] public List<AccessRuleData>? Rules { get; set; }
#pragma warning restore CS1591
}

/// <summary>One item of the <c>rules</c> array field.</summary>
public sealed class AccessRuleData
{
    /// <summary>Document type code or <c>*</c>.</summary>
    public string DocumentType { get; set; } = string.Empty;

    /// <summary><c>none</c>, <c>read</c>, <c>edit</c> or <c>delete</c>.</summary>
    public string Level { get; set; } = string.Empty;
}

/// <summary>Squidex content item of the <c>access-users</c> schema.</summary>
public sealed class UserRolesContent : Content<UserRolesData>;

/// <summary>Field data of <c>access-users</c>: the user (client id) and his role codes.</summary>
public sealed class UserRolesData
{
#pragma warning disable CS1591
    [JsonConverter(typeof(InvariantConverter))] public string Principal { get; set; } = string.Empty;
    [JsonConverter(typeof(InvariantConverter))] public List<string>? Roles { get; set; }
#pragma warning restore CS1591
}

/// <summary>
/// Reads Docryx roles (<c>access-roles</c>) and their assignment to users (<c>access-users</c>) from
/// Squidex, with a short cache. Uses the client of the host (the DMS service account).
/// </summary>
public sealed class SquidexAccessPolicyProvider(Func<ISquidexClient> client, TimeSpan? cacheDuration = null, TimeProvider? clock = null)
    : IAccessPolicyProvider
{
    /// <summary>Schema with the roles.</summary>
    public const string RolesSchema = "access-roles";

    /// <summary>Schema with the assignment of roles to users.</summary>
    public const string UsersSchema = "access-users";

    private static readonly QueryContext ReadContext = QueryContext.Default.Unpublished();
    private readonly TimeSpan cacheDuration = cacheDuration ?? TimeSpan.FromMinutes(1);
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim gate = new(1, 1);
    private (DateTimeOffset At, IReadOnlyList<AccessRole> Roles, Dictionary<string, IReadOnlyList<string>> Users)? cache;

    /// <inheritdoc />
    public async Task<IReadOnlyList<AccessRole>> GetRolesAsync(CancellationToken ct = default) =>
        (await LoadAsync(ct)).Roles;

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetUserRolesAsync(string principal, CancellationToken ct = default)
    {
        var users = (await LoadAsync(ct)).Users;
        var name = principal[(principal.IndexOf(':', StringComparison.Ordinal) + 1)..];
        return users.TryGetValue(principal, out var roles) || users.TryGetValue(name, out roles) ? roles : [];
    }

    private async Task<(DateTimeOffset At, IReadOnlyList<AccessRole> Roles, Dictionary<string, IReadOnlyList<string>> Users)> LoadAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (cache is { } c && clock.GetUtcNow() - c.At < cacheDuration)
            {
                return c;
            }

            var query = new ContentQuery { Top = 1000 };
            var roles = await client().Contents<AccessRoleContent, AccessRoleData>(RolesSchema).GetAsync(query, ReadContext, ct);
            var users = await client().Contents<UserRolesContent, UserRolesData>(UsersSchema).GetAsync(query, ReadContext, ct);

            cache = (clock.GetUtcNow(),
                roles.Items.Select(ToRole).ToList(),
                users.Items
                    .Where(u => !string.IsNullOrWhiteSpace(u.Data.Principal))
                    .GroupBy(u => u.Data.Principal.Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.SelectMany(u => u.Data.Roles ?? []).Distinct().ToList(), StringComparer.OrdinalIgnoreCase));
            return cache.Value;
        }
        finally
        {
            gate.Release();
        }
    }

    internal static AccessRole ToRole(AccessRoleContent content) => new()
    {
        Code = content.Data.Code,
        Name = content.Data.Name ?? [],
        IsActive = content.Data.IsActive ?? true,
        Rules = (content.Data.Rules ?? [])
            .Where(r => !string.IsNullOrWhiteSpace(r.DocumentType))
            .Select(r => new AccessRule(r.DocumentType.Trim(), ParseLevel(r.Level)))
            .ToList(),
    };

    /// <summary>Parses <c>none</c>/<c>read</c>/<c>edit</c>/<c>delete</c> (case-insensitive); anything else is none.</summary>
    public static AccessLevel ParseLevel(string? value) =>
        Enum.TryParse<AccessLevel>(value?.Trim(), ignoreCase: true, out var level) ? level : AccessLevel.None;
}
