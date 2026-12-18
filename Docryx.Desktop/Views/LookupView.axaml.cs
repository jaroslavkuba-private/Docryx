using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Docryx.Desktop.ViewModels;

namespace Docryx.Desktop.Views;

/// <summary>Generic lookup list: search, sort, pick, add, correct and hide entries.</summary>
public partial class LookupView : UserControl
{
    /// <summary>Creates the view.</summary>
    public LookupView()
    {
        InitializeComponent();

        // Typing goes to the search box; arrows move in the list and Enter picks, without leaving the box.
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        List.DoubleTapped += (_, _) => Model?.Activate();
    }

    private LookupViewModel? Model => DataContext as LookupViewModel;

    /// <summary>Moves the keyboard focus to the search box.</summary>
    public void FocusSearch() => SearchBox.Focus();

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (Model is not { } lookup)
        {
            return;
        }

        // In the editor Enter saves the entry and Esc returns to the list.
        if (lookup.IsEditing)
        {
            if (e.Key == Key.Enter)
            {
                lookup.SaveEntryCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                lookup.CancelEditCommand.Execute(null);
                e.Handled = true;
                SearchBox.Focus();
            }

            return;
        }

        switch (e.Key)
        {
            case Key.Escape when lookup.CanPick:
                lookup.CancelCommand.Execute(null);
                break;
            case Key.Down:
                lookup.Move(1);
                break;
            case Key.Up:
                lookup.Move(-1);
                break;
            case Key.PageDown:
                lookup.Move(10);
                break;
            case Key.PageUp:
                lookup.Move(-10);
                break;
            case Key.Enter:
                lookup.Activate();
                break;
            default:
                return;
        }

        if (List.SelectedItem is { } item)
        {
            List.ScrollIntoView(item);
        }

        e.Handled = true;
    }
}
