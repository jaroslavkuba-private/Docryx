namespace Docryx.DMS;

/// <summary>General DocryxDMS settings.</summary>
public sealed class DmsOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Dms";

    /// <summary>
    /// Largest content accepted, in bytes. Content is stored inline in a MongoDB document,
    /// which is limited to 16 MB, so the default leaves room for the other fields.
    /// </summary>
    public long MaxContentBytes { get; set; } = 15 * 1024 * 1024;
}
