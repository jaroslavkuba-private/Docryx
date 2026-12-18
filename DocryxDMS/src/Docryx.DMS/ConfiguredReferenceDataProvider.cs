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
        ReferenceItem.Create("invoice-received", 10, "Received invoice", "Přijatá faktura", "dms-invoices"),
        ReferenceItem.Create("invoice-issued", 20, "Issued invoice", "Vydaná faktura", "dms-invoices"),
        ReferenceItem.Create("contract", 30, "Contract", "Smlouva", "dms-contracts"),
        ReferenceItem.Create("order", 40, "Order", "Objednávka", "dms-contracts"),
        ReferenceItem.Create("quote", 50, "Quote", "Nabídka", "dms-contracts"),
        ReferenceItem.Create("delivery-note", 60, "Delivery note", "Dodací list", "dms-general"),
        ReferenceItem.Create("receipt", 70, "Receipt", "Účtenka", "dms-invoices"),
        ReferenceItem.Create("bank-statement", 80, "Bank statement", "Bankovní výpis", "dms-bank-statements"),
        ReferenceItem.Create("correspondence", 90, "Correspondence", "Korespondence", "dms-general"),
        ReferenceItem.Create("hr", 100, "HR document", "Personální dokument", "dms-hr"),
        ReferenceItem.Create("other", 1000, "Other", "Ostatní", "dms-general"),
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
        ReferenceItem.Create("taxable-date", 80, "Taxable supply date", "Datum zdanitelného plnění"),
        ReferenceItem.Create("variable-symbol", 90, "Variable symbol", "Variabilní symbol"),
        ReferenceItem.Create("valid-from", 100, "Valid from", "Platnost od"),
        ReferenceItem.Create("valid-to", 110, "Valid to", "Platnost do"),
        ReferenceItem.Create("account-number", 120, "Account number", "Číslo účtu"),
        ReferenceItem.Create("period-from", 130, "Period from", "Období od"),
        ReferenceItem.Create("period-to", 140, "Period to", "Období do"),
        ReferenceItem.Create("employee", 150, "Employee", "Zaměstnanec"),
        ReferenceItem.Create("subject", 160, "Subject", "Předmět"),
    ];

    /// <summary>Starter tags (a small structure: a "status" group and a top-level tag); also in DocryxDMS/squidex/tags.seed.json.</summary>
    public static IReadOnlyList<ReferenceItem> DefaultTags { get; } =
    [
        ReferenceItem.Create("status", 10, "Status", "Stav"),
        Child(ReferenceItem.Create("to-approve", 20, "To approve", "Ke schválení"), "status"),
        Child(ReferenceItem.Create("approved", 30, "Approved", "Schváleno"), "status"),
        Child(ReferenceItem.Create("paid", 40, "Paid", "Uhrazeno"), "status"),
        ReferenceItem.Create("important", 100, "Important", "Důležité"),
    ];

    /// <summary>
    /// Starter number series (issued invoices <c>FAV2026_00001</c>, one counter per year);
    /// also in DocryxDMS/squidex/number-series.seed.json.
    /// </summary>
    public static IReadOnlyList<NumberSeries> DefaultNumberSeries { get; } =
    [
        new()
        {
            Code = "FAV",
            Name = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["en"] = "Issued invoices", ["cs"] = "Vydané faktury" },
            Format = "FAV{YYYY}_{N:5}",
            Reset = NumberingReset.Yearly,
            StartNumber = 1,
            DocumentTypes = ["invoice-issued"],
            IsDefault = true,
            SortOrder = 10,
        },
    ];

    /// <inheritdoc />
    public Task<IReadOnlyList<ReferenceItem>> GetTagsAsync(CancellationToken ct = default) =>
        Task.FromResult(Pick(options.Value.Tags, DefaultTags));

    private static ReferenceItem Child(ReferenceItem item, string parent)
    {
        item.Parent = parent;
        return item;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ReferenceItem>> GetDocumentTypesAsync(CancellationToken ct = default) =>
        Task.FromResult(Pick(options.Value.DocumentTypes, DefaultDocumentTypes));

    /// <inheritdoc />
    public Task<IReadOnlyList<ReferenceItem>> GetMetadataFieldsAsync(CancellationToken ct = default) =>
        Task.FromResult(Pick(options.Value.MetadataFields, DefaultMetadataFields));

    private static IReadOnlyList<ReferenceItem> Pick(List<ReferenceItem> configured, IReadOnlyList<ReferenceItem> defaults) =>
        configured.Count > 0 ? configured : defaults;
}
