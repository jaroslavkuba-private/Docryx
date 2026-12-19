using Avalonia.Controls;

namespace Docryx.Desktop.Views;

/// <summary>Main application window.</summary>
public partial class MainWindow : Window
{
    /// <summary>Creates the window.</summary>
    public MainWindow()
    {
        InitializeComponent();
        WindowPlacements.Track(this, nameof(MainWindow), waitOnClose: true);
    }
}
