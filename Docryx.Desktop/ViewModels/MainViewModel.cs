using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Docryx.AD;
using Docryx.Desktop.Resources;
using Docryx.DMS;
using Docryx.DMS.Model;
using Microsoft.Extensions.DependencyInjection;

namespace Docryx.Desktop.ViewModels;

/// <summary>Row of the version list.</summary>
public sealed record VersionRow(long Number, string Change, string ContentId, string CreatedBy, DateTimeOffset CreatedAt, string? Comment, bool IsCurrent)
{
    /// <summary>Localized version label, e.g. "v3".</summary>
    public string Label => Text.Format(Strings.Versions_Number, Number);
}

/// <summary>Row of the document list.</summary>
/// <param name="Header">The document.</param>
/// <param name="TypeName">Localized name of the document type (from Squidex).</param>
public sealed record DocumentRow(DocumentHeader Header, string TypeName)
{
    /// <summary>Document title, marked when the document is deleted.</summary>
    public string Title => Header.IsDeleted ? $"{Header.Title} ({Strings.Document_DeletedMark})" : Header.Title;

    /// <summary>Localized "current version" line.</summary>
    public string CurrentVersionText => Text.Format(Strings.Document_CurrentVersion, Header.CurrentVersion);
}

/// <summary>Read-only row of the document record (base fields common to all document types).</summary>
/// <param name="Label">Localized label.</param>
/// <param name="Value">Formatted value.</param>
public sealed record BaseInfoRow(string Label, string Value);

/// <summary>Editable row of a metadata field of the document type's data dictionary.</summary>
public sealed partial class MetadataFieldRow(string code, string label, string typeHint, string? original) : ObservableObject
{
    [ObservableProperty]
    private string value = original ?? string.Empty;

    /// <summary>Language-neutral field name (Squidex schema field).</summary>
    public string Code { get; } = code;

    /// <summary>Localized label.</summary>
    public string Label { get; } = label;

    /// <summary>Localized data type hint, empty for text.</summary>
    public string TypeHint { get; } = typeHint;

    /// <summary>Stored value when the row was loaded.</summary>
    public string Original { get; } = original ?? string.Empty;

    /// <summary>Whether the user changed the value.</summary>
    public bool IsChanged => !string.Equals(Value.Trim(), Original, StringComparison.Ordinal);
}

