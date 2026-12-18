using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Docryx.Desktop.ViewModels;

namespace Docryx.Desktop.Views;

/// <summary>Generic lookup window (číselník): search, sort and pick an entry of any lookup list.</summary>
public partial class LookupWindow : Window
{
    /// <summary>Creates the window.</summary>
    public LookupWindow()
    {
        InitializeComponent();

        // Typing goes to the search box; arrows move in the list and Enter picks, without leaving the box.
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        List.DoubleTapped += (_, _) => Model?.ChooseCommand.Execute(null);
        Opened += (_, _) => SearchBox.Focus();
    }

    private LookupViewModel? Model => DataContext as LookupViewModel;

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Model is { } lookup)
        {
            lookup.CloseRequested += result => Close(result);
        }
    }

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

        if (e.Key == Key.Escape)
        {
            lookup.CancelCommand.Execute(null);
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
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
                lookup.ChooseCommand.Execute(null);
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
