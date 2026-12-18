using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Docryx.AD;
using Docryx.Desktop.Resources;
using Docryx.DMS;
using Docryx.DMS.Model;

namespace Docryx.Desktop.ViewModels;

/// <summary>Row of the number series list.</summary>
/// <param name="Series">The series.</param>
/// <param name="Types">Localized names of its document types.</param>
/// <param name="NextNumber">The number it would issue now.</param>
public sealed record NumberSeriesRow(NumberSeries Series, string Types, string NextNumber)
{
    /// <summary>Code and name, marked when inactive or default.</summary>
    public string Title
    {
        get
        {
            var title = $"{Series.Code} · {Series.DisplayName}";
            title = Series.IsDefault ? Text.Format(Strings.Numbering_DefaultMark, title) : title;
            return Series.IsActive ? title : $"{title} ({Strings.Series_Inactive})";
        }
    }

    /// <summary>Format and next number.</summary>
    public string Detail => $"{Series.Format} → {Text.Format(Strings.Series_Preview, NextNumber)}";
}

/// <summary>Document type offered in the series form.</summary>
public sealed partial class TypeChoice(string code, string label, bool isChecked) : ObservableObject
{
    [ObservableProperty]
    private bool isChecked = isChecked;

    /// <summary>Document type code.</summary>
    public string Code { get; } = code;

    /// <summary>Localized name.</summary>
    public string Label { get; } = label;
}

/// <summary>
/// The "Number series" tab: lists the series (evidenční řady) and creates or changes them.
/// Errors are shown by the main view model (<paramref name="run"/>), which also owns the status bar.
/// </summary>
public sealed partial class NumberSeriesViewModel(
    DocumentService service,
    DocryxUser user,
    ReferenceCatalog types,
    Func<Func<Task>, Task> run,
    Action<string> status,
    Func<Task> changed) : ObservableObject
{
    private NumberSeries? editing;

    [ObservableProperty]
    private NumberSeriesRow? selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNew))]
    private bool canEditCode = true;

    [ObservableProperty]
    private string code = string.Empty;

    [ObservableProperty]
    private string nameCs = string.Empty;

    [ObservableProperty]
    private string nameEn = string.Empty;

    [ObservableProperty]
    private string format = "{YYYY}_{N:5}";

    [ObservableProperty]
    private Choice? reset;

    [ObservableProperty]
    private string startNumber = "1";

    [ObservableProperty]
    private bool isDefault;

    [ObservableProperty]
    private bool isActive = true;

    [ObservableProperty]
    private string preview = string.Empty;

    /// <summary>True while a new series is being entered.</summary>
    public bool IsNew => CanEditCode;

    /// <summary>All series.</summary>
    public ObservableCollection<NumberSeriesRow> Series { get; } = [];

    /// <summary>When the counter starts again (values are <see cref="NumberingReset"/> names).</summary>
    public ObservableCollection<Choice> ResetChoices { get; } =
    [
        new(nameof(NumberingReset.Yearly), Strings.Series_ResetYearly),
        new(nameof(NumberingReset.Monthly), Strings.Series_ResetMonthly),
        new(nameof(NumberingReset.Never), Strings.Series_ResetNever),
    ];

    /// <summary>Document types the series can be for.</summary>
    public ObservableCollection<TypeChoice> TypeChoices { get; } = [];

    /// <summary>Loads the list and starts with an empty form.</summary>
    public async Task LoadAsync(string? select = null)
    {
        Series.Clear();
        foreach (var series in await service.GetNumberSeriesAsync(user))
        {
            var names = string.Join(", ", series.DocumentTypes.Select(t => types.Find(t)?.DisplayName ?? t));
            Series.Add(new NumberSeriesRow(series, names, await service.PreviewNextNumberAsync(user, series.Code)));
        }

        Selected = Series.FirstOrDefault(r => r.Series.Code == select);
        if (Selected is null)
        {
            New();
        }
    }

    [RelayCommand]
    private void New()
    {
        Selected = null;
        Fill(null);
    }

    [RelayCommand]
    private Task SaveAsync() => run(async () =>
    {
        var creating = editing is null;
        if (!long.TryParse(StartNumber.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out var start) || start < 1)
        {
            status(Strings.Series_InvalidStartNumber);
            return;
        }

        // Other languages maintained in Squidex are kept; Czech and English come from the form.
        var names = new Dictionary<string, string>(editing?.Name ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase)
        {
            ["cs"] = NameCs.Trim(),
            ["en"] = NameEn.Trim(),
        };
        var definition = new NumberSeriesDefinition(
            Code.Trim(),
            names,
            Format.Trim(),
            Enum.Parse<NumberingReset>(Reset?.Id ?? nameof(NumberingReset.Yearly)),
            start,
            TypeChoices.Where(t => t.IsChecked).Select(t => t.Code).ToList(),
            IsDefault,
            IsActive);

        var saved = creating
            ? await service.CreateNumberSeriesAsync(user, definition)
            : await service.UpdateNumberSeriesAsync(user, editing!.Code, definition);
        await LoadAsync(saved.Code);
        await changed();
        status(Text.Format(creating ? Strings.Series_Created : Strings.Series_Updated, saved.Code));
    });

    partial void OnSelectedChanged(NumberSeriesRow? value)
    {
        if (value is not null)
        {
            Fill(value.Series);
        }
    }

    partial void OnFormatChanged(string value) => UpdatePreview();

    partial void OnResetChanged(Choice? value) => UpdatePreview();

    partial void OnStartNumberChanged(string value) => UpdatePreview();

    private void Fill(NumberSeries? series)
    {
        editing = series;
        CanEditCode = series is null;
        Code = series?.Code ?? string.Empty;
        NameCs = series?.Name.GetValueOrDefault("cs") ?? string.Empty;
        NameEn = series?.Name.GetValueOrDefault("en") ?? string.Empty;
        Format = series?.Format ?? "{YYYY}_{N:5}";
        Reset = ResetChoices.First(c => c.Id == (series?.Reset ?? NumberingReset.Yearly).ToString());
        StartNumber = (series?.StartNumber ?? 1).ToString(CultureInfo.CurrentCulture);
        IsDefault = series?.IsDefault ?? false;
        IsActive = series?.IsActive ?? true;

        TypeChoices.Clear();
        foreach (var type in types.All.Where(t => t.IsActive || series?.AppliesTo(t.Code) == true))
        {
            TypeChoices.Add(new TypeChoice(type.Code, type.DisplayName, series?.AppliesTo(type.Code) == true));
        }

        UpdatePreview();
    }

    private void UpdatePreview()
    {
        // Existing series show the real next number in the list; the form shows how the format looks.
        _ = long.TryParse(StartNumber?.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out var start);
        try
        {
            var reset = Enum.Parse<NumberingReset>(Reset?.Id ?? nameof(NumberingReset.Yearly));
            Preview = Text.Format(Strings.Series_PreviewSample, service.PreviewFormat(Format ?? string.Empty, reset, Math.Max(1, start)));
        }
        catch (InvalidNumberFormatException)
        {
            Preview = Strings.Series_PreviewInvalid;
        }
    }
}
