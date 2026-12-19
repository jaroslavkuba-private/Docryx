using Avalonia.Controls;
using Docryx.Desktop.ViewModels;

namespace Docryx.Desktop.Views;

/// <summary>Dialog with a form generated from a content structure.</summary>
public partial class StructuredFormWindow : Window
{
    /// <summary>Creates the window.</summary>
    public StructuredFormWindow()
    {
        InitializeComponent();
        WindowPlacements.Track(this, nameof(StructuredFormWindow));
    }

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is StructuredFormViewModel form)
        {
            form.CloseRequested += result => Close(result);
            form.ShowLookup = lookup => new LookupWindow { DataContext = lookup }.ShowDialog<bool>(this);
        }
    }
}
