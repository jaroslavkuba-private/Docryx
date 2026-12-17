using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Docryx.Desktop;

/// <summary>Thin wrapper over Avalonia's storage provider so view models stay UI-agnostic.</summary>
public sealed class FileDialogs(TopLevel owner)
{
    /// <summary>Lets the user pick one file; returns its name and bytes, or null when cancelled.</summary>
    public async Task<(string Name, byte[] Data)?> OpenAsync(string title)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
        });

        if (files.Count == 0)
        {
            return null;
        }

        await using var stream = await files[0].OpenReadAsync();
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return (files[0].Name, buffer.ToArray());
    }

    /// <summary>Lets the user choose a target file and writes <paramref name="data"/> to it.</summary>
    public async Task<bool> SaveAsync(string suggestedName, byte[] data)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save content",
            SuggestedFileName = suggestedName,
        });

        if (file is null)
        {
            return false;
        }

        await using var stream = await file.OpenWriteAsync();
        await stream.WriteAsync(data);
        return true;
    }
}
