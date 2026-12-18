using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Docryx.Desktop.Resources;
using Docryx.DMS;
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
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? error;

    /// <summary>Set to move the keyboard focus to this value's editor when it appears.</summary>
    [ObservableProperty]
    private bool focusOnLoad;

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

    /// <summary>Reports a change so computed values are refreshed.</summary>
    protected void Changed() => changed();

    /// <summary>Creates the editor value for a field.</summary>
    public static FormValue Create(StructureField field, Action changed) => field switch
    {
        { Type: StructureFieldType.Boolean } => new FormBoolean(field, changed),
        { Type: StructureFieldType.Date } => new FormDate(field, changed),
        { Type: StructureFieldType.Number } => new FormNumber(field, changed),
        { AllowedValues.Count: > 0 } => new FormChoice(field, changed),
        _ => new FormText(field, changed),
    };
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

/// <summary>A labelled top-level field of the form.</summary>
/// <param name="Value">The editable value.</param>
public sealed record FormFieldRow(FormValue Value);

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
public sealed partial class FormCollection(StructureField field, Action changed) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? error;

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
        var cells = Field.Fields.Select(f => FormValue.Create(f, changed)).ToList();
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
    private readonly JsonObject extra;
    private bool loading = true;
    private bool showErrors;

    [ObservableProperty]
    private string? summary;

    /// <summary>Builds the form, filled with <paramref name="data"/> or with default values.</summary>
    public StructuredFormViewModel(ContentStructure structure, string title, JsonObject? data)
    {
        this.structure = structure;
        Title = title;
        data ??= StructuredData.CreateEmpty(structure);
        foreach (var field in structure.Fields)
        {
            if (field.Type == StructureFieldType.Collection)
            {
                var collection = new FormCollection(field, OnValueChanged);
                foreach (var item in (data[field.Code] as JsonArray ?? []).OfType<JsonObject>())
                {
                    collection.AddRowCore(item);
                }

                Sections.Add(collection);
            }
            else
            {
                var value = FormValue.Create(field, OnValueChanged);
                value.Load(data[field.Code]);
                Sections.Add(new FormFieldRow(value));
            }
        }

        // Data of a new document start with one empty item, ready to be filled.
        foreach (var collection in Sections.OfType<FormCollection>().Where(c => c.Rows.Count == 0 && c.Field.IsRequired))
        {
            collection.AddRowCore(null);
        }

        extra = data;

        // The cursor starts in the first editable field.
        if (Sections.OfType<FormFieldRow>().Select(r => r.Value).FirstOrDefault(v => !v.IsReadOnly) is { } firstField)
        {
            firstField.FocusOnLoad = true;
        }

        loading = false;
        Recompute();
    }

    /// <summary>Raised with true after a successful save, false on cancel.</summary>
    public event Action<bool>? CloseRequested;

    /// <summary>Window title (structure and document).</summary>
    public string Title { get; }

    /// <summary>Fields (<see cref="FormFieldRow"/>) and collections (<see cref="FormCollection"/>) in structure order.</summary>
    public ObservableCollection<object> Sections { get; } = [];

    /// <summary>The checked data after <see cref="SaveCommand"/> succeeded.</summary>
    public JsonObject? Result { get; private set; }

    [RelayCommand]
    private void Save()
    {
        showErrors = true;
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
        foreach (var (key, value) in extra.Where(p => structure.Fields.All(f => f.Code != p.Key)))
        {
            input[key] = value?.DeepClone();
        }

        foreach (var section in Sections)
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
        loading = true;
        try
        {
            foreach (var section in Sections)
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

    private void ShowErrors(StructuredDataResult result)
    {
        var errors = showErrors ? result.Errors : [];
        foreach (var section in Sections)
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
        _ => Text.Format(Strings.Form_TooManyItems, error.Field.MaxItems),
    };
}
