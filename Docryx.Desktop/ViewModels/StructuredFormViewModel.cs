using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Docryx.Desktop.Resources;
using Docryx.DMS;
using Docryx.DMS.Lookups;
using Docryx.DMS.Structures;

namespace Docryx.Desktop.ViewModels;

/// <summary>
/// One editable value of a generated form: a top-level field or a cell of a collection item.
/// The subclass decides the editor (see the data templates of <c>StructuredFormWindow</c>).
/// </summary>
public abstract partial class FormValue(StructureField field, Action changed) : ObservableObject
{
    /// <summary>Message of the last validation problem, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(Hint))]
    private string? error;

    /// <summary>Set to move the keyboard focus to this value's editor when it appears.</summary>
    [ObservableProperty]
    private bool focusOnLoad;

    /// <summary>"code - description" of the lookup entry matching the value, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLookupCaption), nameof(Hint))]
    private string? lookupCaption;

    /// <summary>Opens the lookup window for this value (set by the form).</summary>
    public Func<FormValue, Task>? LookupRequested { get; set; }

    /// <summary>Whether the value can be picked from a lookup list (číselník).</summary>
    public bool HasLookup => Field.HasLookup;

    /// <summary>Whether <see cref="LookupCaption"/> is shown.</summary>
    public bool HasLookupCaption => LookupCaption is not null;

    /// <summary>Tooltip: the validation problem, else the lookup entry.</summary>
    public string? Hint => Error ?? LookupCaption;

    /// <summary>The field definition.</summary>
    public StructureField Field { get; } = field;

    /// <summary>Localized label.</summary>
    public string Label => Field.DisplayName + (Field.IsRequired && !Field.IsComputed ? " *" : string.Empty);

    /// <summary>Whether Tab stops at the editor: computed values are skipped.</summary>
    public bool IsTabStop => !IsReadOnly;

    /// <summary>Computed values are shown but not edited.</summary>
    public bool IsReadOnly => Field.IsComputed;

    /// <summary>Whether <see cref="Error"/> is set.</summary>
    public bool HasError => Error is not null;

    /// <summary>Width of the value as a table cell.</summary>
    public virtual double CellWidth => 140;

    /// <summary>The value as input for <see cref="StructuredData.Normalize"/> (text in the user's culture, or null).</summary>
    public abstract JsonNode? ToInput();

    /// <summary>Shows a stored value.</summary>
    public abstract void Load(JsonNode? value);

    /// <summary>Shows a value in canonical text form (as stored in a lookup list).</summary>
    public void LoadCanonical(string? value) => Load(value is null
        ? null
        : Field.Type switch
        {
            StructureFieldType.Number when decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) => JsonValue.Create(n),
            StructureFieldType.Boolean => JsonValue.Create(value == "true"),
            _ => JsonValue.Create(value),
        });

    /// <summary>Reports a change so computed values are refreshed.</summary>
    protected void Changed() => changed();

    [RelayCommand(CanExecute = nameof(HasLookup))]
    private Task Lookup() => LookupRequested?.Invoke(this) ?? Task.CompletedTask;

    /// <summary>Creates the editor value for a field (<paramref name="lookup"/> opens its lookup window).</summary>
    public static FormValue Create(StructureField field, Action changed, Func<FormValue, Task>? lookup = null)
    {
        FormValue value = field switch
        {
            { Type: StructureFieldType.Boolean } => new FormBoolean(field, changed),
            { Type: StructureFieldType.Date } => new FormDate(field, changed),
            { Type: StructureFieldType.Number } => new FormNumber(field, changed),
            { AllowedValues.Count: > 0 } => new FormChoice(field, changed),
            _ => new FormText(field, changed),
        };
        value.LookupRequested = lookup;
        return value;
    }
}

/// <summary>Text value (single or multi-line).</summary>
public sealed partial class FormText(StructureField field, Action changed) : FormValue(field, changed)
{
    [ObservableProperty]
    private string text = string.Empty;

    /// <summary>Multi-line editor.</summary>
    public bool IsMultiline => Field.IsMultiline;

