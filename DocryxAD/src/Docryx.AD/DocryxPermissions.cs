namespace Docryx.AD;

/// <summary>
/// Well-known permission names used across Docryx modules.
/// </summary>
public static class DocryxPermissions
{
    /// <summary>List documents and read their headers, versions and metadata.</summary>
    public const string DocumentsRead = "documents.read";

    /// <summary>Create documents and add new content versions.</summary>
    public const string DocumentsWrite = "documents.write";

    /// <summary>Append metadata entries to documents.</summary>
    public const string MetadataWrite = "metadata.write";

    /// <summary>Delete (soft) and restore documents. Deletion is recorded in metadata; nothing is removed.</summary>
    public const string DocumentsDelete = "documents.delete";

    /// <summary>Read raw document content (direct content access).</summary>
    public const string ContentRead = "content.read";

    /// <summary>Create and change number series (evidenční řady) and their numbering rules.</summary>
    public const string NumberSeriesManage = "number-series.manage";

    /// <summary>Administer access: full rights to every document regardless of roles and document rights.</summary>
    public const string AccessManage = "access.manage";

    /// <summary>All permissions known to Docryx.</summary>
    public static IReadOnlySet<string> All { get; } =
        new HashSet<string>([DocumentsRead, DocumentsWrite, DocumentsDelete, MetadataWrite, ContentRead, AccessManage, NumberSeriesManage], StringComparer.Ordinal);
}
