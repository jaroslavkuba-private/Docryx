using Docryx.AD.Access;

namespace Docryx.AD;

/// <summary>User and roles of the offline demo (no Squidex).</summary>
public static class DemoAccess
{
    /// <summary>The demo user: Squidex role Owner, all permissions.</summary>
    public static DocryxUser User { get; } = new("demo", "Demo", "Owner", DocryxPermissions.All);

    /// <summary>Sample Docryx role: edit received invoices, read everything else.</summary>
    public static IReadOnlyList<AccessRole> Roles { get; } =
    [
        new AccessRole
        {
            Code = "accounting",
            Name = new Dictionary<string, string> { ["en"] = "Accounting", ["cs"] = "Účetní" },
            Rules = [new AccessRule("invoice-received", AccessLevel.Edit), new AccessRule(AccessRule.AnyType, AccessLevel.Read)],
        },
    ];
}