    /// <inheritdoc />
    public override double CellWidth => 200;

    /// <inheritdoc />
    public override JsonNode? ToInput() => Text;

    /// <inheritdoc />
    public override void Load(JsonNode? value) => Text = StructuredData.ToDisplay(Field, value);

    partial void OnTextChanged(string value) => Changed();
}

/// <summary>Number value, typed in the user's culture (e.g. <c>1 200,50</c>).</summary>
public sealed partial class FormNumber(StructureField field, Action changed) : FormValue(field, changed)
{
    [ObservableProperty]
    private string text = string.Empty;

    /// <inheritdoc />
    public override double CellWidth => 120;

    /// <inheritdoc />
    public override JsonNode? ToInput() => Text;

    /// <inheritdoc />
    public override void Load(JsonNode? value) => Text = StructuredData.ToDisplay(Field, value);

    partial void OnTextChanged(string value)
    {
        if (!IsReadOnly)
        {
            Changed();
        }
    }
}

/// <summary>Date value picked in a calendar.</summary>
public sealed partial class FormDate(StructureField field, Action changed) : FormValue(field, changed)
{
    [ObservableProperty]
    private DateTime? date;

    /// <inheritdoc />
    public override JsonNode? ToInput() => Date is { } d ? MetadataValues.FormatDate(DateOnly.FromDateTime(d)) : string.Empty;

    /// <inheritdoc />
    public override void Load(JsonNode? value) =>
        Date = StructuredData.ToCanonicalText(Field, value) is { } text &&
               DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToDateTime(TimeOnly.MinValue)
            : null;

    partial void OnDateChanged(DateTime? value) => Changed();
}

/// <summary>Yes/no value.</summary>
public sealed partial class FormBoolean(StructureField field, Action changed) : FormValue(field, changed)
{
    [ObservableProperty]
    private bool isChecked;

    /// <inheritdoc />
    public override double CellWidth => 70;

    /// <inheritdoc />
    public override JsonNode? ToInput() => IsChecked;

    /// <inheritdoc />
    public override void Load(JsonNode? value) => IsChecked = StructuredData.ToCanonicalText(Field, value) == "true";

    partial void OnIsCheckedChanged(bool value) => Changed();
}

/// <summary>Text value chosen from the allowed values.</summary>
public sealed partial class FormChoice(StructureField field, Action changed) : FormValue(field, changed)
{
    [ObservableProperty]
    private Choice? selected;

    /// <summary>Allowed values with localized names; the first entry (empty) clears the value.</summary>
    public IReadOnlyList<Choice> Choices { get; } =
        [new Choice(string.Empty, string.Empty), .. field.AllowedValues.Select(v => new Choice(v, field.ValueDisplayName(v)))];

    /// <inheritdoc />
    public override double CellWidth => 140;

    /// <inheritdoc />
    public override JsonNode? ToInput() => Selected?.Id ?? string.Empty;

    /// <inheritdoc />
    public override void Load(JsonNode? value)
    {
        var code = StructuredData.ToCanonicalText(Field, value) ?? string.Empty;

        // A stored value that is no longer allowed is still shown (saving reports it).
        Selected = Choices.FirstOrDefault(c => c.Id == code) ?? new Choice(code, code);
    }

    partial void OnSelectedChanged(Choice? value) => Changed();
}

/// <summary>A labelled top-level field of the form (label left of the editor).</summary>
/// <param name="Value">The editable value.</param>
public sealed record FormFieldRow(FormValue Value);

/// <summary>A top-level field in a multi-column group (label above the editor).</summary>
/// <param name="Value">The editable value.</param>
public sealed record FormFieldCell(FormValue Value);

/// <summary>One row of a multi-column field grid; each row is as tall as its tallest field.</summary>
/// <param name="Columns">Number of columns.</param>
/// <param name="Cells">The fields of the row (the last row may have fewer).</param>
public sealed record FormFieldGridRow(int Columns, IReadOnlyList<object> Cells);

