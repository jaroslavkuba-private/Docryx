using Docryx.DMS.Model;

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
    /// Language used when a localized text has no translation for the user's language
    /// (should match the master language of the Squidex app). Applied to
    /// <see cref="Localization.MasterLanguage"/> by the host at startup.
    /// </summary>
    public string MasterLanguage { get; set; } = "en";

    /// <summary>
    /// Document types for <see cref="ConfiguredReferenceDataProvider"/> (offline demo/tests).
    /// Empty means the built-in starter list. In production the list comes from Squidex.
    /// </summary>
    public List<ReferenceItem> DocumentTypes { get; set; } = [];

    /// <summary>Metadata fields for <see cref="ConfiguredReferenceDataProvider"/>; empty means the starter list.</summary>
    public List<ReferenceItem> MetadataFields { get; set; } = [];
}
