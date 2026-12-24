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
}