/// <summary>Consecutive fields of a group, laid out in <see cref="Columns"/> columns (row by row, so Tab goes left to right).</summary>
/// <param name="Columns">Number of columns.</param>
/// <param name="Fields"><see cref="FormFieldRow"/> (one column) or <see cref="FormFieldCell"/> entries.</param>
public sealed record FormFieldGrid(int Columns, IReadOnlyList<object> Fields)
{
    /// <summary>The fields split into rows of <see cref="Columns"/>.</summary>
    public IReadOnlyList<FormFieldGridRow> Rows { get; } = Fields.Chunk(Columns).Select(c => new FormFieldGridRow(Columns, c)).ToList();
}

/// <summary>A group of the form: a titled, collapsible box (Squidex UI separator field) or the untitled start of the form.</summary>
public sealed partial class FormGroup(string? label, bool isExpanded) : ObservableObject
{
    [ObservableProperty]
    private bool isExpanded = isExpanded;

    /// <summary>Localized title, or null for fields before the first group.</summary>
    public string? Label { get; } = label;

    /// <summary>Whether the group has a title (shown as a collapsible box).</summary>
    public bool HasHeader => Label is not null;

    /// <summary>Whether the group has no title (fields shown directly).</summary>
    public bool IsPlain => Label is null;

    /// <summary>Field grids (<see cref="FormFieldGrid"/>) and collections (<see cref="FormCollection"/>) in structure order.</summary>
    public ObservableCollection<object> Blocks { get; } = [];
}

/// <summary>Column header of a collection table.</summary>
/// <param name="Label">Localized label.</param>
/// <param name="Width">Column width.</param>
public sealed record FormColumn(string Label, double Width);

/// <summary>One item of a collection (a table row).</summary>
public sealed partial class FormRow(FormCollection owner, IReadOnlyList<FormValue> cells) : ObservableObject
{
    [ObservableProperty]
    private int number;

    /// <summary>The cells in column order.</summary>
    public IReadOnlyList<FormValue> Cells { get; } = cells;

    /// <summary>Removes the row.</summary>
    [RelayCommand]
    private void Remove() => owner.RemoveRow(this);
}

/// <summary>A collection of the form (e.g. invoice items) shown as an editable table.</summary>
public sealed partial class FormCollection(StructureField field, Action changed, Func<FormValue, Task>? lookup = null) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? error;

    /// <summary>Whether the heading is shown (hidden when the collection is the only content of a titled group).</summary>
    [ObservableProperty]
    private bool showLabel = true;

    /// <summary>The field definition.</summary>
    public StructureField Field { get; } = field;

    /// <summary>Localized label.</summary>
    public string Label => Field.DisplayName + (Field.IsRequired ? " *" : string.Empty);

    /// <summary>Whether <see cref="Error"/> is set.</summary>
    public bool HasError => Error is not null;

    /// <summary>Column headers.</summary>
    public IReadOnlyList<FormColumn> Columns { get; } = field.Fields
        .Select(f => new FormColumn(f.DisplayName + (f.IsRequired && !f.IsComputed ? " *" : string.Empty), FormValue.Create(f, () => { }).CellWidth))
        .ToList();

    /// <summary>The items.</summary>
    public ObservableCollection<FormRow> Rows { get; } = [];

    /// <summary>Adds an empty item with default values.</summary>
    [RelayCommand]
    private void AddRow()
    {
        // The new item takes the focus, so typing continues there (Tab order follows the schema).
        var row = AddRowCore(null);
        if (row.Cells.FirstOrDefault(c => !c.IsReadOnly) is { } first)
        {
            first.FocusOnLoad = true;
        }

        changed();
    }

    /// <summary>Adds an item with the given stored values (null = defaults).</summary>
    public FormRow AddRowCore(JsonObject? item)
    {
        var cells = Field.Fields.Select(f => FormValue.Create(f, changed, lookup)).ToList();
        foreach (var cell in cells)
        {
            cell.Load(item is null ? Default(cell.Field) : item[cell.Field.Code]);
        }

        var row = new FormRow(this, cells) { Number = Rows.Count + 1 };
        Rows.Add(row);
        return row;
    }

    /// <summary>Removes an item.</summary>
    public void RemoveRow(FormRow row)
    {
        Rows.Remove(row);
        for (var i = 0; i < Rows.Count; i++)
        {
            Rows[i].Number = i + 1;
        }

        changed();
    }

    /// <summary>The items as input.</summary>
    public JsonArray ToInput() =>
        new(Rows.Select(r => (JsonNode?)new JsonObject(r.Cells.Select(c => KeyValuePair.Create(c.Field.Code, c.ToInput())))).ToArray());

    private static JsonNode? Default(StructureField field) => field.DefaultValue is { } value
        ? field.Type switch
        {
            StructureFieldType.Number => JsonValue.Create(decimal.Parse(value, CultureInfo.InvariantCulture)),
            StructureFieldType.Boolean => JsonValue.Create(value == "true"),
            _ => JsonValue.Create(value),
        }
        : null;
}

