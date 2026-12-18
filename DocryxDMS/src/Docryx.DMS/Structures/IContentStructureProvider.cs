namespace Docryx.DMS.Structures;

/// <summary>
/// Supplies content structures. The main implementation reads Squidex schema definitions
/// (<c>struct-*</c>), so structures are designed in the Squidex schema editor.
/// </summary>
public interface IContentStructureProvider
{
    /// <summary>Returns the structure with the given schema name.</summary>
    /// <exception cref="UnknownContentStructureException">No such structure exists.</exception>
    Task<ContentStructure> GetAsync(string name, CancellationToken ct = default);
}

/// <summary>Raised when a content structure (schema) does not exist.</summary>
public sealed class UnknownContentStructureException(string name)
    : InvalidOperationException($"Content structure (schema) '{name}' does not exist.")
{
    /// <summary>The missing structure name.</summary>
    public string Name { get; } = name;
}

/// <summary>Raised when a document type has no content structure, or a document's content is not structured.</summary>
public sealed class NotStructuredException(string what)
    : InvalidOperationException($"'{what}' has no structured content.")
{
    /// <summary>Document type code or document id.</summary>
    public string What { get; } = what;
}
