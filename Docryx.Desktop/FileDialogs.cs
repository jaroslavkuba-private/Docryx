using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Docryx.Desktop;

/// <summary>Thin wrapper over Avalonia's storage provider so view models stay UI-agnostic.</summary>
public sealed class FileDialogs(TopLevel owner)
{
    /// <summary>
    /// Lets the user pick one file and opens it for reading. Returns null when cancelled.
    /// The caller disposes the stream.
    /// </summary>
    public async Task<(string Name, Stream Stream)?> OpenAsync(string title)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
        });

        return files.Count == 0 ? null : (files[0].Name, await files[0].OpenReadAsync());
    }

    /// <summary>Lets the user choose a target file and copies <paramref name="source"/> into it.</summary>
    public async Task<bool> SaveAsync(string suggestedName, Stream source)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Resources.Strings.Versions_SaveDialog,
            SuggestedFileName = suggestedName,
        });

        if (file is null)
        {
            return false;
        }

        await using var target = await file.OpenWriteAsync();
        await source.CopyToAsync(target);
        return true;
    }
}
