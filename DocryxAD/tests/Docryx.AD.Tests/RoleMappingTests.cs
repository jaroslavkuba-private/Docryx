using Docryx.AD;
using Docryx.AD.Squidex;

namespace Docryx.AD.Tests;

public class RoleMappingTests
{
    [Theory]
    [InlineData("Owner", true)]
    [InlineData("Developer", true)]
    [InlineData("Editor", true)]
    [InlineData("Reader", false)]
    [InlineData("editor", true)] // role names are case-insensitive
    public void Squidex_roles_map_to_write_permission(string role, bool canWrite)
    {
        var permissions = RoleMapping.SquidexDefaults().Resolve(role);

        Assert.Contains(DocryxPermissions.DocumentsRead, permissions);
        Assert.Equal(canWrite, permissions.Contains(DocryxPermissions.DocumentsWrite));
    }

    [Fact]
    public void Unknown_role_gets_no_permissions()
    {
        Assert.Empty(RoleMapping.SquidexDefaults().Resolve("Guest"));
        Assert.Empty(RoleMapping.SquidexDefaults().Resolve(null));
    }

    [Fact]
    public void Squidex_client_id_is_shortened_for_display()
    {
        var user = SquidexAuthenticator.ToUser("docryx:alice", "Reader", RoleMapping.SquidexDefaults());

        Assert.Equal("docryx:alice", user.Id);
        Assert.Equal("alice", user.DisplayName);
        Assert.True(user.Has(DocryxPermissions.ContentRead));
    }

    [Fact]
    public void Access_control_denies_missing_permission()
    {
        var user = SquidexAuthenticator.ToUser("docryx:bob", "Reader", RoleMapping.SquidexDefaults());

        var ex = Assert.Throws<DocryxAccessDeniedException>(
            () => new AccessControl().Demand(user, DocryxPermissions.DocumentsWrite));
        Assert.Equal(DocryxPermissions.DocumentsWrite, ex.Permission);
    }

    [Fact]
    public void Credentials_do_not_leak_secret_in_ToString()
    {
        Assert.DoesNotContain("s3cret", new DocryxCredentials("docryx:alice", "s3cret").ToString());
    }

    [Theory]
    [InlineData("kuba", "docryx:kuba")]
    [InlineData(" docryx:kuba ", "docryx:kuba")]
    [InlineData("other:kuba", "other:kuba")]
    public void Client_id_gets_app_prefix_when_missing(string input, string expected)
    {
        Assert.Equal(expected, SquidexAuthenticator.NormalizeClientId(input, "docryx"));
    }
}
