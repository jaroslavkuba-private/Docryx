using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Docryx.Desktop.Resources;
using Docryx.DMS.Lookups;
using Docryx.DMS.Structures;

namespace Docryx.Desktop.ViewModels;

/// <summary>Column header of the lookup window; clicking it sorts by the column.</summary>
public sealed partial class LookupHeader(LookupColumn column, double width, LookupViewModel owner) : ObservableObject
{
    [ObservableProperty]
    private string label = column.DisplayName;

    /// <summary>The column.</summary>
    public LookupColumn Column { get; } = column;

    /// <summary>Width of the column.</summary>
    public double Width { get; } = width;

    /// <summary>Sorts by this column (again = reverse order).</summary>
    [RelayCommand]
    private void Sort() => owner.SortBy(Column.Code);
}

/// <summary>One entry of the lookup window with its cells formatted for display.</summary>
/// <param name="Row">The entry.</param>
/// <param name="Cells">Cell texts and widths in column order.</param>
public sealed record LookupItem(LookupRow Row, IReadOnlyList<LookupCell> Cells)
{
    /// <summary>Hidden entries are shown dimmed.</summary>
    public double Opacity => Row.IsActive ? 1 : 0.45;
}

/// <summary>One column in the editor of an entry.</summary>
public sealed partial class LookupEditField(LookupColumn column, string text) : ObservableObject
{
    [ObservableProperty]
    private string text = text;

    [ObservableProperty]
    private bool isChecked = text == "true";

    /// <summary>The column.</summary>
    public LookupColumn Column { get; } = column;

    /// <summary>Label (required columns marked with *).</summary>
    public string Label => Column.DisplayName + (Column.IsRequired || Column.Code == LookupTable.CodeColumn ? " *" : string.Empty);

    /// <summary>Yes/no columns use a check box.</summary>
    public bool IsBoolean => Column.Type == StructureFieldType.Boolean;

    /// <summary>Other columns use a text box.</summary>
    public bool IsText => !IsBoolean;

    /// <summary>Set to move the keyboard focus here when the editor opens.</summary>
    public bool FocusOnLoad { get; init; }

    /// <summary>The typed value.</summary>
    public string? Input => IsBoolean ? (IsChecked ? "true" : "false") : Text;
}

/// <summary>A formatted cell of the lookup window.</summary>
/// <param name="Text">Display text.</param>
/// <param name="Width">Column width.</param>
/// <param name="IsNumber">Right-aligned numbers.</param>
public sealed record LookupCell(string Text, double Width, bool IsNumber);

