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

    /// <summary>Starter structures (one Squidex schema each).</summary>
    public static IReadOnlyList<ContentStructure> DefaultStructures { get; } =
    [
        new ContentStructure
        {
            Name = "struct-invoice",
            Label = new Dictionary<string, string> { ["en"] = "Invoice with items" },
            Fields =
            [
                new StructureField { Code = "number", Type = T, MetadataField = "number" },
                new StructureField { Code = "partner", Type = T, IsRequired = true, MetadataField = "partner" },
                new StructureField { Code = "partnerId", Type = T },
                new StructureField { Code = "partnerVatId", Type = T },
                new StructureField { Code = "partnerAddress", Type = T, IsMultiline = true },
                new StructureField { Code = "issueDate", Type = D, IsRequired = true, MetadataField = "issue-date" },
                new StructureField { Code = "taxableDate", Type = D, MetadataField = "taxable-date" },
                new StructureField { Code = "dueDate", Type = D, IsRequired = true, MetadataField = "due-date" },
                new StructureField { Code = "variableSymbol", Type = T, MetadataField = "variable-symbol" },
                new StructureField { Code = "currency", Type = T, IsRequired = true, AllowedValues = ["CZK", "EUR", "USD"], DefaultValue = "CZK", MetadataField = "currency" },
                new StructureField
                {
                    Code = "items",
                    Type = StructureFieldType.Collection,
                    IsRequired = true,
                    Fields =
                    [
                        new StructureField { Code = "description", Type = T, IsRequired = true },
                        new StructureField { Code = "quantity", Type = N, IsRequired = true, DefaultValue = "1", Decimals = 3, Digits = 10 },
                        new StructureField { Code = "unit", Type = T, DefaultValue = "ks" },
                        new StructureField { Code = "unitPrice", Type = N, IsRequired = true, Decimals = 2, Digits = 12 },
                        new StructureField { Code = "vatRate", Type = N, MinValue = 0, MaxValue = 100, DefaultValue = "21", Decimals = 0, Digits = 3 },
                        new StructureField { Code = "amount", Type = N, Formula = "quantity * unitPrice", Decimals = 2, Digits = 14 },
                        new StructureField { Code = "vat", Type = N, Formula = "amount * vatRate / 100", Decimals = 2, Digits = 14 },
                        new StructureField { Code = "total", Type = N, Formula = "amount + vat", Decimals = 2, Digits = 14 },
                    ],
                },
                new StructureField { Code = "amount", Type = N, Formula = "sum(items.amount)", Decimals = 2, Digits = 14 },
                new StructureField { Code = "vat", Type = N, Formula = "sum(items.vat)", Decimals = 2, Digits = 14 },
                new StructureField { Code = "total", Type = N, Formula = "sum(items.total)", MetadataField = "amount", Decimals = 2, Digits = 14 },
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
