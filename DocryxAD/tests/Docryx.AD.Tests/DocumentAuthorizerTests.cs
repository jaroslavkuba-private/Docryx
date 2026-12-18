using Docryx.AD.Access;
using Docryx.AD.Squidex;
using Newtonsoft.Json.Linq;

namespace Docryx.AD.Tests;

public class DocumentAuthorizerTests
{
    private static readonly AccessRole Accounting = new()
    {
        Code = "accounting",
        Rules = [new AccessRule("invoice-received", AccessLevel.Edit), new AccessRule(AccessRule.AnyType, AccessLevel.Read)],
    };

    private static readonly DocumentAuthorizer Sut = new(new StaticAccessPolicyProvider(
        [Accounting, new AccessRole { Code = "hr", Rules = [new AccessRule("hr", AccessLevel.Delete)] }],
        [new UserRoles("docryx:clerk", ["accounting"])]));

    private static readonly DocryxUser Clerk = new("docryx:clerk", "clerk", "Reader", RoleMapping.SquidexDefaults().Resolve("Reader"));
    private static readonly DocryxUser Owner = new("docryx:owner", "owner", "Owner", RoleMapping.SquidexDefaults().Resolve("Owner"));
    private static readonly DocryxUser Editor = new("docryx:editor", "editor", "Editor", RoleMapping.SquidexDefaults().Resolve("Editor"));

    [Fact]
    public async Task Levels_come_from_roles_document_rights_and_squidex_baseline()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(AccessLevel.Edit, await Sut.GetLevelAsync(Clerk, "invoice-received", [], ct));
        Assert.Equal(AccessLevel.Read, await Sut.GetLevelAsync(Clerk, "contract", [], ct));
        Assert.Equal(AccessLevel.None, await Sut.GetLevelAsync(Clerk, "contract",
            [new AccessEntry(PrincipalKind.Role, "accounting", AccessLevel.None)], ct));
        Assert.Equal(AccessLevel.Delete, await Sut.GetLevelAsync(Owner, "contract",
            [new AccessEntry(PrincipalKind.User, "owner", AccessLevel.None)], ct)); // administrators cannot be locked out
        Assert.Equal(AccessLevel.Edit, await Sut.GetLevelAsync(Editor, "contract", [], ct)); // no Docryx role: Squidex Editor
    }

    [Fact]
    public async Task Demand_throws_below_required_level()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(AccessLevel.Edit, await Sut.DemandAsync(Clerk, "invoice-received", [], AccessLevel.Edit, "test", ct));
        await Assert.ThrowsAsync<DocryxAccessDeniedException>(() => Sut.DemandAsync(Clerk, "contract", [], AccessLevel.Edit, "test", ct));
    }

    [Fact]
    public async Task Normalize_deduplicates_sorts_and_validates_roles()
    {
        var ct = TestContext.Current.CancellationToken;

        var rights = await Sut.NormalizeAsync(
        [
            new AccessEntry(PrincipalKind.Role, " HR ", AccessLevel.Read),
            new AccessEntry(PrincipalKind.User, "alice", AccessLevel.Read),
            new AccessEntry(PrincipalKind.User, "ALICE", AccessLevel.Edit), // last one for the same user wins
        ], ct);

        Assert.Equal(
            [new AccessEntry(PrincipalKind.User, "ALICE", AccessLevel.Edit), new AccessEntry(PrincipalKind.Role, "hr", AccessLevel.Read)],
            rights);
        var unknown = await Assert.ThrowsAsync<UnknownAccessRoleException>(() =>
            Sut.NormalizeAsync([new AccessEntry(PrincipalKind.Role, "nope", AccessLevel.Read)], ct));
        Assert.Equal("nope", unknown.Code);
    }

    [Fact]
    public void Rights_round_trip_through_squidex_json_and_have_a_stable_canonical_form()
    {
        IReadOnlyList<AccessEntry> rights =
            [new AccessEntry(PrincipalKind.User, "docryx:alice", AccessLevel.Delete), new AccessEntry(PrincipalKind.Role, "hr", AccessLevel.None)];

        var json = AccessEntryJson.ToJson(rights);

        Assert.Equal("role", json[1]!["kind"]!.Value<string>());
        Assert.Equal("none", json[1]!["level"]!.Value<string>());
        Assert.Equal(rights, AccessEntryJson.Parse(json));
        Assert.Empty(AccessEntryJson.Parse(null));
        Assert.Equal("Role:hr:None", AccessEntries.ToCanonical(rights[1]));
        Assert.True(AccessEntries.SetEquals(rights, rights.Reverse()));
    }
}
