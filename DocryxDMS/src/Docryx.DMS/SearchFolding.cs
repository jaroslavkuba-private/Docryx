using System.Globalization;
using System.Text;

namespace Docryx.DMS;

/// <summary>
/// Folds text for searching: lower case without diacritics, so "potreby" finds "potřeby"
/// and "SKODA" finds "Škoda".
/// </summary>
public static class SearchFolding
{
    /// <summary>Lower-case text without diacritics and with single spaces.</summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return string.Join(' ', builder.ToString().Normalize(NormalizationForm.FormC)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>The search key of a document: folded title and keywords, one per line.</summary>
    public static string Key(string title, IEnumerable<string> keywords) =>
        string.Join('\n', new[] { title }.Concat(keywords).Select(Fold));

    /// <summary>Whether the document's title or a keyword contains <paramref name="search"/> (folded).</summary>
    public static bool Matches(string title, IEnumerable<string> keywords, string? search) =>
        string.IsNullOrWhiteSpace(search) || Key(title, keywords).Contains(Fold(search), StringComparison.Ordinal);
}
