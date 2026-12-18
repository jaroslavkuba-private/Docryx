using Microsoft.Extensions.Options;

namespace Docryx.DMS.Structures;

/// <summary>
/// Content structures from configuration (<see cref="DmsOptions.ContentStructures"/>), falling back
/// to the built-in starter structures. Used for tests and the offline demo; production reads the
/// schema definitions from Squidex. The starter structures match DocryxDMS/squidex/structures.
/// </summary>
public sealed class ConfiguredContentStructureProvider(IOptions<DmsOptions> options) : IContentStructureProvider
{
    private const StructureFieldType T = StructureFieldType.Text;
    private const StructureFieldType N = StructureFieldType.Number;
    private const StructureFieldType D = StructureFieldType.Date;
    private const StructureFieldType B = StructureFieldType.Boolean;
    private const StructureFieldType C = StructureFieldType.Collection;

    /// <summary>E-mail address pattern of the starter structures.</summary>
    public const string EmailPattern = @"^[^@\s]+@[^@\s]+\.[^@\s]+$";

    /// <summary>Phone number pattern of the starter structures (digits, spaces, + ( ) / . -).</summary>
    public const string PhonePattern = @"^\+?[0-9][0-9 ()/.-]{4,24}$";

    /// <summary>Czech company id (IČO) pattern: 8 digits.</summary>
    public const string CompanyIdPattern = @"^[0-9]{8}$";

    /// <summary>VAT id (DIČ) pattern: country prefix and 2 to 12 letters or digits, e.g. CZ12345678.</summary>
    public const string VatIdPattern = @"^[A-Z]{2}[0-9A-Z]{2,12}$";

    /// <summary>Web address pattern of the starter structures (scheme optional).</summary>
    public const string UrlPattern = @"^(https?://)?[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+(/\S*)?$";

