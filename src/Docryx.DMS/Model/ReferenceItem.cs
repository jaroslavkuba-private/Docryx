using System.Globalization;

namespace Docryx.DMS.Model;

/// <summary>
/// An entry of a reference list maintained in Squidex, such as a document type or a metadata field.
/// The code is language-neutral and stored with documents; the name is localized.
/// </summary>
public sealed class ReferenceItem
{
    /// <summary>Stable, language-neutral code, e.g. <c>contract</c>. Never rename a code in use.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Localized display names: language code (e.g. <c>en</c>, <c>cs</c>) → text.</summary>
    public Dictionary<string, string> Name { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Position in lists (ascending).</summary>
    public int SortOrder { get; set; }

    /// <summary>Inactive entries are kept for existing documents but cannot be chosen for new ones.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Display name in the current UI culture.</summary>
    public string DisplayName => GetName();

    /// <summary>Display name for <paramref name="culture"/> (falls back to the master language, then the code).</summary>
    public string GetName(CultureInfo? culture = null, string? masterLanguage = null) =>
        Localization.Resolve(Name, culture, masterLanguage) ?? Code;

    /// <inheritdoc />
    public override string ToString() => DisplayName;

    /// <summary>Convenience factory with English and Czech names.</summary>
    public static ReferenceItem Create(string code, int sortOrder, string en, string cs) => new()
    {
        Code = code,
        SortOrder = sortOrder,
        Name = new(StringComparer.OrdinalIgnoreCase) { ["en"] = en, ["cs"] = cs },
    };
}
