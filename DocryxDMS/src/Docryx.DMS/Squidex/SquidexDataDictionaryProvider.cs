using Docryx.DMS.Abstractions;
using Docryx.DMS.Model;
using Microsoft.Extensions.Options;
using global::Squidex.ClientLibrary;

namespace Docryx.DMS.Squidex;

/// <summary>
/// Reads data dictionaries from Squidex schema definitions: every schema field that is not a
/// base field (<see cref="MetadataBaseFields"/>) and has a supported type (String, Number,
/// DateTime, Boolean) is a dictionary field. Definitions are cached for
/// <see cref="SquidexMetadataOptions.ReferenceCacheDuration"/>.
/// The service client needs permission to read schemas (Squidex role Developer or Owner).
/// </summary>
public sealed class SquidexDataDictionaryProvider(
    SquidexClientFactory factory,
    IOptions<SquidexMetadataOptions> options,
    TimeProvider? clock = null) : IDataDictionaryProvider
{
    private readonly SquidexMetadataOptions options = options.Value;
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly Dictionary<string, (DateTimeOffset LoadedAt, DataDictionary Dictionary)> cache = [];
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <inheritdoc />
    public async Task<DataDictionary> GetAsync(string name, CancellationToken ct = default)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (cache.TryGetValue(name, out var cached) && clock.GetUtcNow() - cached.LoadedAt < options.ReferenceCacheDuration)
            {
                return cached.Dictionary;
            }

            SchemaDto schema;
            try
            {
                schema = await factory.Client.Schemas.GetSchemaAsync(name, ct);
            }
            catch (SquidexException ex) when (ex.StatusCode == 404)
            {
                throw new UnknownDataDictionaryException(name);
            }

            var dictionary = ToDictionary(schema);
            cache[name] = (clock.GetUtcNow(), dictionary);
            return dictionary;
        }
        finally
        {
            gate.Release();
        }
    }

    internal static DataDictionary ToDictionary(SchemaDto schema) => new()
    {
        Name = schema.Name,
        AllowsFreeValues = schema.Fields.Any(f => f.Name == "values" && f.Properties is JsonFieldPropertiesDto),
        ContentTable = TableOf(schema),
        Fields = schema.Fields
            .Where(f => !MetadataBaseFields.Names.Contains(f.Name) && !f.IsHidden)
            .Select(f => (Field: f, Type: TypeOf(f.Properties)))
            .Where(x => x.Type is not null)
            .Select(x => new MetadataFieldDefinition
            {
                Code = x.Field.Name,
                Type = x.Type!.Value,
                IsRequired = x.Field.Properties.IsRequired,
                Name = string.IsNullOrWhiteSpace(x.Field.Properties.Label)
                    ? new Dictionary<string, string>()
                    : new Dictionary<string, string> { [Localization.MasterLanguage] = x.Field.Properties.Label },
            })
            .ToList(),
    };

    /// <summary>The content table named by the schema tag <c>table:&lt;name&gt;</c>, or null.</summary>
    /// <exception cref="InvalidOperationException">The tag names an invalid table.</exception>
    internal static string? TableOf(SchemaDto schema)
    {
        var tag = schema.Properties?.Tags?.FirstOrDefault(t => t.StartsWith(DataDictionary.TableTag, StringComparison.OrdinalIgnoreCase));
        if (tag is null)
        {
            return null;
        }

        var name = tag[DataDictionary.TableTag.Length..].Trim();
        return ContentRows.IsValidTableName(name)
            ? name
            : throw new InvalidOperationException(
                $"Schema '{schema.Name}' names the content table '{name}', which is not valid (letters, digits and _ only, not a Docryx collection).");
    }

    private static MetadataFieldType? TypeOf(FieldPropertiesDto properties) => properties switch
    {
        StringFieldPropertiesDto => MetadataFieldType.Text,
        NumberFieldPropertiesDto => MetadataFieldType.Number,
        DateTimeFieldPropertiesDto => MetadataFieldType.Date,
        BooleanFieldPropertiesDto => MetadataFieldType.Boolean,
        _ => null,
    };
}