/// <summary>
/// Main screen: sign-in, document list and detail (version series and current metadata).
/// UI texts come from <see cref="Strings"/> (resx); names of document types and metadata fields
/// come localized from Squidex.
/// </summary>
public sealed partial class MainViewModel(Composition composition, FileDialogs dialogs) : ObservableObject
{
    private DocumentService? service;
    private DocryxUser? user;
    private ReferenceCatalog? types;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedOut))]
    private bool isSignedIn;

    [ObservableProperty]
    private string clientId = string.Empty;

    [ObservableProperty]
    private string clientSecret = string.Empty;

    [ObservableProperty]
    private string status = Strings.SignIn_Hint;

    [ObservableProperty]
    private string newTitle = string.Empty;

    [ObservableProperty]
    private ReferenceItem? newType;

    [ObservableProperty]
    private bool hasNoFields;

    [ObservableProperty]
    private DocumentRow? selected;

    [ObservableProperty]
    private string reason = string.Empty;

    [ObservableProperty]
    private bool showDeleted;

    /// <summary>True until the user signs in.</summary>
    public bool IsSignedOut => !IsSignedIn;

    /// <summary>Active document types offered when creating a document.</summary>
    public ObservableCollection<ReferenceItem> DocumentTypes { get; } = [];


    /// <summary>Documents visible to the user.</summary>
    public ObservableCollection<DocumentRow> Documents { get; } = [];

    /// <summary>Version series of the selected document, newest first.</summary>
    public ObservableCollection<VersionRow> Versions { get; } = [];

    /// <summary>Editable metadata fields of the selected document (its type's data dictionary).</summary>
    public ObservableCollection<MetadataFieldRow> Fields { get; } = [];

    /// <summary>Base fields of the selected document: created, edited, deleted, version, content.</summary>
    public ObservableCollection<BaseInfoRow> BaseInfo { get; } = [];

    [RelayCommand]
    private Task SignInAsync() => RunAsync(async () =>
    {
        var services = composition.CreateConnected();
        var authenticated = await services.GetRequiredService<IDocryxAuthenticator>()
            .AuthenticateAsync(new DocryxCredentials(ClientId, ClientSecret));

        ClientSecret = string.Empty;
        try
        {
            await StartAsync(services, authenticated);
        }
        catch (Exception ex) when (ex is not DocryxAccessDeniedException)
        {
            // Sign-in worked, but the DMS could not reach Squidex/MongoDB with its own settings.
            throw new ServiceConnectionException(ex);
        }
    });

    [RelayCommand]
    private Task StartDemoAsync() => RunAsync(async () =>
    {
        var services = composition.CreateDemo();
        await Composition.SeedDemoAsync(services);
        await StartAsync(services, Composition.DemoUser);
    });

    [RelayCommand]
    private Task RefreshAsync() => RunAsync(() => RefreshCoreAsync(Selected?.Header.Id));

    [RelayCommand]
    private async Task CreateDocumentAsync()
    {
        if (string.IsNullOrWhiteSpace(NewTitle) || NewType is null)
        {
            Status = Strings.Document_MissingInput;
            return;
        }

        var file = await dialogs.OpenAsync(Strings.Document_PickContent);
        if (file is null)
        {
            return;
        }

        await RunAsync(async () =>
        {
            await using var stream = file.Value.Stream;
            var created = await Service.CreateAsync(User, new NewDocument(
                NewTitle,
                NewType.Code,
                new ContentUpload(file.Value.Name, MediaTypes.FromFileName(file.Value.Name), stream)));

            NewTitle = string.Empty;
            await RefreshCoreAsync(created.Id);
            Status = Text.Format(Strings.Document_Created, created.Title);
        });
    }

    [RelayCommand]
    private async Task AddVersionAsync()
    {
        if (Selected?.Header is not { } document)
        {
            return;
        }

        var file = await dialogs.OpenAsync(Strings.Versions_PickContent);
        if (file is null)
        {
            return;
        }

        await RunAsync(async () =>
        {
            await using var stream = file.Value.Stream;
            var version = await Service.AddContentAsync(User, document.Id,
                new ContentUpload(file.Value.Name, MediaTypes.FromFileName(file.Value.Name), stream), TakeReason());
            await RefreshCoreAsync(document.Id);
            Status = Text.Format(Strings.Versions_Added, version.Number);
        });
    }

    [RelayCommand]
    private async Task SaveMetadataAsync()
    {
        if (Selected?.Header is not { } document)
        {
            return;
        }

        // All changed fields are saved together as one new metadata entry (one version).
        var changes = Fields.Where(f => f.IsChanged).ToDictionary(f => f.Code, f => f.Value, StringComparer.Ordinal);
        if (changes.Count == 0)
        {
            Status = Strings.Metadata_NothingChanged;
            return;
        }

        await RunAsync(async () =>
        {
            var version = await Service.AddMetadataAsync(User, document.Id, new MetadataChange(Values: changes), TakeReason());
            await RefreshCoreAsync(document.Id);
            Status = Text.Format(Strings.Metadata_Appended, version.Number);
        });
    }

    [RelayCommand]
    private Task DeleteAsync() => ChangeStateAsync(delete: true);

    [RelayCommand]
    private Task RestoreAsync() => ChangeStateAsync(delete: false);

    [RelayCommand]
    private Task VerifyAsync() => Selected?.Header is not { } document ? Task.CompletedTask : RunAsync(async () =>
    {
        var result = await Service.VerifyAsync(User, document.Id);
        Status = result.IsValid
            ? Strings.Document_VerifyOk
            : Text.Format(Strings.Document_VerifyFailed, string.Join(" ", result.Problems));
    });

    partial void OnShowDeletedChanged(bool value) => _ = RunAsync(() => RefreshCoreAsync(Selected?.Header.Id));

    private async Task ChangeStateAsync(bool delete)
    {
        if (Selected?.Header is not { } document)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(Reason))
        {
            Status = Strings.Document_ReasonRequired;
            return;
        }

        await RunAsync(async () =>
        {
            var version = delete
                ? await Service.DeleteAsync(User, document.Id, Reason)
                : await Service.RestoreAsync(User, document.Id, Reason);
            Reason = string.Empty;
            if (delete)
            {
                ShowDeleted = true; // keep the deleted document visible so it can be inspected or restored
            }

            await RefreshCoreAsync(document.Id);
            Status = Text.Format(delete ? Strings.Document_DeletedDone : Strings.Document_RestoredDone, version.Number);
        });
    }

    private string? TakeReason()
    {
        var value = string.IsNullOrWhiteSpace(Reason) ? null : Reason;
        Reason = string.Empty;
        return value;
    }

    [RelayCommand]
    private Task SaveContentAsync(VersionRow? row) => row is null ? Task.CompletedTask : RunAsync(async () =>
    {
        await using var content = await Service.OpenContentAsync(User, row.ContentId);
        if (content is not null && await dialogs.SaveAsync(content.Info.FileName, content.Stream))
        {
            Status = Text.Format(Strings.Versions_Saved, content.Info.FileName, row.Number);
        }
    });

    partial void OnSelectedChanged(DocumentRow? value) => _ = RunAsync(() => LoadDetailAsync(value?.Header));

    private DocumentService Service => service ?? throw new InvalidOperationException(Strings.Error_NotSignedIn);

    private DocryxUser User => user ?? throw new InvalidOperationException(Strings.Error_NotSignedIn);

    private async Task StartAsync(IServiceProvider services, DocryxUser signedIn)
    {
        service = services.GetRequiredService<DocumentService>();
        user = signedIn;

        types = await service.GetDocumentTypesAsync();
        Replace(DocumentTypes, types.Active);
        NewType = DocumentTypes.FirstOrDefault();

        IsSignedIn = true;
        Status = Text.Format(Strings.SignIn_Success, signedIn.DisplayName, signedIn.Role);
        await RefreshCoreAsync(null);
    }

    private async Task RefreshCoreAsync(string? select)
    {
        Replace(Documents, (await Service.ListAsync(User, ShowDeleted)).Select(d =>
            new DocumentRow(d, types?.Find(d.DocumentType)?.DisplayName ?? d.DocumentType)));
        Selected = Documents.FirstOrDefault(d => d.Header.Id == select) ?? Documents.FirstOrDefault();
    }

    private async Task LoadDetailAsync(DocumentHeader? document)
    {
        Versions.Clear();
        Fields.Clear();
        BaseInfo.Clear();
        HasNoFields = false;
        if (document is null || service is null)
        {
            return;
        }

        foreach (var v in (await Service.GetVersionsAsync(User, document.Id)).Reverse())
        {
            Versions.Add(new VersionRow(v.Number, ActionText(v.Action), v.ContentId, v.CreatedBy, v.CreatedAt, v.Comment, v.Number == document.CurrentVersion));
        }

        if (await Service.GetMetadataAsync(User, document.Id) is not { } entry)
        {
            return;
        }

        BaseInfo.Add(new BaseInfoRow(Strings.Base_Created, Text.Format(Strings.Base_ByAt, entry.CreatedBy, entry.CreatedAt.ToLocalTime())));
        BaseInfo.Add(new BaseInfoRow(Strings.Base_Modified, Text.Format(Strings.Base_ByAt, entry.ModifiedBy, entry.ModifiedAt.ToLocalTime())));
        if (entry.DeletedAt is { } deletedAt)
        {
            BaseInfo.Add(new BaseInfoRow(Strings.Base_Deleted, Text.Format(Strings.Base_ByAt, entry.DeletedBy, deletedAt.ToLocalTime())));
        }

        BaseInfo.Add(new BaseInfoRow(Strings.Base_Version, Text.Format(Strings.Versions_Number, entry.VersionNumber)));
        BaseInfo.Add(new BaseInfoRow(Strings.Base_Content, $"{entry.Content.FileName} ({entry.Content.ContentId})"));

        // Editable fields come from the type's data dictionary (a Squidex schema); values that are
        // not fields of it (older data) are shown after them so nothing is hidden.
        var dictionary = await Service.GetDataDictionaryAsync(entry.DocumentType);
        BaseInfo.Add(new BaseInfoRow(Strings.Base_Dictionary, dictionary.Name));
        foreach (var field in dictionary.Fields)
        {
            Fields.Add(new MetadataFieldRow(field.Code, field.DisplayName, TypeHint(field.Type),
                MetadataValues.ToDisplay(field.Type, entry.Values.GetValueOrDefault(field.Code))));
        }

        foreach (var (key, value) in entry.Values.Where(p => dictionary.Find(p.Key) is null).OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            Fields.Add(new MetadataFieldRow(key, key, string.Empty, value));
        }

        HasNoFields = Fields.Count == 0;
    }

    private static string TypeHint(MetadataFieldType type) => type switch
    {
        MetadataFieldType.Number => Strings.Metadata_TypeNumber,
        MetadataFieldType.Date => Strings.Metadata_TypeDate,
        MetadataFieldType.Boolean => Strings.Metadata_TypeBoolean,
        _ => string.Empty,
    };

    private static string ActionText(DocumentAction action) => action switch
    {
        DocumentAction.Created => Strings.Change_Created,
        DocumentAction.ContentAdded => Strings.Change_ContentAdded,
        DocumentAction.MetadataChanged => Strings.Change_MetadataChanged,
        DocumentAction.Deleted => Strings.Change_Deleted,
        DocumentAction.Restored => Strings.Change_Restored,
        _ => action.ToString(),
    };

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }

    private async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            // Show every failure in the status bar (localized where we know the cause) instead of crashing.
            Status = ex switch
            {
                DocryxAuthenticationException => Text.Format(Strings.Error_SignInFailed, Composition.LoadConfiguration()["Squidex:Url"]),
                ServiceConnectionException s => Text.Format(Strings.Error_ServiceConnection, s.InnerException?.Message),
                DocryxAccessDeniedException => Strings.Error_AccessDenied,
                UnknownReferenceException u => Text.Format(Strings.Error_UnknownType, u.Code),
                MetadataValueException v => Text.Format(Strings.Error_InvalidValue, v.Field, v.Value, TypeHint(v.Type)),
                UnknownMetadataFieldException f => Text.Format(Strings.Error_UnknownField, f.Field, f.Dictionary),
                DMS.Abstractions.UnknownDataDictionaryException d => Text.Format(Strings.Error_UnknownDictionary, d.Name),
                DMS.Abstractions.DocumentDeletedException => Strings.Error_DocumentDeleted,
                ContentTooLargeException t => Text.Format(Strings.Error_TooLarge, t.MaxBytes / (1024 * 1024)),
                _ => Text.Format(Strings.Error_Unexpected, ex.Message),
            };
        }
    }
}

/// <summary>Sign-in succeeded but loading data with the DMS service settings failed.</summary>
internal sealed class ServiceConnectionException(Exception inner) : Exception(inner.Message, inner);

/// <summary>Formats resource strings with the current UI culture.</summary>
internal static class Text
{
    public static string Format(string format, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, format, args);
}
