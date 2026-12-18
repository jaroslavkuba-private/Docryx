namespace Docryx.DMS.Squidex;

/// <summary>
/// Settings for the Squidex metadata store. The DMS writes with a dedicated service
/// client; the acting Docryx user is recorded in the <c>createdBy</c> field of each entry.
/// </summary>
public sealed class SquidexMetadataOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Squidex";

    /// <summary>Base URL of the Squidex instance.</summary>
    public string Url { get; set; } = "http://localhost:8080";

    /// <summary>Squidex app name.</summary>
    public string AppName { get; set; } = "docryx";

    /// <summary>Client id of the DMS service client (needs Editor role or higher).</summary>
    public string ServiceClientId { get; set; } = string.Empty;

    /// <summary>Client secret of the DMS service client.</summary>
    public string ServiceClientSecret { get; set; } = string.Empty;

    /// <summary>Schema with the folder tree.</summary>
    public string FoldersSchema { get; set; } = "folders";

    /// <summary>Schema with the number series (evidenční řady).</summary>
    public string NumberSeriesSchema { get; set; } = "number-series";

    /// <summary>Schema with the fixed list of document types (localized names).</summary>
    public string DocumentTypesSchema { get; set; } = "document-types";

    /// <summary>Schema with known metadata fields (localized labels).</summary>
    public string MetadataFieldsSchema { get; set; } = "metadata-fields";

    /// <summary>Schema with localized labels of content structure fields.</summary>
    public string StructureFieldsSchema { get; set; } = "structure-fields";

    /// <summary>Schema with the register of lookup lists (code = schema of the list, localized name).</summary>
    public string LookupListsSchema { get; set; } = "lookups";

    /// <summary>How long reference lists read from Squidex are cached.</summary>
    public TimeSpan ReferenceCacheDuration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Accept self-signed TLS certificates (development only).</summary>
    public bool IgnoreSelfSignedCertificates { get; set; }
}
