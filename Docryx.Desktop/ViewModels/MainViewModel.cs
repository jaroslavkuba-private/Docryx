using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Docryx.AD;
using Docryx.AD.Access;
using Docryx.AD.Local;
using Docryx.Desktop.Resources;
using Docryx.DMS;
using Docryx.DMS.Model;
using Docryx.DMS.Structures;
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

    /// <summary>Document number (empty when the document has none).</summary>
    public string Number => Header.DocumentNumber ?? string.Empty;

    /// <summary>Whether the document has a number.</summary>
    public bool HasNumber => Header.DocumentNumber is not null;

    /// <summary>Localized "current version" line.</summary>
    public string CurrentVersionText => Text.Format(Strings.Document_CurrentVersion, Header.CurrentVersion);
}

/// <summary>Node of the folder tree; the first node (id null) stands for all documents.</summary>
public sealed partial class FolderNode(string? id, string name) : ObservableObject
{
    /// <summary>Whether the subfolders are shown (all expanded at first).</summary>
    [ObservableProperty]
    private bool isExpanded = true;

    /// <summary>Folder id, or null for "all documents".</summary>
    public string? Id { get; } = id;

    /// <summary>Folder name.</summary>
    public string Name { get; } = name;

    /// <summary>Subfolders.</summary>
    public ObservableCollection<FolderNode> Children { get; } = [];
}

/// <summary>Choice in a flat list (e.g. folder path), with null/empty meaning "none" or "all".</summary>
/// <param name="Id">Folder id or other code.</param>
/// <param name="Label">Localized label or path.</param>
public sealed record Choice(string? Id, string Label)
{
    /// <inheritdoc />
    public override string ToString() => Label;
}

/// <summary>Editable right on the selected document.</summary>
public sealed partial class AccessRow(PrincipalKind kind, string principal, Choice level) : ObservableObject
{
    [ObservableProperty]
    private Choice level = level;

    /// <summary>User or role.</summary>
    public PrincipalKind Kind { get; } = kind;

    /// <summary>User id or role code.</summary>
    public string Principal { get; } = principal;

    /// <summary>Localized kind and principal, e.g. "Role: accounting".</summary>
    public string Label => $"{(Kind == PrincipalKind.Role ? Strings.Access_Role : Strings.Access_User)}: {Principal}";

