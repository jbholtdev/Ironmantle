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

    /// <summary>Holds the key to the saved passwords, away from the data folder.</summary>
    public static string KeyFolder { get; } =
        Environment.GetEnvironmentVariable("IRONMANTLE_DATA") is { Length: > 0 }
            ? Path.Combine(Root, "key")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ironmantle");

    /// <summary>
    /// The folder that holds lich.rbw: one above the executable, the one picked on the login screen, or
    /// a usual place. IRONMANTLE_LICH names a folder to start from instead of the executable's.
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

        if (ReadPickedLich() is { } picked)
        {
            return picked;
        }

        return start != AppContext.BaseDirectory ? null : UsualLichFolders().FirstOrDefault(HasLich);
    }

    /// <summary>Remembers a Lich folder for every Ironmantle on this computer.</summary>
    public static void PickLich(string folder) => WriteWhole(PickedLichFile, folder);

    private static string PickedLichFile => Path.Combine(Root, "lich-folder.txt");

    private static bool HasLich(string folder) => File.Exists(Path.Combine(folder, "lich.rbw"));

    private static string? ReadPickedLich()
    {
        try
        {
            return File.Exists(PickedLichFile) && File.ReadAllText(PickedLichFile).Trim() is { Length: > 0 } folder && HasLich(folder) ? folder : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string[] UsualLichFolders() =>
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Lich5"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Lich5"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Lich5"),
        @"C:\Lich5",
        @"C:\Games\Lich5"
    ];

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
