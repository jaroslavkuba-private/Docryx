using System.Reflection;
using Docryx.DMS.Structures;

namespace Docryx.DMS.Lookups;

/// <summary>
/// Lookup list of all Czech postal codes (PSČ) with the part of the municipality (část obce), the
/// municipality (obec), district (okres) and region (kraj). One postal code serves several places, so
/// the code is not unique. The data come from DocryxDMS/squidex/lookups/lookup-postal-codes.csv
/// (built from the RÚIAN address points of ČÚZK, CC BY 4.0), which is embedded here for the offline
/// demo and imported into Squidex by deploy/import-squidex.ps1.
/// </summary>
public static class PostalCodes
{
    /// <summary>Name of the Squidex schema.</summary>
    public const string Name = "lookup-postal-codes";

    /// <summary>Columns of the CSV file in order (semicolon separated, UTF-8, header row).</summary>
    public static IReadOnlyList<string> CsvColumns { get; } = ["code", "description", "municipality", "district", "region"];

    private static readonly Lazy<LookupTable> Lazy = new(Load);

    /// <summary>The list (loaded on first use).</summary>
    public static LookupTable Table => Lazy.Value;

    /// <summary>Reads the CSV format: header row, then <c>code;description;municipality;district;region</c>.</summary>
    public static IReadOnlyList<LookupRow> Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var rows = new List<LookupRow>();
        _ = reader.ReadLine(); // header
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var cells = line.Split(';');
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < CsvColumns.Count && i < cells.Length; i++)
            {
                if (cells[i].Trim() is { Length: > 0 } value)
                {
                    values[CsvColumns[i]] = value;
                }
            }

            rows.Add(new LookupRow { Values = values });
        }

        return rows;
    }

    private static LookupTable Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Docryx.DMS.Lookups.lookup-postal-codes.csv")
            ?? throw new InvalidOperationException("The embedded postal code list is missing.");
        using var reader = new StreamReader(stream);
        return new LookupTable
        {
            Name = Name,
            Label = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["en"] = "Postal codes" },
            Columns =
            [
                new LookupColumn { Code = "code", Type = StructureFieldType.Text, IsRequired = true, Name = En("Postal code") },
                new LookupColumn { Code = "description", Type = StructureFieldType.Text, IsRequired = true, Name = En("Part of municipality") },
                new LookupColumn { Code = "municipality", Type = StructureFieldType.Text, Name = En("Municipality") },
                new LookupColumn { Code = "district", Type = StructureFieldType.Text, Name = En("District") },
                new LookupColumn { Code = "region", Type = StructureFieldType.Text, Name = En("Region") },
            ],
            Rows = Parse(reader),
        };
    }

    private static Dictionary<string, string> En(string text) => new(StringComparer.OrdinalIgnoreCase) { ["en"] = text };
}