/// <summary>
/// Form generated from a content structure: top-level fields become labelled editors, collections
/// become tables with add/remove; formula fields are recomputed while typing. Saving checks the
/// data and returns it in <see cref="Result"/>.
/// </summary>
public sealed partial class StructuredFormViewModel : ObservableObject
{
    private readonly ContentStructure structure;
    private readonly LookupService? lookups;
    private readonly Dictionary<string, LookupTable> tables = new(StringComparer.Ordinal);

    // Values of large (partial) lookup lists already looked up on the server: "list\ncolumn\nvalue".
    private readonly HashSet<string> looked = new(StringComparer.OrdinalIgnoreCase);
    private Task resolving = Task.CompletedTask;
    private readonly JsonObject extra;
    private StructuredDataResult? last;
    private readonly List<object> items = [];
    private bool loading = true;
    private bool showErrors;

    [ObservableProperty]
    private string? summary;

    /// <summary>
    /// Builds the form, filled with <paramref name="data"/> or with default values. Fields with a
    /// lookup list are picked through <paramref name="lookups"/> (none = typed only).
    /// </summary>
    public StructuredFormViewModel(ContentStructure structure, string title, JsonObject? data, LookupService? lookups = null)
    {
        this.structure = structure;
        this.lookups = lookups;
        Title = title;
        data ??= StructuredData.CreateEmpty(structure);
        FormGroup? group = null;
        StructureField? groupField = null;
        var pending = new List<FormValue>();

        // Consecutive fields of a group form one grid; a collection or a new group ends it.
        void Flush()
        {
            if (pending.Count == 0)
            {
                return;
            }

            var columns = groupField?.Columns ?? 1;
            group ??= AddGroup(null, null);
            group.Blocks.Add(new FormFieldGrid(columns, pending.Select(v => columns > 1 ? (object)new FormFieldCell(v) : new FormFieldRow(v)).ToList()));
            pending.Clear();
        }

        foreach (var field in structure.Fields)
        {
            if (field.IsGroup)
            {
                Flush();
                groupField = field;
                group = AddGroup(field.DisplayName, field);
            }
            else if (field.Type == StructureFieldType.Collection)
            {
                Flush();
                var collection = new FormCollection(field, OnValueChanged, PickAsync);
                foreach (var item in (data[field.Code] as JsonArray ?? []).OfType<JsonObject>())
                {
                    collection.AddRowCore(item);
                }

                items.Add(collection);
                (group ??= AddGroup(null, null)).Blocks.Add(collection);
            }
            else
            {
                var value = FormValue.Create(field, OnValueChanged, PickAsync);
                value.Load(data[field.Code]);
                items.Add(new FormFieldRow(value));
                pending.Add(value);
            }
        }

        Flush();

        // A titled group that holds just one collection shows the group title only.
        foreach (var g in Groups.Where(g => g.HasHeader && g.Blocks.Count == 1 && g.Blocks[0] is FormCollection))
        {
            ((FormCollection)g.Blocks[0]).ShowLabel = false;
        }

        // Data of a new document start with one empty item, ready to be filled.
        foreach (var collection in items.OfType<FormCollection>().Where(c => c.Rows.Count == 0 && c.Field.IsRequired))
        {
            collection.AddRowCore(null);
        }

        extra = data;

        // The cursor starts in the first editable field.
        if (items.OfType<FormFieldRow>().Select(r => r.Value).FirstOrDefault(v => !v.IsReadOnly) is { } firstField)
        {
            firstField.FocusOnLoad = true;
        }

        loading = false;
        Recompute();
    }

