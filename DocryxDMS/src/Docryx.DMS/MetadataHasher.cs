using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Docryx.DMS.Model;

namespace Docryx.DMS;

/// <summary>
/// Computes the integrity hash of a metadata entry. The hash covers every field except the
/// store-assigned <see cref="MetadataEntry.Id"/> and the hash itself, in a fixed, canonical
/// order, so any later modification of a stored entry is detectable.
/// </summary>
public static class MetadataHasher
{
    /// <summary>Returns the lower-case hex SHA-256 of the entry's canonical form.</summary>
    public static string Compute(MetadataEntry entry)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("documentId", entry.DocumentId);
            w.WriteNumber("versionNumber", entry.VersionNumber);
            w.WriteString("action", entry.Action.ToString());
            w.WriteString("occurredAt", Format(entry.OccurredAt));
            w.WriteString("actorId", entry.ActorId);
            w.WriteString("actorName", entry.ActorName);
            w.WriteString("reason", entry.Reason ?? string.Empty);
            w.WriteStartArray("changedFields");
            foreach (var field in entry.ChangedFields)
            {
                w.WriteStringValue(field);
            }

            w.WriteEndArray();
            w.WriteString("title", entry.Title);
            w.WriteString("documentType", entry.DocumentType);
            w.WriteString("contentId", entry.Content.ContentId);
            w.WriteString("contentFileName", entry.Content.FileName);
            w.WriteString("contentMediaType", entry.Content.MediaType);
            w.WriteNumber("contentLength", entry.Content.Length);
            w.WriteString("contentSha256", entry.Content.Sha256);
            w.WriteStartObject("values");
            foreach (var (key, value) in entry.Values.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                w.WriteString(key, value);
            }

            w.WriteEndObject();
            w.WriteBoolean("isDeleted", entry.IsDeleted);
            w.WriteString("createdAt", Format(entry.CreatedAt));
            w.WriteString("createdBy", entry.CreatedBy);
            w.WriteString("modifiedAt", Format(entry.ModifiedAt));
            w.WriteString("modifiedBy", entry.ModifiedBy);
            w.WriteString("deletedAt", entry.DeletedAt is { } deletedAt ? Format(deletedAt) : string.Empty);
            w.WriteString("deletedBy", entry.DeletedBy ?? string.Empty);

            // Written only when set, so entries from before content tables, folders and tags keep their hash.
            if (!string.IsNullOrEmpty(entry.Content.Storage))
            {
                w.WriteString("contentStorage", entry.Content.Storage);
            }

            if (!string.IsNullOrEmpty(entry.Content.Location))
            {
                w.WriteString("contentLocation", entry.Content.Location);
            }

            if (!string.IsNullOrEmpty(entry.FolderId))
            {
                w.WriteString("folderId", entry.FolderId);
            }

            if (entry.Keywords.Count > 0)
            {
                w.WriteStartArray("tags");
                foreach (var tag in entry.Keywords)
                {
                    w.WriteStringValue(tag);
                }

                w.WriteEndArray();
            }

            // Likewise written only when a number was issued.
            if (!string.IsNullOrEmpty(entry.DocumentNumber))
            {
                w.WriteString("documentNumber", entry.DocumentNumber);
                w.WriteString("numberSeries", entry.NumberSeries ?? string.Empty);
            }

            if (entry.Access.Count > 0)
            {
                w.WriteStartArray("access");
                foreach (var a in entry.Access)
                {
                    w.WriteStringValue(global::Docryx.AD.Access.AccessEntries.ToCanonical(a));
                }

                w.WriteEndArray();
            }
            w.WriteEndObject();
        }

        return Convert.ToHexStringLower(SHA256.HashData(buffer.ToArray()));
    }

    private static string Format(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>Truncates a time to whole seconds (UTC), the precision used for hashing and storage.</summary>
    public static DateTimeOffset Normalize(DateTimeOffset time)
    {
        var utc = time.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
    }
}
