using System.Globalization;

namespace Docryx.DMS;

/// <summary>
/// Picks the best text from a language → text map (as stored in localized Squidex fields).
/// </summary>
public static class Localization
{
    /// <summary>
    /// Language used when no translation matches (should equal the Squidex app's master language).
    /// Set once at startup from <c>Dms:MasterLanguage</c>.
    /// </summary>
    public static string MasterLanguage { get; set; } = "en";

    /// <summary>
    /// Returns the text for <paramref name="culture"/> using this fallback chain:
    /// exact culture (e.g. <c>cs-CZ</c>) → its parent cultures (<c>cs</c>) →
    /// <paramref name="masterLanguage"/> (default <see cref="MasterLanguage"/>) → any non-empty text → null.
    /// </summary>
    public static string? Resolve(IReadOnlyDictionary<string, string>? texts, CultureInfo? culture = null, string? masterLanguage = null)
    {
        if (texts is null || texts.Count == 0)
        {
            return null;
        }

        for (var c = culture ?? CultureInfo.CurrentUICulture; !Equals(c, CultureInfo.InvariantCulture); c = c.Parent)
        {
            if (TryGet(texts, c.Name, out var text))
            {
                return text;
            }
        }

        if (TryGet(texts, masterLanguage ?? MasterLanguage, out var master))
        {
            return master;
        }

        return texts.Values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
    }

    private static bool TryGet(IReadOnlyDictionary<string, string> texts, string language, out string text)
    {
        // Keys may differ in case ("cs-CZ" vs "cs-cz"), so compare case-insensitively.
        foreach (var (key, value) in texts)
        {
            if (string.Equals(key, language, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(value))
            {
                text = value;
                return true;
            }
        }

        text = string.Empty;
        return false;
    }
}