/// <summary>
/// Generic lookup window (číselník): shows any lookup list with search and sorting and returns the
/// picked entry. Entries can be added, corrected and hidden (never deleted: documents keep their
/// values). The same window serves every list; only the table changes. Entries are shown page by
/// page (setting <c>lookups/pageSize</c>); search and sorting always cover the whole list, for large
/// lists on the server.
/// </summary>
public sealed partial class LookupViewModel : ObservableObject
{
    private readonly LookupService? service;
    private readonly int pageSize;
    private string? sortColumn;
    private bool descending;
    private LookupRow? editing;
    private IReadOnlyList<LookupRow> matches = [];
    private int total;
    private int generation;
    private CancellationTokenSource? pending;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadMoreCommand))]
    private bool hasMore;

    [ObservableProperty]
    private bool isLoading;

    [ObservableProperty]
    private bool showHidden;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBrowsing))]
    private bool isEditing;

    [ObservableProperty]
    private string editTitle = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? message;

    [ObservableProperty]
    private string search = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChooseCommand), nameof(EditCommand), nameof(ToggleHiddenCommand))]
    [NotifyPropertyChangedFor(nameof(ToggleHiddenLabel))]
    private LookupItem? selected;

    [ObservableProperty]
    private string count = string.Empty;

    /// <summary>
    /// Creates the window model; <paramref name="current"/> (value of <paramref name="column"/>) is
    /// preselected. Without <paramref name="service"/> the list cannot be changed.
    /// </summary>
    public LookupViewModel(
        LookupTable table, string column, string? current, LookupService? service = null, bool canPick = true, int pageSize = LookupDefaults.PageSize)
    {
        this.service = service;
        this.pageSize = Math.Clamp(pageSize, 10, 5000);
        CanPick = canPick;
        Table = table;
        Column = column;
        this.current = current;
        Headers = table.Columns.Select(c => new LookupHeader(c, Width(c), this)).ToList();
        Title = Text.Format(Strings.Lookup_Title, table.DisplayName);

        // A large list is searched on the server: start with the current value, so it is on the first page.
        if (IsServerSide && !string.IsNullOrWhiteSpace(current))
        {
            search = current.Trim();
        }

        Refresh(immediately: true);
    }

    private readonly string? current;

    /// <summary>Whether search and sorting go to the server (a large list loaded partially).</summary>
    public bool IsServerSide => Table.IsPartial && service is not null;

    /// <summary>The running search on the server, if any (tests and the window wait for it).</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    /// <summary>Raised with true when an entry was picked, false on cancel.</summary>
    public event Action<bool>? CloseRequested;

    /// <summary>The lookup list (replaced after a change).</summary>
    public LookupTable Table { get; private set; }

    /// <summary>Whether the list was changed in the window.</summary>
    public bool IsChanged { get; private set; }

    /// <summary>Whether an entry is picked for a field (false = the list is only managed).</summary>
    public bool CanPick { get; }

    /// <summary>Keyboard hint under the list.</summary>
    public string Hint => CanPick ? Strings.Lookup_Hint : Strings.Lookup_ManageHint;

    /// <summary>Enter or double click: picks the entry, or opens it for editing when only managing the list.</summary>
    public void Activate()
    {
        if (CanPick)
        {
            ChooseCommand.Execute(null);
        }
        else
        {
            EditCommand.Execute(null);
        }
    }

    /// <summary>Whether entries can be added, corrected and hidden.</summary>
    public bool CanManage => service is not null;

    /// <summary>Whether the list (not the editor) is shown.</summary>
    public bool IsBrowsing => !IsEditing;

    /// <summary>Whether <see cref="Message"/> is shown.</summary>
    public bool HasMessage => Message is not null;

    /// <summary>Text of the hide/show button for the selected entry.</summary>
    public string ToggleHiddenLabel => Selected?.Row.IsActive == false ? Strings.Lookup_Show : Strings.Lookup_Hide;

    /// <summary>Columns of the entry being edited.</summary>
    public ObservableCollection<LookupEditField> EditFields { get; } = [];

    /// <summary>Column whose value goes into the field.</summary>
    public string Column { get; }

    /// <summary>Window title.</summary>
    public string Title { get; }

    /// <summary>Column headers.</summary>
    public IReadOnlyList<LookupHeader> Headers { get; }

    /// <summary>Entries matching <see cref="Search"/>, in the chosen order (replaced as a whole, so long lists stay fast).</summary>
    [ObservableProperty]
    private IReadOnlyList<LookupItem> items = [];

    /// <summary>The picked entry after <see cref="ChooseCommand"/>.</summary>
    public LookupRow? Result { get; private set; }

    /// <summary>Sorts by a column; the same column again reverses the order.</summary>
    public void SortBy(string column)
    {
        descending = sortColumn == column && !descending;
        sortColumn = column;
        foreach (var header in Headers)
        {
            header.Label = header.Column.DisplayName + (header.Column.Code == column ? (descending ? " ▼" : " ▲") : string.Empty);
        }

        Refresh();
    }

    /// <summary>Moves the selection by <paramref name="delta"/> entries (arrow keys in the search box).</summary>
    public void Move(int delta)
    {
        if (Items.Count == 0)
        {
            return;
        }

        var index = Selected is null ? -1 : IndexOf(Selected);
        Selected = Items[Math.Clamp(index + delta, 0, Items.Count - 1)];
    }

    partial void OnSearchChanged(string value) => Refresh();

    partial void OnShowHiddenChanged(bool value) => Refresh(immediately: true);

    /// <summary>Shows the next page of matching entries.</summary>
    [RelayCommand(CanExecute = nameof(HasMore))]
    private Task LoadMore()
    {
        if (!IsServerSide)
        {
            Show(matches.Take(Items.Count + pageSize).ToList(), matches.Count, append: false);
            return Task.CompletedTask;
        }

        return Loading = FetchAsync(++generation, Items.Count, append: true, delay: false, CancellationToken.None);
    }

    [RelayCommand(CanExecute = nameof(CanChoose))]
    private void Choose()
    {
        Result = Selected?.Row;
        CloseRequested?.Invoke(Result is not null);
    }

    // Hidden entries are not offered any more.
    private bool CanChoose() => Selected is { Row.IsActive: true };

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);

    /// <summary>Opens the editor for a new entry.</summary>
    [RelayCommand(CanExecute = nameof(CanManage))]
    private void New() => OpenEditor(null);

    /// <summary>Opens the editor for the selected entry.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Edit() => OpenEditor(Selected?.Row);

    private bool CanEdit() => CanManage && Selected is not null;

    /// <summary>Hides the selected entry, or shows a hidden one again.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task ToggleHidden() => Selected?.Row is not { } row
        ? Task.CompletedTask
        : RunAsync(() => service!.SetActiveAsync(Table.Name, row, !row.IsActive), row.Id);

    /// <summary>Saves the entry in the editor.</summary>
    [RelayCommand]
    private Task SaveEntry() => RunAsync(
        () => service!.SaveAsync(Table.Name, editing, EditFields.ToDictionary(f => f.Column.Code, f => f.Input), editing?.IsActive ?? true, CultureInfo.CurrentUICulture),
        editing?.Id,
        code: EditFields.FirstOrDefault(f => f.Column.Code == LookupTable.CodeColumn)?.Text?.Trim());

    /// <summary>Closes the editor without saving.</summary>
    [RelayCommand]
    private void CancelEdit()
    {
        IsEditing = false;
        Message = null;
    }

    private void OpenEditor(LookupRow? row)
    {
        editing = row;
        EditTitle = row is null ? Strings.Lookup_NewEntry : Text.Format(Strings.Lookup_EditEntry, LookupTable.Caption(row));
        EditFields.Clear();
        var first = true;
        foreach (var column in Table.Columns)
        {
            var text = row is null ? string.Empty
                : column.IsLocalized || column.Type is StructureFieldType.Text or StructureFieldType.Boolean ? row.Get(column.Code, CultureInfo.CurrentUICulture) ?? string.Empty
                : LookupTable.Display(row, column, CultureInfo.CurrentUICulture);
            EditFields.Add(new LookupEditField(column, text) { FocusOnLoad = first });
            first = false;
        }

        Message = null;
        IsEditing = true;
    }

    private async Task RunAsync(Func<Task<LookupTable>> change, string? id, string? code = null)
    {
        try
        {
            Table = await change();
            IsChanged = true;
            IsEditing = false;
            Message = null;
            Refresh(immediately: true);
            await Loading;

            // Keep the changed entry selected (a new one is found by its code).
            Selected = Items.FirstOrDefault(i => id is not null ? i.Row.Id == id : string.Equals(i.Row.Get(LookupTable.CodeColumn), code, StringComparison.OrdinalIgnoreCase))
                ?? Selected;
        }
        catch (LookupEntryException ex)
        {
            Message = ex.Problem switch
            {
                LookupEntryProblem.Required => Text.Format(Strings.Lookup_Required, ex.Column.DisplayName),
                LookupEntryProblem.DuplicateCode => Text.Format(Strings.Lookup_DuplicateCode, ex.Value),
                _ => Text.Format(Strings.Lookup_InvalidValue, ex.Column.DisplayName, ex.Value),
            };
        }
        catch (Exception ex)
        {
            Message = Text.Format(Strings.Lookup_SaveFailed, ex.Message);
        }
    }

    private void Refresh(bool immediately = false)
    {
        if (!IsServerSide)
        {
            // Loaded whole: search in memory, show the first page.
            matches = Table.Query(Search, sortColumn, descending, CultureInfo.CurrentUICulture, ShowHidden);
            Show(matches.Take(pageSize).ToList(), matches.Count, append: false);
            return;
        }

        pending?.Cancel();
        pending = new CancellationTokenSource();
        Loading = FetchAsync(++generation, 0, append: false, delay: !immediately, pending.Token);
    }

    // One page from the server; a newer search (higher generation) wins, typing waits a moment first.
    private async Task FetchAsync(int ticket, int skip, bool append, bool delay, CancellationToken ct)
    {
        try
        {
            if (delay)
            {
                await Task.Delay(250, ct);
            }

            IsLoading = true;
            var page = await service!.SearchAsync(Table, new LookupQuery
            {
                Search = Search,
                SortColumn = sortColumn,
                Descending = descending,
                IncludeHidden = ShowHidden,
                Skip = skip,
                Take = pageSize,
                Culture = CultureInfo.CurrentUICulture,
            }, ct);
            if (ticket == generation)
            {
                Show(page.Rows, page.Total, append);
                Message = null;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (ticket == generation)
            {
                Message = Text.Format(Strings.Lookup_LoadFailed, ex.Message);
            }
        }
        finally
        {
            if (ticket == generation)
            {
                IsLoading = false;
            }
        }
    }

    private void Show(IReadOnlyList<LookupRow> rows, int matching, bool append)
    {
        var keep = Selected?.Row;
        var items = rows.Select(row => new LookupItem(row, Headers
                .Select(h => new LookupCell(LookupTable.Display(row, h.Column, CultureInfo.CurrentUICulture), h.Width, h.Column.Type == StructureFieldType.Number))
                .ToList()));
        Items = append ? Items.Concat(items).ToList() : items.ToList();
        total = matching;
        HasMore = Items.Count < total;

        Selected = Items.FirstOrDefault(i => i.Row.Id is not null && i.Row.Id == keep?.Id)
            ?? (keep is null && !string.IsNullOrWhiteSpace(current) ? Items.FirstOrDefault(i => Same(i.Row.Get(Column), current)) : null)
            ?? Items.FirstOrDefault();
        Count = Text.Format(Strings.Lookup_Count, Items.Count, total);
    }

    private int IndexOf(LookupItem item)
    {
        for (var i = 0; i < Items.Count; i++)
        {
            if (ReferenceEquals(Items[i], item))
            {
                return i;
            }
        }

        return -1;
    }

    private static double Width(LookupColumn column) => column switch
    {
        { Code: LookupTable.CodeColumn } => 110,
        { Code: LookupTable.DescriptionColumn } => 280,
        { Type: StructureFieldType.Boolean } => 70,
        _ => 140,
    };

    private static bool Same(string? a, string b) =>
        decimal.TryParse(a, NumberStyles.Number, CultureInfo.InvariantCulture, out var x) &&
        decimal.TryParse(b, NumberStyles.Number, CultureInfo.InvariantCulture, out var y)
            ? x == y
            : string.Equals(a, b.Trim(), StringComparison.OrdinalIgnoreCase);
}
