using Avalonia.Controls;
using Docryx.Desktop.ViewModels;
using Docryx.Desktop.Views;

namespace Docryx.Desktop;

/// <summary>Opens generated forms as modal dialogs so view models stay UI-agnostic.</summary>
public sealed class FormDialogs(Window owner)
{
    /// <summary>Shows the form; returns the checked data, or null when cancelled.</summary>
    public async Task<System.Text.Json.Nodes.JsonObject?> ShowAsync(StructuredFormViewModel form)
    {
        await form.LoadLookupsAsync();
        var saved = await new StructuredFormWindow { DataContext = form }.ShowDialog<bool>(owner);
        return saved ? form.Result : null;
    }
}