    /// <summary>Shows the lookup window (set by the form window); returns true when an entry was picked.</summary>
    public Func<LookupViewModel, Task<bool>>? ShowLookup { get; set; }

    /// <summary>
    /// Loads the lookup lists used by the form, so values show their "code - description". A list
    /// that cannot be loaded is skipped (its window reports the problem when opened).
    /// </summary>
    public async Task LoadLookupsAsync(CancellationToken ct = default)
    {
        foreach (var name in AllValues().Where(v => v.HasLookup).Select(v => v.Field.Lookup!).Distinct())
        {
            try
            {
                await TableAsync(name, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Shown when the user opens the list.
            }
        }

        // Large lists hold only their first page: load the entries the form refers to.
        await ResolveAsync(AllValues().Where(v => v.HasLookup).Select(v => (v.Field, Canonical(v))), ct);
        Recompute();
    }

    /// <summary>Rows loaded at once by the lookup window (setting <c>lookups/pageSize</c>).</summary>
    public int LookupPageSize { get; init; } = LookupDefaults.PageSize;

    private static string Key(StructureField field, string value) => $"{field.Lookup}\n{field.LookupColumn}\n{value}";

    // Loads the entries of partial lookup lists that hold the given values (once per value).
    private async Task ResolveAsync(IEnumerable<(StructureField Field, string? Value)> values, CancellationToken ct = default)
    {
        if (lookups is null)
        {
            return;
        }

        foreach (var group in values
                     .Where(v => !string.IsNullOrWhiteSpace(v.Value) && tables.GetValueOrDefault(v.Field.Lookup!) is { IsPartial: true } && !looked.Contains(Key(v.Field, v.Value!)))
                     .GroupBy(v => (v.Field.Lookup!, v.Field.LookupColumn)))
        {
            var (name, column) = group.Key;
            try
            {
                tables[name] = await lookups.ResolveAsync(tables[name], column, group.Select(v => v.Value), ct);
                foreach (var (field, value) in group)
                {
                    looked.Add(Key(field, value!));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Not looked up again (no endless retries while typing); the save in the service checks again.
                foreach (var (field, value) in group)
                {
                    looked.Add(Key(field, value!));
                }
            }
        }
    }

    /// <summary>Opens the lookup window for <paramref name="value"/> and copies the picked entry into it and into the fields it fills.</summary>
    public async Task PickAsync(FormValue value)
    {
        if (!value.HasLookup || ShowLookup is null)
        {
            return;
        }

        LookupTable table;
        try
        {
            table = await TableAsync(value.Field.Lookup!, CancellationToken.None);
        }
        catch (UnknownLookupException ex)
        {
            Summary = Text.Format(Strings.Lookup_Unknown, ex.Name);
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Summary = Text.Format(Strings.Lookup_Failed, ex.Message);
            return;
        }

        var lookup = new LookupViewModel(table, value.Field.LookupColumn, Canonical(value), lookups, pageSize: LookupPageSize);
        var picked = await ShowLookup(lookup);
        if (lookup.IsChanged)
        {
            tables[table.Name] = lookup.Table;
            UpdateCaptions();
        }

        if (!picked || lookup.Result is not { } row)
        {
            return;
        }

        var siblings = Siblings(value);
        await ResolveAsync([(value.Field, row.Get(value.Field.LookupColumn))]);
        value.LoadCanonical(row.Get(value.Field.LookupColumn));
        foreach (var (target, column) in value.Field.LookupFill)
        {
            siblings.FirstOrDefault(s => s.Field.Code == target && !s.IsReadOnly)?.LoadCanonical(row.Get(column));
        }

        Recompute();
    }

    /// <summary>Raised with true after a successful save, false on cancel.</summary>
    public event Action<bool>? CloseRequested;

    /// <summary>Window title (structure and document).</summary>
    public string Title { get; }

    /// <summary>Groups of the form in structure order (fields before the first group form an untitled group).</summary>
    public ObservableCollection<FormGroup> Groups { get; } = [];

    /// <summary>Fields (<see cref="FormFieldRow"/>) and collections (<see cref="FormCollection"/>) in structure order.</summary>
    public IReadOnlyList<object> Items => items;

    private FormGroup AddGroup(string? label, StructureField? field)
    {
        var group = new FormGroup(label, field is not { IsCollapsed: true });
        Groups.Add(group);
        return group;
    }

    /// <summary>The checked data after <see cref="SaveCommand"/> succeeded.</summary>
    public JsonObject? Result { get; private set; }

    [RelayCommand]
    private async Task Save()
    {
        showErrors = true;
        Recompute();
        await resolving; // values of large lookup lists are checked on the server
        var result = Recompute();
        if (!result.IsValid)
        {
            return;
        }

        Result = result.Data;
        CloseRequested?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);

    private void OnValueChanged()
    {
        if (!loading)
        {
            Recompute();
        }
    }

    private StructuredDataResult Recompute()
    {
        var input = new JsonObject();

        // Properties that are not fields (older data) are passed on unchanged.
        foreach (var (key, value) in extra.Where(p => structure.ValueFields.All(f => f.Code != p.Key)))
        {
            input[key] = value?.DeepClone();
        }

        foreach (var section in items)
        {
            switch (section)
            {
                case FormFieldRow row:
                    input[row.Value.Field.Code] = row.Value.ToInput();
                    break;
                case FormCollection collection:
                    input[collection.Field.Code] = collection.ToInput();
                    break;
            }
        }

        var result = StructuredData.Normalize(structure, input, CultureInfo.CurrentCulture);
        var notInLookup = StructuredData.CheckLookups(structure, result.Data, name => tables.GetValueOrDefault(name));

        // A value not among the loaded entries of a large list is looked up on the server first.
        var unresolved = notInLookup.Where(e => e.Value is not null && tables.GetValueOrDefault(e.Field.Lookup!) is { IsPartial: true } && !looked.Contains(Key(e.Field, e.Value))).ToList();
        if (unresolved.Count > 0)
        {
            notInLookup = notInLookup.Except(unresolved).ToList();
            resolving = ResolveThenRecomputeAsync(unresolved.Select(e => (e.Field, e.Value)).ToList());
        }

        if (notInLookup.Count > 0)
        {
            result = result with { Errors = [.. result.Errors, .. notInLookup] };
        }
        last = result;
        UpdateCaptions();
        loading = true;
        try
        {
            foreach (var section in items)
            {
                switch (section)
                {
                    case FormFieldRow { Value: { IsReadOnly: true } value }:
                        value.Load(result.Data[value.Field.Code]);
                        break;
                    case FormCollection collection:
                        var items = result.Data[collection.Field.Code] as JsonArray ?? [];
                        for (var i = 0; i < collection.Rows.Count && i < items.Count; i++)
                        {
                            foreach (var cell in collection.Rows[i].Cells.Where(c => c.IsReadOnly))
                            {
                                cell.Load(items[i]?[cell.Field.Code]);
                            }
                        }

                        break;
                }
            }
        }
        finally
        {
            loading = false;
        }

        ShowErrors(result);
        return result;
    }

    private async Task ResolveThenRecomputeAsync(IReadOnlyList<(StructureField Field, string? Value)> values)
    {
        await ResolveAsync(values);
        Recompute();
    }

    private async Task<LookupTable> TableAsync(string name, CancellationToken ct)
    {
        if (!tables.TryGetValue(name, out var table))
        {
            table = lookups is null ? throw new UnknownLookupException(name) : await lookups.GetAsync(name, ct);
            tables[name] = table;
        }

        return table;
    }

    private IEnumerable<FormValue> AllValues() => items.SelectMany(section => section switch
    {
        FormFieldRow row => [row.Value],
        FormCollection collection => collection.Rows.SelectMany(r => r.Cells),
        _ => Enumerable.Empty<FormValue>(),
    });

    /// <summary>Fields on the same level: the top-level fields, or the cells of the same item.</summary>
    private IReadOnlyList<FormValue> Siblings(FormValue value) =>
        items.OfType<FormCollection>().SelectMany(c => c.Rows).FirstOrDefault(r => r.Cells.Contains(value))?.Cells
        ?? items.OfType<FormFieldRow>().Select(r => r.Value).ToList();

    /// <summary>The value in canonical form, as last checked (null when empty or invalid).</summary>
    private string? Canonical(FormValue value)
    {
        if (last is null)
        {
            return null;
        }

        foreach (var collection in items.OfType<FormCollection>())
        {
            var index = collection.Rows.IndexOf(collection.Rows.FirstOrDefault(r => r.Cells.Contains(value))!);
            if (index >= 0)
            {
                return (last.Data[collection.Field.Code] as JsonArray)?.ElementAtOrDefault(index)?[value.Field.Code] is { } node
                    ? StructuredData.ToCanonicalText(value.Field, node)
                    : null;
            }
        }

        return last.Data[value.Field.Code] is { } top ? StructuredData.ToCanonicalText(value.Field, top) : null;
    }

    private void UpdateCaptions()
    {
        foreach (var value in AllValues().Where(v => v.HasLookup))
        {
            value.LookupCaption = tables.TryGetValue(value.Field.Lookup!, out var table)
                ? table.CaptionOf(value.Field.LookupColumn, Canonical(value), CultureInfo.CurrentUICulture)
                : null;
        }
    }

    private void ShowErrors(StructuredDataResult result)
    {
        var errors = showErrors ? result.Errors : [];
        foreach (var section in items)
        {
            switch (section)
            {
                case FormFieldRow row:
                    row.Value.Error = Message(errors.FirstOrDefault(e => e.Item is null && e.Path == row.Value.Field.Code));
                    break;
                case FormCollection collection:
                    collection.Error = Message(errors.FirstOrDefault(e => e.Path == collection.Field.Code));
                    for (var i = 0; i < collection.Rows.Count; i++)
                    {
                        foreach (var cell in collection.Rows[i].Cells)
                        {
                            cell.Error = Message(errors.FirstOrDefault(e => e.Path == $"{collection.Field.Code}[{i + 1}].{cell.Field.Code}"));
                        }
                    }

                    break;
            }
        }

        Summary = errors.Count == 0
            ? null
            : Text.Format(Strings.Form_Errors, string.Join("; ", errors.Take(5).Select(e =>
                e.Item is { } item ? $"{Text.Format(Strings.Form_ItemNumber, item)} {e.Field.DisplayName}: {Message(e)}" : $"{e.Field.DisplayName}: {Message(e)}")));
    }

    /// <summary>Localized text of a validation problem.</summary>
    public static string? Message(StructuredDataError? error) => error?.Problem switch
    {
        null => null,
        StructuredDataProblem.Required => Strings.Form_Required,
        StructuredDataProblem.InvalidValue => Text.Format(Strings.Form_Invalid, error.Value),
        StructuredDataProblem.NotAllowed => Text.Format(Strings.Form_NotAllowed, error.Value),
        StructuredDataProblem.TooSmall => Text.Format(Strings.Form_TooSmall, error.Field.MinValue),
        StructuredDataProblem.TooLarge => Text.Format(Strings.Form_TooLarge, error.Field.MaxValue),
        StructuredDataProblem.InvalidFormat => Text.Format(Strings.Form_InvalidFormat, error.Value),
        StructuredDataProblem.TooManyDecimals => Text.Format(Strings.Form_TooManyDecimals, error.Field.Decimals),
        StructuredDataProblem.TooManyDigits => Text.Format(Strings.Form_TooManyDigits, error.Field.Digits - (error.Field.Decimals ?? 0)),
        StructuredDataProblem.NotInLookup => Text.Format(Strings.Form_NotInLookup, error.Value),
        _ => Text.Format(Strings.Form_TooManyItems, error.Field.MaxItems),
    };
}
