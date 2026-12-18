using Docryx.DMS.Model;

namespace Docryx.DMS.Abstractions;

/// <summary>
/// Supplies reference lists (document types, metadata fields). The main implementation reads
/// them from Squidex schemas so they can be edited and translated in the Squidex UI.
/// </summary>
public interface IReferenceDataProvider
{
    /// <summary>The fixed list of document types (including inactive ones).</summary>
    Task<IReadOnlyList<ReferenceItem>> GetDocumentTypesAsync(CancellationToken ct = default);

    /// <summary>Known metadata fields with localized labels (including inactive ones).</summary>
    Task<IReadOnlyList<ReferenceItem>> GetMetadataFieldsAsync(CancellationToken ct = default);

    /// <summary>Localized labels of fields of content structures, by field name (including inactive ones).</summary>
    Task<IReadOnlyList<ReferenceItem>> GetStructureFieldsAsync(CancellationToken ct = default);

    /// <summary>
    /// The register of lookup lists (číselníky): code = name of the Squidex schema holding the list,
    /// localized name (including inactive ones).
    /// </summary>
    Task<IReadOnlyList<ReferenceItem>> GetLookupListsAsync(CancellationToken ct = default);

}

/// <summary>
/// Supplies data dictionaries: the schemas in which metadata entries are stored and the
/// fields each of them defines. The main implementation reads Squidex schema definitions.
/// </summary>
public interface IDataDictionaryProvider
{
    /// <summary>Returns the dictionary with the given schema name.</summary>
    /// <exception cref="UnknownDataDictionaryException">No such dictionary exists.</exception>
    Task<DataDictionary> GetAsync(string name, CancellationToken ct = default);
}

/// <summary>Raised when a data dictionary (schema) does not exist.</summary>
public sealed class UnknownDataDictionaryException(string name)
    : InvalidOperationException($"Data dictionary (schema) '{name}' does not exist.")
{
    /// <summary>The missing dictionary name.</summary>
    public string Name { get; } = name;
}
