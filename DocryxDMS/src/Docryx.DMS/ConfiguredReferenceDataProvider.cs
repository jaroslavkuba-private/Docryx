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
        ReferenceItem.Create("invoice-received", 10, "Received invoice", "Přijatá faktura", "dms-invoices", "struct-invoice"),
        ReferenceItem.Create("invoice-issued", 20, "Issued invoice", "Vydaná faktura", "dms-invoices", "struct-invoice"),
        ReferenceItem.Create("contract", 30, "Contract", "Smlouva", "dms-contracts"),
        ReferenceItem.Create("order", 40, "Order", "Objednávka", "dms-contracts"),
        ReferenceItem.Create("quote", 50, "Quote", "Nabídka", "dms-contracts"),
        ReferenceItem.Create("delivery-note", 60, "Delivery note", "Dodací list", "dms-general"),
        ReferenceItem.Create("receipt", 70, "Receipt", "Účtenka", "dms-invoices"),
        ReferenceItem.Create("bank-statement", 80, "Bank statement", "Bankovní výpis", "dms-bank-statements"),
        ReferenceItem.Create("correspondence", 90, "Correspondence", "Korespondence", "dms-general"),
        ReferenceItem.Create("hr", 100, "HR document", "Personální dokument", "dms-hr"),
        ReferenceItem.Create("person", 110, "Person (contact)", "Osoba (kontakt)", "dms-general", "struct-person"),
        ReferenceItem.Create("partner", 120, "Business partner", "Obchodní partner", "dms-general", "struct-partner"),
        ReferenceItem.Create("other", 1000, "Other", "Ostatní", "dms-general"),
    ];

    /// <summary>
    /// Starter register of lookup lists (code = schema name); also in DocryxDMS/squidex/lookups.seed.json.
    /// Each list is its own schema in DocryxDMS/squidex/lookups.
    /// </summary>
    public static IReadOnlyList<ReferenceItem> DefaultLookupLists { get; } =
    [
        ReferenceItem.Create("lookup-currencies", 10, "Currencies", "Měny"),
        ReferenceItem.Create("lookup-units", 20, "Units", "Jednotky"),
        ReferenceItem.Create("lookup-vat-rates", 30, "VAT rates", "Sazby DPH"),
        ReferenceItem.Create("lookup-countries", 40, "Countries", "Státy"),
        ReferenceItem.Create("lookup-contact-types", 50, "Contact types", "Typy kontaktů"),
        ReferenceItem.Create("lookup-address-types", 60, "Address types", "Typy adres"),
        ReferenceItem.Create("lookup-postal-codes", 70, "Postal codes", "PSČ"),
        ReferenceItem.Create("lookup-positions", 80, "Positions", "Funkce"),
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

    /// <summary>Starter labels of content structure fields; also in DocryxDMS/squidex/structure-fields.seed.json.</summary>
    public static IReadOnlyList<ReferenceItem> DefaultStructureFields { get; } =
    [
        ReferenceItem.Create("number", 10, "Document number", "Číslo dokladu"),
        ReferenceItem.Create("partner", 20, "Business partner", "Obchodní partner"),
        ReferenceItem.Create("partnerId", 30, "Company ID", "IČO"),
        ReferenceItem.Create("partnerVatId", 40, "VAT ID", "DIČ"),
        ReferenceItem.Create("partnerAddress", 50, "Address", "Adresa"),
        ReferenceItem.Create("issueDate", 60, "Issue date", "Datum vystavení"),
        ReferenceItem.Create("taxableDate", 70, "Taxable supply date", "Datum zdanitelného plnění"),
        ReferenceItem.Create("dueDate", 80, "Due date", "Datum splatnosti"),
        ReferenceItem.Create("variableSymbol", 90, "Variable symbol", "Variabilní symbol"),
        ReferenceItem.Create("currency", 100, "Currency", "Měna"),
        ReferenceItem.Create("items", 110, "Items", "Položky"),
        ReferenceItem.Create("description", 120, "Description", "Popis"),
        ReferenceItem.Create("quantity", 130, "Quantity", "Množství"),
        ReferenceItem.Create("unit", 140, "Unit", "Jednotka"),
        ReferenceItem.Create("unitPrice", 150, "Unit price", "Cena za jednotku"),
        ReferenceItem.Create("vatRate", 160, "VAT rate %", "Sazba DPH %"),
        ReferenceItem.Create("amount", 170, "Amount excl. VAT", "Základ"),
        ReferenceItem.Create("vat", 180, "VAT", "DPH"),
        ReferenceItem.Create("total", 190, "Total", "Celkem"),
        ReferenceItem.Create("note", 200, "Note", "Poznámka"),
        ReferenceItem.Create("titleBefore", 210, "Title before name", "Titul před jménem"),
        ReferenceItem.Create("firstName", 220, "First name", "Jméno"),
        ReferenceItem.Create("lastName", 230, "Last name", "Příjmení"),
        ReferenceItem.Create("titleAfter", 240, "Title after name", "Titul za jménem"),
        ReferenceItem.Create("position", 250, "Position", "Funkce"),
        ReferenceItem.Create("company", 260, "Company", "Firma"),
        ReferenceItem.Create("functions", 265, "Positions", "Funkce"),
        ReferenceItem.Create("phones", 270, "Phones", "Telefony"),
        ReferenceItem.Create("kind", 280, "Type", "Typ"),
        ReferenceItem.Create("phone", 290, "Phone", "Telefon"),
        ReferenceItem.Create("primary", 300, "Primary", "Hlavní"),
        ReferenceItem.Create("emails", 310, "E-mails", "E-maily"),
        ReferenceItem.Create("email", 320, "E-mail", "E-mail"),
        ReferenceItem.Create("websites", 330, "Websites", "Weby"),
        ReferenceItem.Create("url", 340, "Address (URL)", "Adresa (URL)"),
        ReferenceItem.Create("messengers", 350, "Messengers", "Komunikátory"),
        ReferenceItem.Create("service", 360, "Service", "Služba"),
        ReferenceItem.Create("handle", 370, "User / number", "Uživatel / číslo"),
        ReferenceItem.Create("addresses", 430, "Addresses", "Adresy"),
        ReferenceItem.Create("street", 440, "Street", "Ulice"),
        ReferenceItem.Create("zip", 450, "Postal code", "PSČ"),
        ReferenceItem.Create("city", 460, "City", "Město"),
        ReferenceItem.Create("country", 470, "Country", "Stát"),
        ReferenceItem.Create("name", 480, "Name", "Název"),
        ReferenceItem.Create("companyId", 490, "Company ID", "IČO"),
        ReferenceItem.Create("vatId", 500, "VAT ID", "DIČ"),
        ReferenceItem.Create("vatPayer", 510, "VAT payer", "Plátce DPH"),
        ReferenceItem.Create("legalForm", 520, "Legal form", "Právní forma"),
        ReferenceItem.Create("registryCourt", 530, "Registry court", "Rejstříkový soud"),
        ReferenceItem.Create("fileNumber", 540, "File number", "Spisová značka"),
        ReferenceItem.Create("establishedOn", 550, "Established on", "Datum vzniku"),
        ReferenceItem.Create("registeredCapital", 560, "Registered capital", "Základní kapitál"),
        ReferenceItem.Create("businessActivities", 570, "Business activities", "Předmět podnikání"),
        ReferenceItem.Create("dataBox", 580, "Data box ID", "Datová schránka"),
        ReferenceItem.Create("persons", 590, "Persons", "Osoby"),
        ReferenceItem.Create("fullName", 600, "Name", "Jméno a příjmení"),
        ReferenceItem.Create("since", 610, "Since", "Od"),
        ReferenceItem.Create("until", 615, "Until", "Do"),
        ReferenceItem.Create("groupPartner", 620, "Partner", "Partner"),
        ReferenceItem.Create("groupPayment", 630, "Dates and payment", "Data a platba"),
        ReferenceItem.Create("groupItems", 640, "Items", "Položky"),
        ReferenceItem.Create("groupTotals", 650, "Totals", "Součty"),
        ReferenceItem.Create("groupNote", 660, "Note", "Poznámka"),
        ReferenceItem.Create("groupName", 670, "Name", "Jméno"),
        ReferenceItem.Create("groupWork", 680, "Work", "Zaměstnání"),
        ReferenceItem.Create("groupAddresses", 690, "Addresses", "Adresy"),
        ReferenceItem.Create("groupContacts", 700, "Contacts", "Kontakty"),
        ReferenceItem.Create("groupCompany", 710, "Company", "Firma"),
        ReferenceItem.Create("groupRegister", 720, "Commercial register", "Obchodní rejstřík"),
        ReferenceItem.Create("groupPersons", 730, "Persons", "Osoby"),
        ReferenceItem.Create("code", 740, "Code", "Kód"),
        ReferenceItem.Create("rate", 750, "Rate (%)", "Sazba (%)"),
        ReferenceItem.Create("district", 760, "District", "Okres"),
        ReferenceItem.Create("region", 770, "Region", "Kraj"),
        ReferenceItem.Create("lookup-postal-codes:code", 780, "Postal code", "PSČ"),
        ReferenceItem.Create("lookup-postal-codes:description", 790, "Part of municipality", "Část obce"),
        ReferenceItem.Create("municipality", 795, "Municipality", "Obec"),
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
    public Task<IReadOnlyList<ReferenceItem>> GetDocumentTypesAsync(CancellationToken ct = default) =>
        Task.FromResult(Pick(options.Value.DocumentTypes, DefaultDocumentTypes));

    /// <inheritdoc />
    public Task<IReadOnlyList<ReferenceItem>> GetMetadataFieldsAsync(CancellationToken ct = default) =>
        Task.FromResult(Pick(options.Value.MetadataFields, DefaultMetadataFields));

    /// <inheritdoc />
    public Task<IReadOnlyList<ReferenceItem>> GetStructureFieldsAsync(CancellationToken ct = default) =>
        Task.FromResult(Pick(options.Value.StructureFields, DefaultStructureFields));

    /// <inheritdoc />
    public Task<IReadOnlyList<ReferenceItem>> GetLookupListsAsync(CancellationToken ct = default) =>
        Task.FromResult(Pick(options.Value.LookupLists, DefaultLookupLists));

    private static IReadOnlyList<ReferenceItem> Pick(List<ReferenceItem> configured, IReadOnlyList<ReferenceItem> defaults) =>
        configured.Count > 0 ? configured : defaults;
}
