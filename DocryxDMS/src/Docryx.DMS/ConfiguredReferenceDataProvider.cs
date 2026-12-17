using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;
using Microsoft.Extensions.Options;

namespace Docryx.DMS;

/// <summary>
/// Reference lists from configuration (<see cref="DmsOptions"/>), falling back to built-in
/// starter lists. Used for tests and the offline demo; production reads them from Squidex.
/// </summary>
public sealed class ConfiguredReferenceDataProvider(IOptions<DmsOptions> options) : IReferenceDataProvider
{
    /// <summary>Starter document types (English and Czech names); also in DocryxDMS/squidex/document-types.seed.json.</summary>
    public static IReadOnlyList<ReferenceItem> DefaultDocumentTypes { get; } =
    [
        ReferenceItem.Create("invoice-received", 10, "Received invoice", "Přijatá faktura"),
        ReferenceItem.Create("invoice-issued", 20, "Issued invoice", "Vydaná faktura"),
        ReferenceItem.Create("contract", 30, "Contract", "Smlouva"),
        ReferenceItem.Create("order", 40, "Order", "Objednávka"),
        ReferenceItem.Create("quote", 50, "Quote", "Nabídka"),
        ReferenceItem.Create("delivery-note", 60, "Delivery note", "Dodací list"),
        ReferenceItem.Create("receipt", 70, "Receipt", "Účtenka"),
        ReferenceItem.Create("bank-statement", 80, "Bank statement", "Bankovní výpis"),
        ReferenceItem.Create("correspondence", 90, "Correspondence", "Korespondence"),
        ReferenceItem.Create("hr", 100, "HR document", "Personální dokument"),
        ReferenceItem.Create("other", 1000, "Other", "Ostatní"),
    ];

    /// <summary>Starter metadata fields; also in DocryxDMS/squidex/metadata-fields.seed.json.</summary>
    public static IReadOnlyList<ReferenceItem> DefaultMetadataFields { get; } =
    [
        ReferenceItem.Create("number", 10, "Document number", "Číslo dokladu"),
        ReferenceItem.Create("partner", 20, "Business partner", "Obchodní partner"),
        ReferenceItem.Create("issue-date", 30, "Issue date", "Datum vystavení"),
        ReferenceItem.Create("due-date", 40, "Due date", "Datum splatnosti"),
        ReferenceItem.Create("amount", 50, "Amount", "Částka"),
        ReferenceItem.Create("currency", 60, "Currency", "Měna"),
        ReferenceItem.Create("note", 70, "Note", "Poznámka"),
    ];

    /// <inheritdoc />
    public Task<IReadOnlyList<ReferenceItem>> GetDocumentTypesAsync(CancellationToken ct = default) =>
        Task.FromResult(Pick(options.Value.DocumentTypes, DefaultDocumentTypes));

    /// <inheritdoc />
    public Task<IReadOnlyList<ReferenceItem>> GetMetadataFieldsAsync(CancellationToken ct = default) =>
        Task.FromResult(Pick(options.Value.MetadataFields, DefaultMetadataFields));

    private static IReadOnlyList<ReferenceItem> Pick(List<ReferenceItem> configured, IReadOnlyList<ReferenceItem> defaults) =>
        configured.Count > 0 ? configured : defaults;
}
