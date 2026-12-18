using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using MongoDB.Bson;

namespace Docryx.DMS;

/// <summary>
/// Turns content bytes into the <c>Content</c> value of a row of a content table (and back).
/// A content table is the MongoDB collection named by a data dictionary; each row has only two
/// columns: <c>_id</c> (the content id, which is also the id of the Squidex metadata entry of
/// the version that added it) and <c>Content</c>. The format of the content is in the metadata
/// (<c>contentMediaType</c>), so the table holds anything:
/// <list type="bullet">
/// <item>JSON (<c>application/json</c>, <c>*+json</c>) as a MongoDB document, so it can be queried;</item>
/// <item>text (<c>text/*</c> such as Markdown or plain text, XML) as a string;</item>
/// <item>everything else (PDF, images, …) as binary data.</item>
/// </list>
/// A value is only used when it gives back exactly the same bytes, so the SHA-256 in the metadata
/// still matches; otherwise the next simpler form is used (JSON → text → binary).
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

    /// <summary>The value for the <c>Content</c> column (see the class description).</summary>
    public static BsonValue Encode(byte[] bytes, string? mediaType)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var type = (mediaType ?? string.Empty).Split(';')[0].Trim().ToLowerInvariant();
        var isJson = type == "application/json" || type.EndsWith("+json", StringComparison.Ordinal);
        var isText = isJson || type.StartsWith("text/", StringComparison.Ordinal) ||
            type is "application/xml" or "application/x-yaml" or "application/yaml" || type.EndsWith("+xml", StringComparison.Ordinal);

        if (isJson && TryJson(bytes) is { } json && Decode(json).AsSpan().SequenceEqual(bytes))
        {
            return json;
        }

        if (isText && TryText(bytes) is { } text)
        {
            return text;
        }

        return new BsonBinaryData(bytes);
    }

    /// <summary>The bytes of a <c>Content</c> value written by <see cref="Encode"/>.</summary>
    public static byte[] Decode(BsonValue value) => value switch
    {
        BsonDocument or BsonArray => Encoding.UTF8.GetBytes(ToJson(value)!.ToJsonString(WriteOptions)),
        BsonString s => Encoding.UTF8.GetBytes(s.Value),
        BsonBinaryData b => b.Bytes,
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
