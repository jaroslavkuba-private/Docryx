namespace Docryx.DMS;

/// <summary>General DocryxDMS settings.</summary>
public sealed class DmsOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Dms";

    /// <summary>
    /// Largest content accepted, in bytes (default 2 GiB). Content is stored in GridFS,
    /// so there is no technical 16 MB limit; this is a safety limit only.
    /// </summary>
    public long MaxContentBytes { get; set; } = 2L * 1024 * 1024 * 1024;

    /// <summary>
    /// The fixed list of document types. Empty means <see cref="DocumentTypeCatalog.Defaults"/>.
    /// </summary>
    public List<Model.DocumentTypeDefinition> DocumentTypes { get; set; } = [];
}
