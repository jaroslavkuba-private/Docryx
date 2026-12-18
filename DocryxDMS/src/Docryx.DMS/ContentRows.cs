using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using MongoDB.Bson;

namespace Docryx.DMS;

/// <summary>
/// Decides where content goes and turns text content into the <c>Content</c> value of a row of a
/// content table (and back). Every data dictionary names a content table (a MongoDB collection,
/// e.g. <c>dms_invoices</c>):
/// <list type="bullet">
/// <item><b>Text</b> (JSON, Markdown, plain text, source code, XML, …) is a row with two columns:
/// <c>_id</c> (the content id, which is also the id of the Squidex metadata entry of the version
/// that added it) and <c>Content</c>. JSON is stored as a MongoDB document, so it can be queried;
/// other text as a string.</item>
/// <item><b>Binary</b> content (PDF, Word, images, …) goes to the GridFS bucket with the same name
/// (collections <c>&lt;table&gt;.files</c> and <c>&lt;table&gt;.chunks</c>), file id = content id.
/// Text over <see cref="MaxBytes"/> or not valid UTF-8 goes there too.</item>
/// </list>
/// The format is in the metadata (<c>contentMediaType</c>); where the content is, in
/// <c>contentStorage</c> and <c>contentLocation</c>. A row value is only used when it gives back
/// exactly the same bytes, so the SHA-256 in the metadata still matches; JSON that is not written
/// back the same way is kept as a string.
/// </summary>
public static class ContentRows
{
    /// <summary>Name of the content column.</summary>
    public const string ContentField = "Content";

    /// <summary>
    /// Largest content stored in a table row (MongoDB documents are limited to 16 MB); larger
    /// content goes to the GridFS bucket.
    /// </summary>
    public const int MaxBytes = 15 * 1024 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Whether <paramref name="name"/> can be a content table: letters, digits and <c>_</c>, at most
    /// 64 characters, and not one of the collections Docryx uses itself.
    /// </summary>
    public static bool IsValidTableName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 64 &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') &&
        !Reserved.Contains(name);

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "documents", "document_versions", "document_contents", "number_series_counters",
        "document_content.files", "document_content.chunks",
    };

    /// <summary><see cref="ContentInfo.Storage"/> of content in a table row.</summary>
    public const string TableStorage = "table";

    /// <summary><see cref="ContentInfo.Storage"/> of content in a GridFS bucket.</summary>
    public const string GridFsStorage = "gridfs";

    private static readonly HashSet<string> TextMediaTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/json", "application/xml", "application/yaml", "application/x-yaml", "application/toml",
        "application/javascript", "application/typescript", "application/sql", "application/x-sh",
        "application/x-httpd-php", "application/graphql", "application/x-ndjson",
    };

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".json", ".xml", ".yaml", ".yml", ".toml", ".ini", ".cfg", ".conf", ".csv", ".tsv",
        ".html", ".htm", ".css", ".scss", ".js", ".mjs", ".ts", ".tsx", ".jsx", ".cs", ".csproj", ".sln", ".slnx", ".axaml", ".xaml",
        ".resx", ".props", ".targets", ".py", ".java", ".kt", ".go", ".rs", ".c", ".h", ".cpp", ".hpp", ".sql", ".sh", ".ps1",
        ".bat", ".cmd", ".php", ".rb", ".swift", ".vue", ".svelte", ".graphql", ".proto", ".log", ".editorconfig", ".gitignore",
    };

    /// <summary>
    /// Whether content is text and belongs in a table row: a text media type (<c>text/*</c>, JSON,
    /// XML, YAML, source code, …) or, for an unknown type such as <c>application/octet-stream</c>,
    /// a text file name extension (<c>.md</c>, <c>.cs</c>, <c>.sql</c>, …).
    /// </summary>
    public static bool IsText(string? mediaType, string? fileName = null)
    {
        var type = (mediaType ?? string.Empty).Split(';')[0].Trim().ToLowerInvariant();
        if (type.StartsWith("text/", StringComparison.Ordinal) || TextMediaTypes.Contains(type) ||
            type.EndsWith("+json", StringComparison.Ordinal) || type.EndsWith("+xml", StringComparison.Ordinal))
        {
            return true;
        }

        return type is "" or "application/octet-stream" && TextExtensions.Contains(Path.GetExtension(fileName ?? string.Empty));
    }

    /// <summary>
    /// The value for the <c>Content</c> column of text content: a document for JSON that is written
    /// back the same way, otherwise a string; null when the bytes are not valid UTF-8 (the content
    /// then goes to the bucket).
    /// </summary>
    public static BsonValue? Encode(byte[] bytes, string? mediaType)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var type = (mediaType ?? string.Empty).Split(';')[0].Trim().ToLowerInvariant();
        var isJson = type == "application/json" || type.EndsWith("+json", StringComparison.Ordinal);
        if (isJson && TryJson(bytes) is { } json && Decode(json).AsSpan().SequenceEqual(bytes))
        {
            return json;
        }

        return TryText(bytes);
    }

    /// <summary>The bytes of a <c>Content</c> value written by <see cref="Encode"/>.</summary>
    public static byte[] Decode(BsonValue value) => value switch
    {
        BsonDocument or BsonArray => Encoding.UTF8.GetBytes(ToJson(value)!.ToJsonString(WriteOptions)),
        BsonString s => Encoding.UTF8.GetBytes(s.Value),
        _ => throw new InvalidOperationException($"Unexpected content value of type {value.BsonType}."),
    };

    private static BsonString? TryText(byte[] bytes)
    {
        try
        {
            var text = StrictUtf8.GetString(bytes);
            return Encoding.UTF8.GetBytes(text).AsSpan().SequenceEqual(bytes) ? new BsonString(text) : null;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static BsonValue? TryJson(byte[] bytes)
    {
        try
        {
            return JsonNode.Parse(bytes) is JsonObject or JsonArray ? ToBson(JsonNode.Parse(bytes)) : null;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (FormatException)
        {
            return null;
        }
        catch (OverflowException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            // e.g. a property name used twice
            return null;
        }
    }

    // Numbers become Decimal128, which keeps the written decimal places (2420.00 stays 2420.00).
    private static BsonValue ToBson(JsonNode? node) => node switch
    {
        null => BsonNull.Value,
        JsonObject o => new BsonDocument(o.Select(p => new BsonElement(p.Key, ToBson(p.Value)))),
        JsonArray a => new BsonArray(a.Select(ToBson)),
        JsonValue v => v.GetValueKind() switch
        {
            JsonValueKind.String => new BsonString(v.GetValue<string>()),
            JsonValueKind.True => BsonBoolean.True,
            JsonValueKind.False => BsonBoolean.False,
            JsonValueKind.Number => new BsonDecimal128(decimal.Parse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture)),
            _ => BsonNull.Value,
        },
        _ => throw new FormatException(),
    };

    private static JsonNode? ToJson(BsonValue value) => value switch
    {
        BsonNull => null,
        BsonDocument d => new JsonObject(d.Select(e => KeyValuePair.Create(e.Name, ToJson(e.Value)))),
        BsonArray a => new JsonArray(a.Select(ToJson).ToArray()),
        BsonString s => JsonValue.Create(s.Value),
        BsonBoolean b => JsonValue.Create(b.Value),
        BsonDecimal128 n => JsonValue.Create(Decimal128.ToDecimal(n.Value)),
        _ => JsonValue.Create(value.ToString()),
    };
}
