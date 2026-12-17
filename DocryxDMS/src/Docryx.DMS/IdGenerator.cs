namespace Docryx.DMS;

/// <summary>
/// Generates ids for documents, versions and content. Version 7 GUIDs are time ordered,
/// which keeps MongoDB indexes compact and makes ids roughly sortable by creation time.
/// </summary>
public static class IdGenerator
{
    /// <summary>Returns a new 32 character lower-case hex id.</summary>
    public static string NewId() => Guid.CreateVersion7().ToString("N");
}
