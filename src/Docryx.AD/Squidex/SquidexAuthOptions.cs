namespace Docryx.AD.Squidex;

/// <summary>
/// Settings for authenticating users against Squidex.
/// </summary>
public sealed class SquidexAuthOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Squidex";

    /// <summary>Base URL of the Squidex instance, e.g. <c>http://localhost:8080</c>.</summary>
    public string Url { get; set; } = "http://localhost:8080";

    /// <summary>Name of the Squidex app that holds Docryx data.</summary>
    public string AppName { get; set; } = "docryx";

    /// <summary>Accept self-signed TLS certificates (development only).</summary>
    public bool IgnoreSelfSignedCertificates { get; set; }

    /// <summary>Role to permission mapping. Defaults to <see cref="RoleMapping.SquidexDefaults"/>.</summary>
    public RoleMapping Roles { get; set; } = RoleMapping.SquidexDefaults();
}
