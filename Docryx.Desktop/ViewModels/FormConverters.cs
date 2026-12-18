using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Docryx.Desktop.ViewModels;

/// <summary>Small value converters of the generated form.</summary>
public static class FormConverters
{
    /// <summary>Minimum height of a text editor: taller when multi-line.</summary>
    public static IValueConverter MultilineHeight { get; } =
        new FuncValueConverter<bool, double>(multiline => multiline ? 72 : 0);

    /// <summary>Numbers right-aligned, other values left-aligned.</summary>
    public static IValueConverter NumberAlignment { get; } =
        new FuncValueConverter<bool, TextAlignment>(number => number ? TextAlignment.Right : TextAlignment.Left);

    /// <summary>Bold label for computed (read-only) values such as totals.</summary>
    public static IValueConverter Bold { get; } =
        new FuncValueConverter<bool, FontWeight>(bold => bold ? FontWeight.SemiBold : FontWeight.Normal);
}
