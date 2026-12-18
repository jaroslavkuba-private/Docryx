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

    /// <summary>
    /// Data dictionary used by document types that do not name one, and by documents created
    /// before dictionaries existed. The generic <c>document-metadata</c> schema accepts any value keys.
    /// </summary>
    public string DefaultDataDictionary { get; set; } = "document-metadata";

    /// <summary>Data dictionaries for the offline demo/tests; empty means the built-in starter dictionaries.</summary>
    public List<DataDictionary> DataDictionaries { get; set; } = [];


    /// <summary>Content structures for the offline demo/tests; empty means the built-in starter structures.</summary>
    public List<Structures.ContentStructure> ContentStructures { get; set; } = [];

    /// <summary>Lookup lists (číselníky) for the offline demo/tests; empty means the starter lists.</summary>
    public List<Lookups.LookupTable> Lookups { get; set; } = [];

    /// <summary>Number series for the offline demo/tests; empty means the starter series.</summary>
    public List<NumberSeries> NumberSeries { get; set; } = [];

    /// <summary>
    /// Time zone (IANA or Windows id) whose calendar decides the year and month of a document
    /// number. Default <c>Europe/Prague</c>; empty means the computer's local time zone.
    /// </summary>
    public string NumberingTimeZone { get; set; } = "Europe/Prague";

    /// <summary>Metadata fields for <see cref="ConfiguredReferenceDataProvider"/>; empty means the starter list.</summary>
    public List<ReferenceItem> MetadataFields { get; set; } = [];

    /// <summary>Labels of structure fields for <see cref="ConfiguredReferenceDataProvider"/>; empty means the starter list.</summary>
    public List<ReferenceItem> StructureFields { get; set; } = [];

    /// <summary>Register of lookup lists for <see cref="ConfiguredReferenceDataProvider"/>; empty means the starter register.</summary>
    public List<ReferenceItem> LookupLists { get; set; } = [];
}
