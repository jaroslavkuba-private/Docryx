namespace Docryx.DMS.Mongo;

/// <summary>MongoDB settings for DocryxDMS.</summary>
public sealed class MongoOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Mongo";

    /// <summary>Connection string, e.g. <c>mongodb://localhost:27017</c>.</summary>
    public string ConnectionString { get; set; } = "mongodb://localhost:27017";

    /// <summary>Database used by Docryx. Kept separate from the Squidex database.</summary>
    public string Database { get; set; } = "docryx";

    /// <summary>Collection with document headers.</summary>
    public string DocumentsCollection { get; set; } = "documents";

    /// <summary>Collection with the version rows.</summary>
    public string VersionsCollection { get; set; } = "document_versions";

    /// <summary>Collection with the counters of number series (one row per series and period).</summary>
    public string NumberCountersCollection { get; set; } = "number_series_counters";

    /// <summary>Collection with the content description rows (id, name, type, size, hash).</summary>
    public string ContentsCollection { get; set; } = "document_contents";

    /// <summary>GridFS bucket holding the content bytes (collections <c>{bucket}.files</c> and <c>{bucket}.chunks</c>).</summary>
    public string ContentBucket { get; set; } = "document_content";
}
