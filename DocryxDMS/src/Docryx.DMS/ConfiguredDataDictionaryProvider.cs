using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;
using Microsoft.Extensions.Options;

namespace Docryx.DMS;

/// <summary>
/// Data dictionaries from configuration (<see cref="DmsOptions.DataDictionaries"/>), falling back to
/// the built-in starter dictionaries. Used for tests and the offline demo; production reads the
/// schema definitions from Squidex. The starter dictionaries match DocryxDMS/squidex/dictionaries.
/// </summary>
public sealed class ConfiguredDataDictionaryProvider(IOptions<DmsOptions> options) : IDataDictionaryProvider
{
    private const MetadataFieldType T = MetadataFieldType.Text;
    private const MetadataFieldType N = MetadataFieldType.Number;
    private const MetadataFieldType D = MetadataFieldType.Date;

    /// <summary>Starter data dictionaries (one Squidex schema each).</summary>
    public static IReadOnlyList<DataDictionary> DefaultDictionaries { get; } =
    [
        Dictionary("dms-invoices",
            ("number", T), ("partner", T), ("issue-date", D), ("taxable-date", D), ("due-date", D),
            ("amount", N), ("currency", T), ("variable-symbol", T), ("note", T)),
        Dictionary("dms-contracts",
            ("number", T), ("partner", T), ("issue-date", D), ("valid-from", D), ("valid-to", D),
            ("amount", N), ("currency", T), ("note", T)),
        Dictionary("dms-bank-statements",
            ("account-number", T), ("period-from", D), ("period-to", D), ("note", T)),
        Dictionary("dms-hr",
            ("employee", T), ("issue-date", D), ("note", T)),
        Dictionary("dms-general",
            ("number", T), ("partner", T), ("subject", T), ("issue-date", D), ("note", T)),
        new DataDictionary { Name = "document-metadata", Fields = [], AllowsFreeValues = true, ContentTable = "document_metadata" },
    ];

    /// <inheritdoc />
    public Task<DataDictionary> GetAsync(string name, CancellationToken ct = default)
    {
        var all = options.Value.DataDictionaries.Count > 0 ? options.Value.DataDictionaries : DefaultDictionaries;
        return Task.FromResult(all.FirstOrDefault(d => d.Name == name) ?? throw new UnknownDataDictionaryException(name));
    }

    private static DataDictionary Dictionary(string name, params (string Code, MetadataFieldType Type)[] fields) => new()
    {
        Name = name,
        Fields = fields.Select(f => new MetadataFieldDefinition { Code = f.Code, Type = f.Type }).ToList(),
        AllowsFreeValues = true,
        ContentTable = name.Replace('-', '_'),
    };
}
