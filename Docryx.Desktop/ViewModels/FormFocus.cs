using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace Docryx.Desktop.ViewModels;

/// <summary>
/// Attached property that moves the keyboard focus to an editor when it appears, e.g. to the first
/// cell of an item the user has just added, so typing can continue without the mouse.
/// </summary>
public static class FormFocus
{
    /// <summary>When true, the control takes the focus once it is attached to the visual tree.</summary>
    public static readonly AttachedProperty<bool> OnLoadProperty =
        AvaloniaProperty.RegisterAttached<InputElement, bool>("OnLoad", typeof(FormFocus));

    static FormFocus() => OnLoadProperty.Changed.AddClassHandler<InputElement>((control, e) =>
    {
        if (e.NewValue is true)
        {
            if (TopLevel.GetTopLevel(control) is not null)
            {
                control.Focus(NavigationMethod.Tab);
            }
            else
            {
                control.AttachedToVisualTree += Focus;
            }
        }
    });

    /// <summary>Gets the value.</summary>
    public static bool GetOnLoad(InputElement element) => element.GetValue(OnLoadProperty);

    /// <summary>Sets the value.</summary>
    public static void SetOnLoad(InputElement element, bool value) => element.SetValue(OnLoadProperty, value);

    private static void Focus(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is InputElement control)
        {
            control.AttachedToVisualTree -= Focus;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => control.Focus(NavigationMethod.Tab));
        }
    }
}