    /// <summary>The right as stored.</summary>
    public AccessEntry ToEntry() => new(Kind, Principal, Enum.Parse<AccessLevel>(Level.Id!));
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
public sealed partial class MainViewModel(Composition composition, FileDialogs dialogs, FormDialogs forms) : ObservableObject
{
    private DocumentService? service;
    private StructuredDocumentService? structured;
    private Docryx.DMS.Lookups.LookupService? lookups;
    private DocryxUser? user;
    private ReferenceCatalog? types;
    private ReferenceCatalog? fieldLabels;
    private FolderTree? folderTree;
    private string? loadedFolderId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedOut))]
    private bool isSignedIn;

    /// <summary>Hamburger menu with the sections of the application.</summary>
    public MainMenuViewModel Menu { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPin))]
    private string clientId = LocalStore.LastClientId ?? string.Empty;

    [ObservableProperty]
    private string pin = string.Empty;

    [ObservableProperty]
    private string newPin = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPin))]
    private int pinVersion;

    /// <summary>Remembered user and PIN on this computer.</summary>
    private static LocalSignInStore LocalStore { get; } = LocalSignInStore.ForCurrentUser();

    /// <summary>Whether the typed client can sign in with a PIN on this computer.</summary>
    public bool HasPin => PinVersion >= 0 && LocalStore.HasPin(ClientId);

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

    /// <summary>Whether documents of <see cref="NewType"/> can be created with a generated form.</summary>
    [ObservableProperty]
    private bool newTypeHasForm;

    /// <summary>Whether the selected document's type has a form (content structure).</summary>
    [ObservableProperty]
    private bool canEditForm;

    [ObservableProperty]
    private Choice? newSeries;

    [ObservableProperty]
    private Choice? assignSeries;

    [ObservableProperty]
    private bool canAssignNumber;

    [ObservableProperty]
    private NumberSeriesViewModel? numberSeries;

    /// <summary>The Lookup lists tab (register of číselníky), after sign-in.</summary>
    [ObservableProperty]
    private LookupListsViewModel? lookupLists;

    [ObservableProperty]
    private FolderNode? selectedFolder;

    [ObservableProperty]
    private string folderName = string.Empty;

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private string keywordText = string.Empty;

    private CancellationTokenSource? searchDelay;
    private IReadOnlyList<string> allKeywords = [];

    [ObservableProperty]
    private Choice? documentFolder;

    [ObservableProperty]
    private ReferenceItem? fieldToAdd;

    [ObservableProperty]
    private Choice? newAccessKind;

    [ObservableProperty]
    private string newAccessPrincipal = string.Empty;

    [ObservableProperty]
    private Choice? newAccessLevel;

    private IReadOnlyList<AccessEntry> loadedAccess = [];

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


    /// <summary>Number series offered when creating a document of <see cref="NewType"/> (last entry = no number).</summary>
    public ObservableCollection<Choice> NewSeriesChoices { get; } = [];

    /// <summary>Number series the selected document (which has no number yet) can be numbered from.</summary>
    public ObservableCollection<Choice> AssignSeriesChoices { get; } = [];

    /// <summary>Folder tree; the first node shows all documents.</summary>
    public ObservableCollection<FolderNode> Folders { get; } = [];

    /// <summary>Folders a document can be moved to (first entry = no folder).</summary>
    public ObservableCollection<Choice> FolderChoices { get; } = [];

    /// <summary>Keywords of the selected document as edited (shown as chips).</summary>
    public ObservableCollection<string> Keywords { get; } = [];

    /// <summary>Keywords used on documents, offered for a quick add.</summary>
    public ObservableCollection<string> KnownKeywords { get; } = [];

    /// <summary>Known metadata fields (Squidex <c>metadata-fields</c>) that can be added to the selected document.</summary>
    public ObservableCollection<ReferenceItem> MoreFields { get; } = [];

    /// <summary>Access levels offered for document rights.</summary>
    public IReadOnlyList<Choice> Levels { get; } =
    [
        new(nameof(AccessLevel.None), Strings.Level_None),
        new(nameof(AccessLevel.Read), Strings.Level_Read),
        new(nameof(AccessLevel.Edit), Strings.Level_Edit),
        new(nameof(AccessLevel.Delete), Strings.Level_Delete),
    ];

    /// <summary>Kinds of principals for a new right.</summary>
    public IReadOnlyList<Choice> PrincipalKinds { get; } =
    [
        new(nameof(PrincipalKind.User), Strings.Access_User),
        new(nameof(PrincipalKind.Role), Strings.Access_Role),
    ];

    /// <summary>Rights on the selected document.</summary>
    public ObservableCollection<AccessRow> AccessRows { get; } = [];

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
        if (NewPin.Length > 0 && !LocalSignInStore.IsValidPin(NewPin))
        {
            Status = Strings.Pin_Invalid;
            return;
        }

        var credentials = new DocryxCredentials(ClientId.Trim(), ClientSecret);
        await ConnectAsync(credentials, () =>
        {
            LocalStore.Remember(credentials.ClientId);
            if (NewPin.Length > 0)
            {
                LocalStore.SetPin(credentials.ClientId, credentials.ClientSecret, NewPin);
            }
        });
    });

    [RelayCommand]
    private Task SignInWithPinAsync() => RunAsync(async () =>
    {
        DocryxCredentials credentials;
        try
        {
            credentials = LocalStore.Unlock(ClientId, Pin);
        }
        catch (WrongPinException ex)
        {
            Pin = string.Empty;
            PinVersion++;
            Status = ex.RemainingAttempts > 0 ? Text.Format(Strings.Pin_Wrong, ex.RemainingAttempts) : Strings.Pin_Removed;
            return;
        }

        await ConnectAsync(credentials, () => LocalStore.Remember(credentials.ClientId));
    });

    [RelayCommand]
    private void ForgetPin()
    {
        LocalStore.ForgetPin();
        Pin = string.Empty;
        PinVersion++;
        Status = Strings.Pin_Forgotten;
    }

    private async Task ConnectAsync(DocryxCredentials credentials, Action onAuthenticated)
    {
        var services = composition.CreateConnected();
        var authenticated = await services.GetRequiredService<IDocryxAuthenticator>().AuthenticateAsync(credentials);

        onAuthenticated();
        ClientSecret = Pin = NewPin = string.Empty;
        try
        {
            await StartAsync(services, authenticated);
        }
        catch (Exception ex) when (ex is not DocryxAccessDeniedException)
        {
            // Sign-in worked, but the DMS could not reach Squidex/MongoDB with its own settings.
            throw new ServiceConnectionException(ex);
        }
    }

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
                new ContentUpload(file.Value.Name, MediaTypes.FromFileName(file.Value.Name), stream),
                FolderId: SelectedFolder?.Id,
                NumberSeries: NewSeries?.Id ?? string.Empty));

            NewTitle = string.Empty;
            await RefreshCoreAsync(created.Id);
            Status = created.DocumentNumber is { } number
                ? Text.Format(Strings.Document_Created, $"{number} · {created.Title}")
                : Text.Format(Strings.Document_Created, created.Title);
        });
    }

    /// <summary>Creates a document whose content is filled in a form generated from the type's content structure.</summary>
    [RelayCommand]
    private Task CreateFromFormAsync() => RunAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(NewTitle) || NewType is null)
        {
            Status = Strings.Document_MissingInput;
            return;
        }

        var type = NewType;
        if (await Structured.GetStructureAsync(type.Code) is not { } structure)
        {
            Status = Text.Format(Strings.Form_NoStructure, type.DisplayName);
            return;
        }

        var data = await forms.ShowAsync(new StructuredFormViewModel(structure, Text.Format(Strings.Form_Title, type.DisplayName, NewTitle.Trim()), null, lookups) { LookupPageSize = LookupPageSize });
        if (data is null)
        {
            return;
        }

        var created = await Structured.CreateAsync(User, new NewStructuredDocument(
            NewTitle, type.Code, data, FolderId: SelectedFolder?.Id, NumberSeries: NewSeries?.Id ?? string.Empty), CultureInfo.CurrentCulture);
        NewTitle = string.Empty;
        await RefreshCoreAsync(created.Id);
        Status = created.DocumentNumber is { } number
            ? Text.Format(Strings.Document_Created, $"{number} · {created.Title}")
            : Text.Format(Strings.Document_Created, created.Title);
    });

    /// <summary>Opens the form of the selected document; saving stores the data as a new content version.</summary>
    [RelayCommand]
    private Task EditFormAsync() => Selected?.Header is not { } document ? Task.CompletedTask : RunAsync(async () =>
    {
        var typeName = types?.Find(document.DocumentType)?.DisplayName ?? document.DocumentType;
        if (await Structured.GetStructureAsync(document.DocumentType) is not { } structure)
        {
            Status = Text.Format(Strings.Form_NoStructure, typeName);
            return;
        }

        var current = await Structured.GetAsync(User, document.Id);
        if (current is null)
        {
            Status = Strings.Form_FileContent;
        }

        var title = document.DocumentNumber is { } number ? $"{number} · {document.Title}" : document.Title;
        var data = await forms.ShowAsync(new StructuredFormViewModel(structure, Text.Format(Strings.Form_Title, typeName, title), current?.Data, lookups) { LookupPageSize = LookupPageSize });
        if (data is null)
        {
            return;
        }

        var version = await Structured.SaveAsync(User, document.Id, data, TakeReason(), CultureInfo.CurrentCulture);
        if (version is null)
        {
            Status = Strings.Form_Unchanged;
            return;
        }

        await RefreshCoreAsync(document.Id);
        Status = Text.Format(Strings.Form_Saved, version.Number);
    });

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

        // All changes (fields, folder, keywords, rights) are saved together as one new metadata entry (one version).
        var changes = Fields.Where(f => f.IsChanged).ToDictionary(f => f.Code, f => f.Value, StringComparer.Ordinal);
        var folder = DocumentFolder?.Id ?? string.Empty;
        var folderChanged = folder != (loadedFolderId ?? string.Empty);
        AddKeyword(); // a word typed but not confirmed with Enter is saved too
        var newKeywords = DocumentService.NormalizeKeywords(Keywords);
        var keywordsChanged = !newKeywords.SequenceEqual(DocumentService.NormalizeKeywords(document.Keywords), StringComparer.Ordinal);
        var newAccess = AccessRows.Select(r => r.ToEntry()).ToList();
        var accessChanged = !newAccess.OrderBy(e => e.Kind).ThenBy(e => e.Principal, StringComparer.OrdinalIgnoreCase)
            .SequenceEqual(loadedAccess.OrderBy(e => e.Kind).ThenBy(e => e.Principal, StringComparer.OrdinalIgnoreCase));
        if (changes.Count == 0 && !folderChanged && !keywordsChanged && !accessChanged)
        {
            Status = Strings.Metadata_NothingChanged;
            return;
        }

        await RunAsync(async () =>
        {
            var version = await Service.AddMetadataAsync(User, document.Id, new MetadataChange(
                Values: changes.Count > 0 ? changes : null,
                FolderId: folderChanged ? folder : null,
                Keywords: keywordsChanged ? newKeywords : null,
                Access: accessChanged ? newAccess : null), TakeReason());
            await RefreshCoreAsync(document.Id);
            Status = Text.Format(Strings.Metadata_Appended, version.Number);
        });
    }

    /// <summary>Adds the typed text as one keyword (it may have several words); bound to Enter.</summary>
    [RelayCommand]
    private void AddKeyword() => AddKeywordCore(KeywordText);

    /// <summary>Adds a keyword picked from the known keywords.</summary>
    [RelayCommand]
    private void PickKeyword(string word) => AddKeywordCore(word);

    /// <summary>Removes a keyword chip.</summary>
    [RelayCommand]
    private void RemoveKeyword(string word)
    {
        Keywords.Remove(word);
        UpdateKnownKeywords();
    }

    private void UpdateKnownKeywords() =>
        Replace(KnownKeywords, allKeywords.Where(k => !Keywords.Contains(k, StringComparer.CurrentCultureIgnoreCase)).Take(30));

    private void AddKeywordCore(string? text)
    {
        var word = string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (word.Length == 0)
        {
            return;
        }

        if (word.Length > DocumentService.MaxKeywordLength)
        {
            Status = Text.Format(Strings.Keywords_TooLong, DocumentService.MaxKeywordLength);
            return;
        }

        if (!Keywords.Contains(word, StringComparer.CurrentCultureIgnoreCase))
        {
            Keywords.Add(word);
            UpdateKnownKeywords();
        }

        if (ReferenceEquals(text, KeywordText))
        {
            KeywordText = string.Empty;
        }
    }

    [RelayCommand]
    private void AddField()
    {
        if (FieldToAdd is not { } field || Fields.Any(f => f.Code == field.Code))
        {
            return;
        }

        Fields.Add(new MetadataFieldRow(field.Code, field.DisplayName, string.Empty, null));
        MoreFields.Remove(field);
        FieldToAdd = null;
        HasNoFields = false;
    }

    [RelayCommand]
    private void AddAccess()
    {
        if (string.IsNullOrWhiteSpace(NewAccessPrincipal) || NewAccessKind?.Id is not { } kind || NewAccessLevel is null)
        {
            return;
        }

        var principalKind = Enum.Parse<PrincipalKind>(kind);
        var principal = NewAccessPrincipal.Trim();
        if (AccessRows.FirstOrDefault(r => r.Kind == principalKind && string.Equals(r.Principal, principal, StringComparison.OrdinalIgnoreCase)) is { } existing)
        {
            AccessRows.Remove(existing);
        }

        AccessRows.Add(new AccessRow(principalKind, principal, NewAccessLevel));
        NewAccessPrincipal = string.Empty;
    }

    [RelayCommand]
    private void RemoveAccess(AccessRow? row)
    {
        if (row is not null)
        {
            AccessRows.Remove(row);
        }
    }

    [RelayCommand]
    private Task CreateFolderAsync() => RunAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(FolderName))
        {
            Status = Strings.Folders_NameRequired;
            return;
        }

        var created = await Service.CreateFolderAsync(User, FolderName, SelectedFolder?.Id);
        FolderName = string.Empty;
        await LoadFoldersAsync(created.Id);
        Status = Text.Format(Strings.Folders_Created, created.Name);
    });

    [RelayCommand]
    private Task RenameFolderAsync() => SelectedFolder?.Id is not { } id
        ? Task.CompletedTask
        : RunAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(FolderName))
            {
                Status = Strings.Folders_NameRequired;
                return;
            }

            await Service.RenameFolderAsync(User, id, FolderName);
            Status = Text.Format(Strings.Folders_Renamed, FolderName.Trim());
            FolderName = string.Empty;
            await LoadFoldersAsync(id);
        });

    [RelayCommand]
    private Task DeleteFolderAsync() => SelectedFolder is not { Id: { } id } node ? Task.CompletedTask : RunAsync(async () =>
    {
        await Service.DeleteFolderAsync(User, id);
        await LoadFoldersAsync(null);
        Status = Text.Format(Strings.Folders_Deleted, node.Name);
    });

    [RelayCommand]
    private Task AssignNumberAsync() => Selected?.Header is not { } document || AssignSeries?.Id is not { } series
        ? Task.CompletedTask
        : RunAsync(async () =>
        {
            var version = await Service.AssignNumberAsync(User, document.Id, series, TakeReason());
            await RefreshCoreAsync(document.Id);
            await (NumberSeries?.LoadAsync() ?? Task.CompletedTask);
            Status = Text.Format(Strings.Numbering_Assigned, version.DocumentNumber, version.Number);
        });

    partial void OnNewTypeChanged(ReferenceItem? value)
    {
        NewTypeHasForm = !string.IsNullOrWhiteSpace(value?.ContentStructure);
        _ = RunAsync(LoadNewSeriesAsync);
    }

    /// <summary>Offers the series of the chosen type; the default series is preselected, otherwise "no number".</summary>
    private async Task LoadNewSeriesAsync()
    {
        NewSeriesChoices.Clear();
        if (service is null || NewType is null)
        {
            return;
        }

        var usable = await Service.GetNumberSeriesForTypeAsync(User, NewType.Code);
        foreach (var series in usable)
        {
            NewSeriesChoices.Add(SeriesChoice(series));
        }

        NewSeriesChoices.Add(new Choice(null, Strings.Numbering_None));
        var preselect = usable.FirstOrDefault(s => s.IsDefault);
        NewSeries = NewSeriesChoices.FirstOrDefault(c => c.Id == preselect?.Code) ?? NewSeriesChoices[^1];
    }

    private static Choice SeriesChoice(NumberSeries series)
    {
        var label = $"{series.DisplayName} ({series.Format})";
        return new Choice(series.Code, series.IsDefault ? Text.Format(Strings.Numbering_DefaultMark, label) : label);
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

    partial void OnSelectedFolderChanged(FolderNode? value) => _ = RunAsync(() => RefreshCoreAsync(Selected?.Header.Id));

    partial void OnSearchTextChanged(string value)
    {
        // Search while typing, after a short pause.
        searchDelay?.Cancel();
        var delay = searchDelay = new CancellationTokenSource();
        _ = Task.Delay(300, delay.Token).ContinueWith(
            _ => RunAsync(() => RefreshCoreAsync(Selected?.Header.Id)),
            delay.Token, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.FromCurrentSynchronizationContext());
    }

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

    private StructuredDocumentService Structured => structured ?? throw new InvalidOperationException(Strings.Error_NotSignedIn);

    private DocryxUser User => user ?? throw new InvalidOperationException(Strings.Error_NotSignedIn);

    /// <summary>Configuration of the signed-in user (global parameters with the user's own values), or null.</summary>
    public DMS.Settings.SettingsView? Settings { get; private set; }

    private int LookupPageSize => (int)Math.Clamp(Settings?.GetInteger(DMS.Settings.SettingPaths.LookupPageSize, Docryx.DMS.Lookups.LookupDefaults.PageSize) ?? Docryx.DMS.Lookups.LookupDefaults.PageSize, 10, 5000);

    private async Task StartAsync(IServiceProvider services, DocryxUser signedIn)
    {
        service = services.GetRequiredService<DocumentService>();
        structured = services.GetRequiredService<StructuredDocumentService>();
        lookups = services.GetService<Docryx.DMS.Lookups.LookupService>();
        user = signedIn;

        types = await service.GetDocumentTypesAsync();
        Replace(DocumentTypes, types.Active);
        fieldLabels = await service.GetMetadataFieldsAsync();
        NewType = DocumentTypes.FirstOrDefault();

        NumberSeries = new NumberSeriesViewModel(service, signedIn, types, RunAsync, s => Status = s, LoadNewSeriesAsync);
        LookupLists = lookups is null ? null : new LookupListsViewModel(lookups, services.GetRequiredService<DMS.Abstractions.IReferenceDataProvider>());

        // Configuration: global parameters overridden by the user's own (e.g. window placements).
        // A missing settings schema (import script not re-run yet) leaves the defaults.
        if (services.GetService<DMS.Settings.SettingsService>() is { } settingsService)
        {
            try
            {
                Settings = await settingsService.LoadAsync(signedIn.Id);
                WindowPlacements.SignedIn(settingsService, Settings);
            }
            catch (Exception ex)
            {
                Status = Text.Format(Strings.Settings_LoadFailed, ex.Message);
            }
        }

        if (LookupLists is not null)
        {
            LookupLists.PageSize = LookupPageSize;
        }

        NewAccessKind = PrincipalKinds[0];
        NewAccessLevel = Levels[1];
        IsSignedIn = true;
        Status = Text.Format(Strings.SignIn_Success, signedIn.DisplayName, signedIn.Role);
        await LoadFoldersAsync(null);

        // Loaded separately so that a missing number-series schema (import script not re-run yet)
        // is reported in the status bar instead of failing the sign-in.
        await RunAsync(async () =>
        {
            await LoadNewSeriesAsync();
            await NumberSeries.LoadAsync();
        });
        await RunAsync(() => LookupLists?.LoadAsync() ?? Task.CompletedTask);
    }

    private async Task LoadFoldersAsync(string? select)
    {
        folderTree = await Service.GetFoldersAsync(User);
        var all = new FolderNode(null, Strings.Folders_All);
        FolderNode? selectedNode = null;

        void Add(ObservableCollection<FolderNode> target, string? parentId)
        {
            foreach (var folder in folderTree.Children(parentId))
            {
                var node = new FolderNode(folder.Id, folder.Name);
                target.Add(node);
                selectedNode = folder.Id == select ? node : selectedNode;
                Add(node.Children, folder.Id);
            }
        }

        Folders.Clear();
        Folders.Add(all);
        Add(Folders, null);
        Replace(FolderChoices, [new Choice(string.Empty, Strings.Folders_Root),
            .. folderTree.All.Select(f => new Choice(f.Id, folderTree.PathOf(f.Id))).OrderBy(c => c.Label, StringComparer.CurrentCultureIgnoreCase)]);

        // Setting the selection refreshes the document list.
        if (ReferenceEquals(SelectedFolder, selectedNode ?? all))
        {
            await RefreshCoreAsync(Selected?.Header.Id);
        }
        else
        {
            SelectedFolder = selectedNode ?? all;
        }
    }

    private async Task RefreshCoreAsync(string? select)
    {
        if (service is null)
        {
            return;
        }

        var query = new DocumentQuery(ShowDeleted, SelectedFolder?.Id, SearchText);
        Replace(Documents, (await Service.ListAsync(User, query)).Select(d =>
            new DocumentRow(d, types?.Find(d.DocumentType)?.DisplayName ?? d.DocumentType)));
        Selected = Documents.FirstOrDefault(d => d.Header.Id == select) ?? Documents.FirstOrDefault();
    }

    private async Task LoadDetailAsync(DocumentHeader? document)
    {
        Versions.Clear();
        Fields.Clear();
        BaseInfo.Clear();
        Keywords.Clear();
        KnownKeywords.Clear();
        KeywordText = string.Empty;
        MoreFields.Clear();
        AccessRows.Clear();
        loadedAccess = [];
        DocumentFolder = null;
        loadedFolderId = null;
        HasNoFields = false;
        AssignSeriesChoices.Clear();
        AssignSeries = null;
        CanAssignNumber = false;
        CanEditForm = false;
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

        BaseInfo.Add(new BaseInfoRow(Strings.Base_Number, entry.DocumentNumber ?? Strings.Base_NoNumber));
        if (entry.DocumentNumber is null && !entry.IsDeleted)
        {
            foreach (var series in await Service.GetNumberSeriesForTypeAsync(User, entry.DocumentType))
            {
                AssignSeriesChoices.Add(SeriesChoice(series));
            }

            AssignSeries = AssignSeriesChoices.FirstOrDefault();
            CanAssignNumber = AssignSeriesChoices.Count > 0;
        }

        BaseInfo.Add(new BaseInfoRow(Strings.Base_Created, Text.Format(Strings.Base_ByAt, entry.CreatedBy, entry.CreatedAt.ToLocalTime())));
        BaseInfo.Add(new BaseInfoRow(Strings.Base_Modified, Text.Format(Strings.Base_ByAt, entry.ModifiedBy, entry.ModifiedAt.ToLocalTime())));
        if (entry.DeletedAt is { } deletedAt)
        {
            BaseInfo.Add(new BaseInfoRow(Strings.Base_Deleted, Text.Format(Strings.Base_ByAt, entry.DeletedBy, deletedAt.ToLocalTime())));
        }

        BaseInfo.Add(new BaseInfoRow(Strings.Base_Version, Text.Format(Strings.Versions_Number, entry.VersionNumber)));
        BaseInfo.Add(new BaseInfoRow(Strings.Base_Content, $"{entry.Content.FileName} ({entry.Content.ContentId})"));
        if (types?.Find(entry.DocumentType)?.ContentStructure is { Length: > 0 } structureName)
        {
            BaseInfo.Add(new BaseInfoRow(Strings.Base_Form, structureName));
            CanEditForm = !entry.IsDeleted;
        }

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

        // Any known field can be added at any time (stored next to the dictionary's own fields).
        Replace(MoreFields, (fieldLabels?.Active ?? []).Where(f => Fields.All(r => r.Code != f.Code)));

        loadedFolderId = entry.FolderId;
        DocumentFolder = FolderChoices.FirstOrDefault(c => c.Id == (entry.FolderId ?? string.Empty));
        if (folderTree?.Find(entry.FolderId) is { } folder)
        {
            BaseInfo.Insert(0, new BaseInfoRow(Strings.Metadata_Folder, folderTree.PathOf(folder.Id)));
        }

        loadedAccess = entry.Access;
        foreach (var right in entry.Access)
        {
            AccessRows.Add(new AccessRow(right.Kind, right.Principal, Levels.First(l => l.Id == right.Level.ToString())));
        }

        var level = await Service.GetAccessLevelAsync(User, document.Id);
        BaseInfo.Add(new BaseInfoRow(Strings.Base_YourAccess, Levels.First(l => l.Id == level.ToString()).Label));

        foreach (var word in entry.Keywords)
        {
            Keywords.Add(word);
        }

        allKeywords = await Service.GetKeywordsAsync();
        UpdateKnownKeywords();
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
                DocryxAccessDeniedException => Text.Format(Strings.Error_AccessDenied, string.IsNullOrEmpty(user?.Role) ? "?" : user.Role),
                UnknownReferenceException { ListName: "number-series" } u => Text.Format(Strings.Error_UnknownSeries, u.Code),
                UnknownReferenceException { ListName: "access-roles" } r => Text.Format(Strings.Error_UnknownRole, r.Code),
                UnknownReferenceException u => Text.Format(Strings.Error_UnknownType, u.Code),
                InvalidNumberFormatException { Reason: InvalidNumberFormatReason.CounterCount } => Strings.Error_FormatCounter,
                InvalidNumberFormatException { Reason: InvalidNumberFormatReason.PeriodMissing } => Strings.Error_FormatPeriod,
                InvalidNumberFormatException => Strings.Error_FormatPlaceholder,
                DMS.Abstractions.InvalidNumberSeriesException s => s.Reason switch
                {
                    DMS.Abstractions.InvalidNumberSeriesReason.CodeTaken => Text.Format(Strings.Error_SeriesCodeTaken, s.Code),
                    DMS.Abstractions.InvalidNumberSeriesReason.Name => Strings.Error_SeriesName,
                    DMS.Abstractions.InvalidNumberSeriesReason.StartNumber => Strings.Series_InvalidStartNumber,
                    DMS.Abstractions.InvalidNumberSeriesReason.DocumentTypes => Strings.Error_SeriesTypes,
                    _ => Strings.Error_SeriesCode,
                },
                DMS.Abstractions.NumberSeriesDefaultConflictException c =>
                    Text.Format(Strings.Error_SeriesDefaultConflict, types?.Find(c.DocumentType)?.DisplayName ?? c.DocumentType, c.OtherCode),
                DMS.Abstractions.DocumentAlreadyNumberedException a => Text.Format(Strings.Error_AlreadyNumbered, a.Number),
                DMS.Abstractions.DocumentNumberTakenException t => Text.Format(Strings.Error_NumberTaken, t.Number),
                StructuredDataException d => Text.Format(Strings.Form_Errors, string.Join("; ", d.Errors.Take(5).Select(e =>
                    $"{e.Field.DisplayName}: {StructuredFormViewModel.Message(e)}"))),
                UnknownContentStructureException c => Text.Format(Strings.Error_UnknownStructure, c.Name),
                InvalidContentStructureException c => Text.Format(Strings.Error_InvalidStructure, c.Structure, c.Problem),
                NotStructuredException n => Text.Format(Strings.Form_NoStructure, types?.Find(n.What)?.DisplayName ?? n.What),
                MetadataValueException v => Text.Format(Strings.Error_InvalidValue, v.Field, v.Value, TypeHint(v.Type)),
                UnknownMetadataFieldException f => Text.Format(Strings.Error_UnknownField, f.Field, f.Dictionary),
                DMS.Abstractions.UnknownDataDictionaryException d => Text.Format(Strings.Error_UnknownDictionary, d.Name),
                FolderNotEmptyException => Strings.Error_FolderNotEmpty,
                FolderNotFoundException => Strings.Error_FolderNotFound,
                FolderNameTakenException n => Text.Format(Strings.Error_FolderNameTaken, n.Name),
                DMS.Abstractions.DocumentDeletedException => Strings.Error_DocumentDeleted,
                ContentTooLargeException t => Text.Format(Strings.Error_TooLarge, t.MaxBytes / (1024 * 1024)),
                Squidex.ClientLibrary.SquidexException { StatusCode: 403 } => Text.Format(Strings.Error_SquidexForbidden, ex.Message),
                Squidex.ClientLibrary.SquidexException { StatusCode: 404 } => Text.Format(Strings.Error_SquidexNotFound, ex.Message),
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
