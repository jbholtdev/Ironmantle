using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Ironmantle.Views;

internal static class FilePick
{
    public static async Task<string?> OpenAsync(Control from, string title, string kind, string pattern)
    {
        if (TopLevel.GetTopLevel(from) is not { } top)
        {
            return null;
        }

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            FileTypeFilter = [new FilePickerFileType(kind) { Patterns = pattern.Split(';') }, FilePickerFileTypes.All]
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public static async Task<string?> FolderAsync(Control from, string title)
    {
        if (TopLevel.GetTopLevel(from) is not { } top)
        {
            return null;
        }

        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    /// <summary>Opens a folder in the file manager, or a file in the program for it. Returns what went wrong, or null.</summary>
    public static string? Show(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return $"Could not open {path}: {ex.Message}";
        }
    }

    /// <summary>Asks where to save a file, and before replacing one.</summary>
    public static async Task<string?> SaveAsync(Control from, string title, string kind, string extension, string name)
    {
        if (TopLevel.GetTopLevel(from) is not { } top)
        {
            return null;
        }

        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = name,
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(kind) { Patterns = ["*." + extension] }]
        });
        return file?.TryGetLocalPath();
    }
}