    /// <summary>Starter structures (one Squidex schema each).</summary>
    public static IReadOnlyList<ContentStructure> DefaultStructures { get; } =
    [
        new ContentStructure
        {
            Name = "struct-invoice",
            Label = new Dictionary<string, string> { ["en"] = "Invoice with items" },
            Fields =
            [
                new StructureField { Code = "groupPartner", Type = StructureFieldType.Group, Columns = 2 },
                new StructureField { Code = "number", Type = T, MetadataField = "number" },
                new StructureField { Code = "partner", Type = T, IsRequired = true, MetadataField = "partner" },
                new StructureField { Code = "partnerId", Type = T },
                new StructureField { Code = "partnerVatId", Type = T },
                new StructureField { Code = "partnerAddress", Type = T, IsMultiline = true },
                new StructureField { Code = "groupPayment", Type = StructureFieldType.Group, Columns = 3 },
                new StructureField { Code = "issueDate", Type = D, IsRequired = true, MetadataField = "issue-date" },
                new StructureField { Code = "taxableDate", Type = D, MetadataField = "taxable-date" },
                new StructureField { Code = "dueDate", Type = D, IsRequired = true, MetadataField = "due-date" },
                new StructureField { Code = "variableSymbol", Type = T, MetadataField = "variable-symbol" },
                new StructureField { Code = "currency", Type = T, IsRequired = true, Lookup = "lookup-currencies", DefaultValue = "CZK", MetadataField = "currency" },
                new StructureField { Code = "groupItems", Type = StructureFieldType.Group },
                new StructureField
                {
                    Code = "items",
                    Type = StructureFieldType.Collection,
                    IsRequired = true,
                    Fields =
                    [
                        new StructureField { Code = "description", Type = T, IsRequired = true },
                        new StructureField { Code = "quantity", Type = N, IsRequired = true, DefaultValue = "1", Decimals = 3, Digits = 10 },
                        new StructureField { Code = "unit", Type = T, DefaultValue = "ks", Lookup = "lookup-units" },
                        new StructureField { Code = "unitPrice", Type = N, IsRequired = true, Decimals = 2, Digits = 12 },
                        new StructureField { Code = "vatRate", Type = N, MinValue = 0, MaxValue = 100, DefaultValue = "21", Decimals = 0, Digits = 3, Lookup = "lookup-vat-rates", LookupColumn = "rate" },
                        new StructureField { Code = "amount", Type = N, Formula = "quantity * unitPrice", Decimals = 2, Digits = 14 },
                        new StructureField { Code = "vat", Type = N, Formula = "amount * vatRate / 100", Decimals = 2, Digits = 14 },
                        new StructureField { Code = "total", Type = N, Formula = "amount + vat", Decimals = 2, Digits = 14 },
                    ],
                },
                new StructureField { Code = "groupTotals", Type = StructureFieldType.Group, Columns = 3 },
                new StructureField { Code = "amount", Type = N, Formula = "sum(items.amount)", Decimals = 2, Digits = 14 },
                new StructureField { Code = "vat", Type = N, Formula = "sum(items.vat)", Decimals = 2, Digits = 14 },
                new StructureField { Code = "total", Type = N, Formula = "sum(items.total)", MetadataField = "amount", Decimals = 2, Digits = 14 },
                new StructureField { Code = "groupNote", Type = StructureFieldType.Group },
                new StructureField { Code = "note", Type = T, IsMultiline = true, MetadataField = "note" },
            ],
        },
        new ContentStructure
        {
            Name = "struct-person",
            Label = new Dictionary<string, string> { ["en"] = "Person (contact)" },
            Fields =
            [
                new StructureField { Code = "groupName", Type = StructureFieldType.Group, Columns = 4 },
                new StructureField { Code = "titleBefore", Type = T },
                new StructureField { Code = "firstName", Type = T, IsRequired = true },
                new StructureField { Code = "lastName", Type = T, IsRequired = true },
                new StructureField { Code = "titleAfter", Type = T },
                new StructureField { Code = "groupWork", Type = StructureFieldType.Group },
                new StructureField
                {
                    Code = "functions",
                    Type = C,
                    Fields =
                    [
                        new StructureField { Code = "position", Type = T, IsRequired = true, Lookup = "lookup-positions", LookupColumn = "description" },
                        new StructureField { Code = "company", Type = T },
                        new StructureField { Code = "companyId", Type = T, Pattern = CompanyIdPattern },
                        new StructureField { Code = "since", Type = D },
                        new StructureField { Code = "until", Type = D },
                        new StructureField { Code = "primary", Type = B },
                    ],
                },
                new StructureField { Code = "groupAddresses", Type = StructureFieldType.Group },
                new StructureField
                {
                    Code = "addresses",
                    Type = C,
                    Fields =
                    [
                        new StructureField { Code = "description", Type = T, Lookup = "lookup-address-types", LookupColumn = "description" },
                        new StructureField { Code = "street", Type = T, IsRequired = true },
                        new StructureField { Code = "zip", Type = T, Lookup = "lookup-postal-codes", LookupFill = new Dictionary<string, string> { ["city"] = "municipality" } },
                        new StructureField
                        {
                            Code = "city", Type = T, IsRequired = true, Lookup = "lookup-postal-codes", LookupColumn = "municipality", IsLookupOpen = true,
                            LookupFill = new Dictionary<string, string> { ["zip"] = "code" },
                        },
                        new StructureField { Code = "country", Type = T, Lookup = "lookup-countries" },
                    ],
                },
                new StructureField { Code = "groupContacts", Type = StructureFieldType.Group },
                new StructureField
                {
                    Code = "phones",
                    Type = C,
                    Fields =
                    [
                        new StructureField { Code = "kind", Type = T, DefaultValue = "mobile", Lookup = "lookup-contact-types" },
                        new StructureField { Code = "phone", Type = T, IsRequired = true, Pattern = PhonePattern },
                        new StructureField { Code = "primary", Type = B },
                    ],
                },
                new StructureField
                {
                    Code = "emails",
                    Type = C,
                    Fields =
                    [
                        new StructureField { Code = "kind", Type = T, DefaultValue = "work", Lookup = "lookup-contact-types" },
                        new StructureField { Code = "email", Type = T, IsRequired = true, Pattern = EmailPattern },
                        new StructureField { Code = "primary", Type = B },
                    ],
                },
                new StructureField
                {
                    Code = "websites",
                    Type = C,
                    Fields =
                    [
                        new StructureField { Code = "url", Type = T, IsRequired = true, Pattern = UrlPattern },
                        new StructureField { Code = "description", Type = T },
                    ],
                },
                new StructureField
                {
                    Code = "messengers",
                    Type = C,
                    Fields =
                    [
                        new StructureField
                        {
                            Code = "service",
                            Type = T,
                            IsRequired = true,
                            AllowedValues = ["WhatsApp", "Signal", "Telegram", "Teams", "Skype", "Viber", "Messenger", "Slack", "Discord"],
                        },
                        new StructureField { Code = "handle", Type = T, IsRequired = true },
                    ],
                },
                new StructureField { Code = "groupNote", Type = StructureFieldType.Group },
                new StructureField { Code = "note", Type = T, IsMultiline = true, MetadataField = "note" },
            ],
        },
        new ContentStructure
        {
            Name = "struct-partner",
            Label = new Dictionary<string, string> { ["en"] = "Business partner" },
            Fields =
            [
                new StructureField { Code = "groupCompany", Type = StructureFieldType.Group, Columns = 2 },
                new StructureField { Code = "name", Type = T, IsRequired = true, MetadataField = "partner" },
                new StructureField { Code = "companyId", Type = T, Pattern = CompanyIdPattern },
                new StructureField { Code = "vatId", Type = T, Pattern = VatIdPattern },
                new StructureField { Code = "vatPayer", Type = B },
                new StructureField { Code = "legalForm", Type = T },
                new StructureField { Code = "groupRegister", Type = StructureFieldType.Group, Columns = 2 },
                new StructureField { Code = "registryCourt", Type = T },
                new StructureField { Code = "fileNumber", Type = T },
                new StructureField { Code = "establishedOn", Type = D },
                new StructureField { Code = "registeredCapital", Type = N, Decimals = 2, Digits = 15 },
                new StructureField { Code = "businessActivities", Type = T, IsMultiline = true },
                new StructureField { Code = "dataBox", Type = T },
                new StructureField { Code = "groupAddresses", Type = StructureFieldType.Group },
                new StructureField
                {
                    Code = "addresses",
                    Type = C,
                    Fields =
                    [
                        new StructureField { Code = "description", Type = T, Lookup = "lookup-address-types", LookupColumn = "description" },
                        new StructureField { Code = "street", Type = T, IsRequired = true },
                        new StructureField { Code = "zip", Type = T, Lookup = "lookup-postal-codes", LookupFill = new Dictionary<string, string> { ["city"] = "municipality" } },
                        new StructureField
                        {
                            Code = "city", Type = T, IsRequired = true, Lookup = "lookup-postal-codes", LookupColumn = "municipality", IsLookupOpen = true,
                            LookupFill = new Dictionary<string, string> { ["zip"] = "code" },
                        },
                        new StructureField { Code = "country", Type = T, Lookup = "lookup-countries" },
                    ],
                },
                new StructureField { Code = "groupPersons", Type = StructureFieldType.Group },
                new StructureField
                {
                    Code = "persons",
                    Type = C,
                    Fields =
                    [
                        new StructureField { Code = "fullName", Type = T, IsRequired = true },
                        new StructureField { Code = "position", Type = T, Lookup = "lookup-positions", LookupColumn = "description" },
                        new StructureField { Code = "since", Type = D },
                        new StructureField { Code = "until", Type = D },
                        new StructureField { Code = "phone", Type = T, Pattern = PhonePattern },
                        new StructureField { Code = "email", Type = T, Pattern = EmailPattern },
                    ],
                },
                new StructureField { Code = "groupContacts", Type = StructureFieldType.Group },
                new StructureField
                {
                    Code = "phones",
                    Type = C,
                    Fields =
                    [
                        new StructureField { Code = "kind", Type = T, DefaultValue = "work", Lookup = "lookup-contact-types" },
                        new StructureField { Code = "phone", Type = T, IsRequired = true, Pattern = PhonePattern },
                        new StructureField { Code = "primary", Type = B },
                    ],
                },
                new StructureField
                {
                    Code = "emails",
                    Type = C,
                    Fields =
                    [
                        new StructureField { Code = "kind", Type = T, DefaultValue = "work", Lookup = "lookup-contact-types" },
                        new StructureField { Code = "email", Type = T, IsRequired = true, Pattern = EmailPattern },
                        new StructureField { Code = "primary", Type = B },
                    ],
                },
                new StructureField
                {
                    Code = "websites",
                    Type = C,
                    Fields =
                    [
                        new StructureField { Code = "url", Type = T, IsRequired = true, Pattern = UrlPattern },
                        new StructureField { Code = "description", Type = T },
                    ],
                },
                new StructureField { Code = "groupNote", Type = StructureFieldType.Group },
                new StructureField { Code = "note", Type = T, IsMultiline = true, MetadataField = "note" },
            ],
        },
    ];

    /// <inheritdoc />
    public Task<ContentStructure> GetAsync(string name, CancellationToken ct = default)
    {
        var all = options.Value.ContentStructures.Count > 0 ? options.Value.ContentStructures : DefaultStructures;
        return Task.FromResult(all.FirstOrDefault(s => s.Name == name) ?? throw new UnknownContentStructureException(name));
    }
}
