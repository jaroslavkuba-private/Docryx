using Docryx.DMS.Structures;
using Microsoft.Extensions.Options;

namespace Docryx.DMS.Lookups;

/// <summary>
/// Lookup lists from configuration (<see cref="DmsOptions.Lookups"/>), falling back to the starter
/// lists. Used for tests and the offline demo; production reads any Squidex schema. The starter
/// lists match DocryxDMS/squidex/lookups. Changes are kept in memory only.
/// </summary>
public sealed class ConfiguredLookupProvider(IOptions<DmsOptions> options) : ILookupProvider
{
    private readonly Lock gate = new();
    private Dictionary<string, LookupTable>? tables;

    /// <summary>Starter lookup lists (one Squidex schema each).</summary>
    public static IReadOnlyList<LookupTable> DefaultLookups { get; } =
    [
        Table("lookup-currencies", "Currencies", [],
            Row("CZK", "Czech koruna", "Česká koruna"),
            Row("EUR", "Euro", "Euro"),
            Row("USD", "US dollar", "Americký dolar"),
            Row("GBP", "Pound sterling", "Britská libra"),
            Row("CHF", "Swiss franc", "Švýcarský frank"),
            Row("PLN", "Polish zloty", "Polský zlotý")),
        Table("lookup-units", "Units", [],
            Row("ks", "piece", "kus"),
            Row("h", "hour", "hodina"),
            Row("den", "day", "den"),
            Row("měs", "month", "měsíc"),
            Row("kg", "kilogram", "kilogram"),
            Row("m", "metre", "metr"),
            Row("m2", "square metre", "metr čtvereční"),
            Row("l", "litre", "litr"),
            Row("km", "kilometre", "kilometr"),
            Row("bal", "package", "balení")),
        Table("lookup-countries", "Countries", [],
            Row("CZ", "Czechia", "Česko"),
            Row("SK", "Slovakia", "Slovensko"),
            Row("DE", "Germany", "Německo"),
            Row("AT", "Austria", "Rakousko"),
            Row("PL", "Poland", "Polsko"),
            Row("HU", "Hungary", "Maďarsko"),
            Row("GB", "United Kingdom", "Spojené království"),
            Row("US", "United States", "Spojené státy")),
        Table("lookup-contact-types", "Contact types", [],
            Row("mobile", "Mobile", "Mobil"),
            Row("work", "Work", "Pracovní"),
            Row("home", "Home", "Domácí"),
            Row("personal", "Personal", "Osobní"),
            Row("fax", "Fax", "Fax"),
            Row("other", "Other", "Jiný")),
        Table("lookup-positions", "Positions", [],
            Row("ceo", "Managing director", "Jednatel"),
            Row("director", "Director", "Ředitel"),
            Row("board", "Board member", "Člen představenstva"),
            Row("supervisory", "Supervisory board member", "Člen dozorčí rady"),
            Row("procurator", "Authorised officer", "Prokurista"),
            Row("owner", "Owner", "Majitel"),
            Row("partner", "Partner (shareholder)", "Společník"),
            Row("manager", "Manager", "Vedoucí"),
            Row("purchasing", "Purchasing manager", "Nákupčí"),
            Row("sales", "Sales representative", "Obchodní zástupce"),
            Row("accountant", "Accountant", "Účetní"),
            Row("assistant", "Assistant", "Asistent"),
            Row("employee", "Employee", "Zaměstnanec"),
            Row("contact", "Contact person", "Kontaktní osoba")),
        Table("lookup-address-types", "Address types", [],
            Row("permanent", "Permanent residence", "Trvalé bydliště"),
            Row("mailing", "Mailing address", "Korespondenční adresa"),
            Row("work", "Work", "Pracovní"),
            Row("registered", "Registered office", "Sídlo"),
            Row("branch", "Branch", "Provozovna"),
            Row("cottage", "Cottage", "Chata"),
            Row("invoicing", "Invoicing address", "Fakturační adresa")),
        Table("lookup-vat-rates", "VAT rates", [new LookupColumn { Code = "rate", Type = StructureFieldType.Number, Name = Name("Rate (%)") }],
            Row("21", "Basic rate", "Základní sazba", ("rate", "21")),
            Row("12", "Reduced rate", "Snížená sazba", ("rate", "12")),
            Row("0", "Exempt", "Osvobozeno", ("rate", "0"))),
        PostalCodes.Table,
    ];

    /// <inheritdoc />
    public Task<LookupTable> GetAsync(string name, CancellationToken ct = default)
    {
        lock (gate)
        {
            return Task.FromResult(Tables().GetValueOrDefault(name) ?? throw new UnknownLookupException(name));
        }
    }

    /// <inheritdoc />
    public Task<LookupRow> SaveAsync(string name, LookupRow row, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        lock (gate)
        {
            var table = Tables().GetValueOrDefault(name) ?? throw new UnknownLookupException(name);
            var saved = new LookupRow { Id = row.Id ?? Guid.NewGuid().ToString("N"), Values = row.Values, Localized = row.Localized, IsActive = row.IsActive };
            var rows = table.Rows.ToList();
            var index = rows.FindIndex(r => r.Id == saved.Id);
            if (index >= 0)
            {
                rows[index] = saved;
            }
            else
            {
                rows.Add(saved);
            }

            tables![name] = new LookupTable { Name = table.Name, Label = table.Label, Columns = table.Columns, Rows = rows };
            return Task.FromResult(saved);
        }
    }

    private Dictionary<string, LookupTable> Tables() => tables ??=
        (options.Value.Lookups is { Count: > 0 } configured ? configured : DefaultLookups).ToDictionary(
            t => t.Name,
            t => new LookupTable
            {
                Name = t.Name,
                Label = t.Label,
                Columns = t.Columns,
                Rows = t.Rows.Select((r, i) => r.Id is null
                    ? new LookupRow { Id = $"{t.Name}-{i + 1}", Values = r.Values, Localized = r.Localized, IsActive = r.IsActive }
                    : r).ToList(),
            },
            StringComparer.Ordinal);

    private static LookupTable Table(string name, string label, LookupColumn[] extra, params LookupRow[] rows) => new()
    {
        Name = name,
        Label = Name(label),
        Columns =
        [
            new LookupColumn { Code = "code", Type = StructureFieldType.Text, IsRequired = true, IsUnique = true, Name = Name("Code") },
            new LookupColumn { Code = "description", Type = StructureFieldType.Text, IsLocalized = true, IsRequired = true, Name = Name("Description") },
            .. extra,
        ],
        Rows = rows,
    };

    private static LookupRow Row(string code, string en, string cs, params (string Column, string Value)[] values) => new()
    {
        Values = new Dictionary<string, string>(values.ToDictionary(v => v.Column, v => v.Value)) { ["code"] = code },
        Localized = new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["description"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["en"] = en, ["cs"] = cs },
        },
    };

    private static Dictionary<string, string> Name(string en) => new(StringComparer.OrdinalIgnoreCase) { ["en"] = en };
}
