using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Docryx.AD;
using Docryx.DMS;
using Docryx.DMS.Model;
using Microsoft.Extensions.DependencyInjection;

namespace Docryx.Desktop.ViewModels;

/// <summary>Row of the version grid.</summary>
public sealed record VersionRow(long Number, VersionChange Change, string ContentId, string MetadataId, string CreatedBy, DateTimeOffset CreatedAt, string? Comment, bool IsCurrent);

/// <summary>Row of the metadata grid.</summary>
public sealed record MetadataRow(string Key, string Value);

/// <summary>
/// Main screen: sign-in, document list and detail (version series and current metadata).
/// </summary>
public sealed partial class MainViewModel(Composition composition, FileDialogs dialogs) : ObservableObject
{
    private DocumentService? service;
    private DocryxUser? user;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedOut))]
    private bool isSignedIn;

    [ObservableProperty]
    private string clientId = string.Empty;

    [ObservableProperty]
    private string clientSecret = string.Empty;

    [ObservableProperty]
    private string status = "Sign in with a Squidex app client, or start the offline demo.";

    [ObservableProperty]
    private string newTitle = string.Empty;

    [ObservableProperty]
    private DocumentTypeDefinition? newType;

    [ObservableProperty]
    private string metadataKey = string.Empty;

    [ObservableProperty]
    private string metadataValue = string.Empty;

    [ObservableProperty]
    private DocumentHeader? selected;

    /// <summary>True until the user signs in.</summary>
    public bool IsSignedOut => !IsSignedIn;

    /// <summary>The fixed list of document types offered when creating a document.</summary>
    public ObservableCollection<DocumentTypeDefinition> DocumentTypes { get; } = [];

    /// <summary>Documents visible to the user.</summary>
    public ObservableCollection<DocumentHeader> Documents { get; } = [];

    /// <summary>Version series of the selected document.</summary>
    public ObservableCollection<VersionRow> Versions { get; } = [];

    /// <summary>Current metadata of the selected document.</summary>
    public ObservableCollection<MetadataRow> Metadata { get; } = [];

    [RelayCommand]
    private async Task SignInAsync()
    {
        await RunAsync(async () =>
        {
            var services = composition.CreateConnected();
            var authenticated = await services.GetRequiredService<IDocryxAuthenticator>()
                .AuthenticateAsync(new DocryxCredentials(ClientId, ClientSecret));

            ClientSecret = string.Empty;
            await StartAsync(services, authenticated);
        });
    }

    [RelayCommand]
    private async Task StartDemoAsync()
    {
        await RunAsync(() => StartAsync(composition.CreateDemo(), Composition.DemoUser));
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await RunAsync(async () =>
        {
            var keep = Selected?.Id;
            Documents.Clear();
            foreach (var document in await Service.ListAsync(User))
            {
                Documents.Add(document);
            }

            Selected = Documents.FirstOrDefault(d => d.Id == keep) ?? Documents.FirstOrDefault();
        });
    }

    [RelayCommand]
    private async Task CreateDocumentAsync()
    {
        if (string.IsNullOrWhiteSpace(NewTitle) || NewType is null)
        {
            Status = "Enter a title and choose a document type first.";
            return;
        }

        var file = await dialogs.OpenAsync("Choose the document content");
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
            Status = $"Created '{created.Title}'.";
        });
    }

    [RelayCommand]
    private async Task AddVersionAsync()
    {
        if (Selected is not { } document)
        {
            return;
        }

        var file = await dialogs.OpenAsync("Choose the new content");
        if (file is null)
        {
            return;
        }

        await RunAsync(async () =>
        {
            await using var stream = file.Value.Stream;
            var version = await Service.AddContentAsync(User, document.Id,
                new ContentUpload(file.Value.Name, MediaTypes.FromFileName(file.Value.Name), stream));
            await RefreshCoreAsync(document.Id);
            Status = $"Version {version.Number} added.";
        });
    }

    [RelayCommand]
    private async Task AddMetadataAsync()
    {
        if (Selected is not { } document || string.IsNullOrWhiteSpace(MetadataKey))
        {
            return;
        }

        await RunAsync(async () =>
        {
            var version = await Service.AddMetadataAsync(User, document.Id,
                new Dictionary<string, string> { [MetadataKey.Trim()] = MetadataValue });
            MetadataKey = MetadataValue = string.Empty;
            await RefreshCoreAsync(document.Id);
            Status = $"Metadata appended as version {version.Number}.";
        });
    }

    [RelayCommand]
    private async Task SaveContentAsync(VersionRow? row)
    {
        if (row is null)
        {
            return;
        }

        await RunAsync(async () =>
        {
            await using var content = await Service.OpenContentAsync(User, row.ContentId);
            if (content is not null && await dialogs.SaveAsync(content.Info.FileName, content.Stream))
            {
                Status = $"Saved '{content.Info.FileName}' (version {row.Number}).";
            }
        });
    }

    partial void OnSelectedChanged(DocumentHeader? value) => _ = RunAsync(() => LoadDetailAsync(value));

    private DocumentService Service => service ?? throw new InvalidOperationException("Not signed in.");

    private DocryxUser User => user ?? throw new InvalidOperationException("Not signed in.");

    private async Task StartAsync(IServiceProvider services, DocryxUser signedIn)
    {
        service = services.GetRequiredService<DocumentService>();
        user = signedIn;

        DocumentTypes.Clear();
        foreach (var type in service.DocumentTypes)
        {
            DocumentTypes.Add(type);
        }

        NewType = DocumentTypes.FirstOrDefault();
        IsSignedIn = true;
        Status = $"Signed in as {signedIn.DisplayName} ({signedIn.Role}).";
        await RefreshCoreAsync(null);
    }

    private async Task RefreshCoreAsync(string? select)
    {
        Documents.Clear();
        foreach (var document in await Service.ListAsync(User))
        {
            Documents.Add(document);
        }

        Selected = Documents.FirstOrDefault(d => d.Id == select) ?? Documents.FirstOrDefault();
    }

    private async Task LoadDetailAsync(DocumentHeader? document)
    {
        Versions.Clear();
        Metadata.Clear();
        if (document is null || service is null)
        {
            return;
        }

        foreach (var v in (await Service.GetVersionsAsync(User, document.Id)).Reverse())
        {
            Versions.Add(new VersionRow(v.Number, v.Change, v.ContentId, v.MetadataId, v.CreatedBy, v.CreatedAt, v.Comment, v.Number == document.CurrentVersion));
        }

        if (document.CurrentMetadataId is not null && await Service.GetMetadataAsync(User, document.CurrentMetadataId) is { } entry)
        {
            foreach (var (key, value) in entry.Values.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                Metadata.Add(new MetadataRow(key, value));
            }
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
            // Surface every failure in the status bar instead of crashing the UI.
            Status = ex.Message;
        }
    }
}
