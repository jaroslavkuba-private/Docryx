using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Docryx.Desktop.Resources;
using Docryx.DMS.Abstractions;
using Docryx.DMS.Lookups;

namespace Docryx.Desktop.ViewModels;

/// <summary>One lookup list in the register.</summary>
/// <param name="Schema">Name of the Squidex schema with the list.</param>
/// <param name="Name">Localized name.</param>
public sealed record LookupListItem(string Schema, string Name);

/// <summary>
/// Register of lookup lists (rozcestník): every list is its own Squidex schema; picking one opens it
/// in the generic lookup view to add, correct and hide entries.
/// </summary>
public sealed partial class LookupListsViewModel(LookupService service, IReferenceDataProvider reference) : ObservableObject
{
    [ObservableProperty]
    private LookupListItem? selected;

    [ObservableProperty]
    private LookupViewModel? current;

    [ObservableProperty]
    private string? message;

    /// <summary>The registered lists (active ones, in their order).</summary>
    public ObservableCollection<LookupListItem> Lists { get; } = [];

    /// <summary>Loads the register.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        var keep = Selected?.Schema;
        Lists.Clear();
        foreach (var item in (await reference.GetLookupListsAsync(ct)).Where(i => i.IsActive).OrderBy(i => i.SortOrder))
        {
            Lists.Add(new LookupListItem(item.Code, item.DisplayName));
        }

        Selected = Lists.FirstOrDefault(l => l.Schema == keep) ?? Lists.FirstOrDefault();
    }

    /// <summary>Rows loaded at once (setting <c>lookups/pageSize</c>).</summary>
    public int PageSize { get; set; } = LookupDefaults.PageSize;

    partial void OnSelectedChanged(LookupListItem? value) => _ = OpenAsync(value);

    private async Task OpenAsync(LookupListItem? item)
    {
        Message = null;
        Current = null;
        if (item is null)
        {
            return;
        }

        try
        {
            var table = await service.GetAsync(item.Schema);
            if (Selected == item)
            {
                Current = new LookupViewModel(table, LookupTable.CodeColumn, null, service, canPick: false, pageSize: PageSize);
            }
        }
        catch (UnknownLookupException ex)
        {
            Message = Text.Format(Strings.Lookup_Unknown, ex.Name);
        }
        catch (Exception ex)
        {
            Message = Text.Format(Strings.Lookup_Failed, ex.Message);
        }
    }
}
