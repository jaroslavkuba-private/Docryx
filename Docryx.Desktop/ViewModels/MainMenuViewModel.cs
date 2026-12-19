using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Docryx.Desktop.Resources;

namespace Docryx.Desktop.ViewModels;

/// <summary>A section of the application offered in the hamburger menu.</summary>
public enum MainSection
{
    /// <summary>Folders, documents, versions and metadata.</summary>
    Documents,

    /// <summary>Lookup lists (číselníky).</summary>
    Lookups,

    /// <summary>Number series (evidenční řady).</summary>
    NumberSeries,
}

/// <summary>One entry of the hamburger menu.</summary>
/// <param name="section">The section it opens.</param>
/// <param name="label">Localized label.</param>
/// <param name="icon">Icon geometry (SVG path data, 24×24).</param>
/// <param name="shortcut">Keyboard shortcut shown next to the label.</param>
public sealed partial class MainMenuItem(MainSection section, string label, string icon, string shortcut) : ObservableObject
{
    [ObservableProperty]
    private bool isSelected;

    /// <summary>The section it opens.</summary>
    public MainSection Section { get; } = section;

    /// <summary>Localized label.</summary>
    public string Label { get; } = label;

    /// <summary>Icon geometry (SVG path data, 24×24).</summary>
    public string Icon { get; } = icon;

    /// <summary>Keyboard shortcut shown next to the label.</summary>
    public string Shortcut { get; } = shortcut;
}

/// <summary>
/// Hamburger menu of the main window: the ☰ button opens a side pane with the sections, choosing
/// one shows it and closes the pane. Ctrl+1…3 switch sections directly, Esc closes the pane.
/// </summary>
public sealed partial class MainMenuViewModel : ObservableObject
{
    // Material Design Icons (Apache 2.0): file-document, format-list-bulleted, numeric.
    private const string DocumentsIcon = "M13,9H18.5L13,3.5V9M6,2H14L20,8V20A2,2 0 0,1 18,22H6C4.89,22 4,21.1 4,20V4C4,2.89 4.89,2 6,2M15,18V16H6V18H15M18,14V12H6V14H18Z";
    private const string LookupsIcon = "M7,5H21V7H7V5M7,13V11H21V13H7M4,4.5A1.5,1.5 0 0,1 5.5,6A1.5,1.5 0 0,1 4,7.5A1.5,1.5 0 0,1 2.5,6A1.5,1.5 0 0,1 4,4.5M4,10.5A1.5,1.5 0 0,1 5.5,12A1.5,1.5 0 0,1 4,13.5A1.5,1.5 0 0,1 2.5,12A1.5,1.5 0 0,1 4,10.5M7,19V17H21V19H7M4,16.5A1.5,1.5 0 0,1 5.5,18A1.5,1.5 0 0,1 4,19.5A1.5,1.5 0 0,1 2.5,18A1.5,1.5 0 0,1 4,16.5Z";
    private const string NumberSeriesIcon = "M4,17V9H2V7H6V17H4M22,15C22,16.11 21.1,17 20,17H16V15H20V13H18V11H20V9H16V7H20A2,2 0 0,1 22,9V10.5A1.5,1.5 0 0,1 20.5,12A1.5,1.5 0 0,1 22,13.5V15M14,15V17H8V13C8,11.89 8.9,11 10,11H12V9H8V7H12A2,2 0 0,1 14,9V11C14,12.11 13.1,13 12,13H10V15H14Z";

    /// <summary>Icon of the hamburger button.</summary>
    public const string MenuIcon = "M3,6H21V8H3V6M3,11H21V13H3V11M3,16H21V18H3V16Z";

    [ObservableProperty]
    private bool isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(IsDocuments), nameof(IsLookups), nameof(IsNumberSeries))]
    private MainMenuItem selected;

    /// <summary>Creates the menu with the documents section shown.</summary>
    public MainMenuViewModel()
    {
        Items =
        [
            new(MainSection.Documents, Strings.Tabs_Documents, DocumentsIcon, "Ctrl+1"),
            new(MainSection.Lookups, Strings.Tabs_Lookups, LookupsIcon, "Ctrl+2"),
            new(MainSection.NumberSeries, Strings.Tabs_NumberSeries, NumberSeriesIcon, "Ctrl+3"),
        ];
        selected = Items[0];
        selected.IsSelected = true;
    }

    /// <summary>The sections in menu order.</summary>
    public IReadOnlyList<MainMenuItem> Items { get; }

    /// <summary>Title of the shown section (next to the hamburger button).</summary>
    public string Title => Selected.Label;

    /// <summary>Whether the documents section is shown.</summary>
    public bool IsDocuments => Selected.Section == MainSection.Documents;

    /// <summary>Whether the lookup lists are shown.</summary>
    public bool IsLookups => Selected.Section == MainSection.Lookups;

    /// <summary>Whether the number series are shown.</summary>
    public bool IsNumberSeries => Selected.Section == MainSection.NumberSeries;

    /// <summary>Opens or closes the menu pane.</summary>
    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;

    /// <summary>Closes the menu pane.</summary>
    [RelayCommand]
    private void Close() => IsOpen = false;

    /// <summary>Shows a section (menu entry or Ctrl+number) and closes the pane.</summary>
    [RelayCommand]
    private void Show(MainSection section)
    {
        Selected = Items.First(i => i.Section == section);
        IsOpen = false;
    }

    partial void OnSelectedChanged(MainMenuItem? oldValue, MainMenuItem newValue)
    {
        oldValue?.IsSelected = false;
        newValue.IsSelected = true;
    }
}
