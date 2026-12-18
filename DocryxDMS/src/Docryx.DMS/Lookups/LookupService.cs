using System.Globalization;
using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;
using Docryx.DMS.Structures;

namespace Docryx.DMS.Lookups;

/// <summary>
/// Lookup lists for the UI. Column labels are localized from the structure field labels (Squidex
/// list <c>structure-fields</c>, by <c>&lt;schema&gt;:&lt;column&gt;</c> for one list or by column name for
/// all lists), falling back to the schema's own labels. Entries
/// can be added, corrected and hidden; they are never deleted, because documents keep the values
/// they were saved with.
/// </summary>
public sealed class LookupService(ILookupProvider lookups, IReferenceDataProvider reference)
{
    /// <summary>The lookup list <paramref name="name"/> with localized column labels (hidden entries included).</summary>
    /// <exception cref="UnknownLookupException">No such schema exists.</exception>
    public async Task<LookupTable> GetAsync(string name, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var table = await lookups.GetAsync(name.Trim(), ct);
        var labels = (await reference.GetStructureFieldsAsync(ct))
            .Where(f => f.IsActive)
            .GroupBy(f => f.Code, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.Ordinal);

        return new LookupTable
        {
            Name = table.Name,
            Label = table.Label,
            Rows = table.Rows,
            Columns = table.Columns.Select(c => (labels.GetValueOrDefault($"{table.Name}:{c.Code}") ?? labels.GetValueOrDefault(c.Code)) is { Count: > 0 } label
                ? new LookupColumn { Code = c.Code, Type = c.Type, IsLocalized = c.IsLocalized, IsRequired = c.IsRequired, IsUnique = c.IsUnique, Name = label }
                : c).ToList(),
        };
    }

    /// <summary>
    /// Adds or corrects an entry. <paramref name="input"/> holds the text of each column as typed in
    /// <paramref name="culture"/> (numbers like <c>1 200,5</c>, dates like <c>18.12.2026</c>); localized
    /// columns are set for the language of <paramref name="culture"/> and keep their other translations.
    /// Returns the list after the change.
    /// </summary>
    /// <exception cref="LookupEntryException">A value is missing, invalid, or the code is used by another entry.</exception>
    public async Task<LookupTable> SaveAsync(
        string name, LookupRow? existing, IReadOnlyDictionary<string, string?> input, bool isActive, CultureInfo? culture = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        culture ??= CultureInfo.CurrentUICulture;
        var table = await lookups.GetAsync(name.Trim(), ct);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var localized = new Dictionary<string, IReadOnlyDictionary<string, string>>(existing?.Localized ?? new Dictionary<string, IReadOnlyDictionary<string, string>>(), StringComparer.Ordinal);
        var language = culture.TwoLetterISOLanguageName;

        foreach (var column in table.Columns)
        {
            var text = input.GetValueOrDefault(column.Code)?.Trim();
            if (column.IsLocalized)
            {
                var texts = new Dictionary<string, string>(localized.GetValueOrDefault(column.Code) ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
                if (string.IsNullOrEmpty(text))
                {
                    texts.Remove(language);
                }
                else
                {
                    texts[language] = text;
                }

                if (column.IsRequired && texts.Count == 0)
                {
                    throw new LookupEntryException(column, LookupEntryProblem.Required);
                }

                localized[column.Code] = texts;
                continue;
            }

            string? value;
            try
            {
                value = MetadataValues.Normalize(MetadataType(column.Type), column.Code, text, culture);
            }
            catch (MetadataValueException)
            {
                throw new LookupEntryException(column, LookupEntryProblem.InvalidValue, text);
            }

            if (value is null)
            {
                if (column.IsRequired || column.Code == LookupTable.CodeColumn)
                {
                    throw new LookupEntryException(column, LookupEntryProblem.Required);
                }

                continue;
            }

            if (column.IsUnique &&
                table.Rows.Any(r => r.Id != existing?.Id && string.Equals(r.Get(column.Code), value, StringComparison.OrdinalIgnoreCase)))
            {
                throw new LookupEntryException(column, LookupEntryProblem.DuplicateCode, value);
            }

            values[column.Code] = value;
        }

        await lookups.SaveAsync(table.Name, new LookupRow { Id = existing?.Id, Values = values, Localized = localized, IsActive = isActive }, ct);
        return await GetAsync(table.Name, ct);
    }

    /// <summary>Hides an entry (no longer offered) or shows it again.</summary>
    public async Task<LookupTable> SetActiveAsync(string name, LookupRow row, bool isActive, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        await lookups.SaveAsync(name.Trim(), new LookupRow { Id = row.Id, Values = row.Values, Localized = row.Localized, IsActive = isActive }, ct);
        return await GetAsync(name, ct);
    }

    private static MetadataFieldType MetadataType(StructureFieldType type) => type switch
    {
        StructureFieldType.Number => MetadataFieldType.Number,
        StructureFieldType.Date => MetadataFieldType.Date,
        StructureFieldType.Boolean => MetadataFieldType.Boolean,
        _ => MetadataFieldType.Text,
    };
}
