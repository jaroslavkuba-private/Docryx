using Avalonia.Controls;
using Docryx.Desktop.ViewModels;

namespace Docryx.Desktop.Views;

/// <summary>Generic lookup window (číselník): search, sort and pick an entry of any lookup list.</summary>
public partial class LookupWindow : Window
{
    /// <summary>Creates the window.</summary>
    public LookupWindow()
    {
        InitializeComponent();
        WindowPlacements.Track(this, nameof(LookupWindow));
        Opened += (_, _) => View.FocusSearch();
    }

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is LookupViewModel lookup)
        {
            lookup.CloseRequested += result => Close(result);
        }
    }
}
