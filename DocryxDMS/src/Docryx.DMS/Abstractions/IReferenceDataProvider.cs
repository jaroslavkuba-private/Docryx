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
}
