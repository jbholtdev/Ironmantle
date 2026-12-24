using System;
using System.IO;
using System.Linq;

namespace Ironmantle.Services;

public static class AppPaths
{
    /// <summary>Per-user data folder. IRONMANTLE_DATA overrides it (used by UI tests).</summary>
    public static string Root { get; } =
        Environment.GetEnvironmentVariable("IRONMANTLE_DATA") is { Length: > 0 } custom
            ? custom
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Ironmantle");

    /// <summary>
    /// Walks up from the executable to the folder that holds lich.rbw.
    /// IRONMANTLE_LICH names the folder when the app is kept somewhere else.
    /// </summary>
    public static string? FindLichRoot()
    {
        var start = Environment.GetEnvironmentVariable("IRONMANTLE_LICH") is { Length: > 0 } custom ? custom : AppContext.BaseDirectory;
        for (var current = new DirectoryInfo(start); current is not null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "lich.rbw")))
            {
                return current.FullName;
            }
        }

        return null;
    }

    /// <summary>A name with the characters Windows does not allow in file names taken out.</summary>
    public static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = string.Concat(name.Select(ch => invalid.Contains(ch) ? '_' : ch)).Trim().TrimEnd('.');
        return safe.Length == 0 ? "_" : safe;
    }

    /// <summary>Writes beside the file and swaps it in, so a crash cannot leave half a file.</summary>
    public static void WriteWhole(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = $"{path}.{Environment.ProcessId}.tmp";
        File.WriteAllBytes(temp, content);
        File.Move(temp, path, overwrite: true);
    }

    public static void WriteWhole(string path, string content) => WriteWhole(path, new System.Text.UTF8Encoding(false).GetBytes(content));
}
