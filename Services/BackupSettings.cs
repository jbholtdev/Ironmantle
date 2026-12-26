using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ironmantle.Services;

/// <summary>What the automatic backups hold, how often they are made and how many are kept. Shared by all characters.</summary>
public sealed class BackupSettings
{
    public static readonly int[] HourChoices = [6, 24, 24 * 7, 24 * 30];
    public static readonly int[] KeepChoices = [3, 5, 7, 10, 14, 30, 60];

    public bool On { get; set; }

    public int Hours { get; set; } = 24;

    public int Keep { get; set; } = 7;

    /// <summary>Null for the usual folder. Only for this computer, so exports leave it out.</summary>
    public string? Folder { get; set; }

    public bool Ironmantle { get; set; } = true;

    public bool Lich { get; set; } = true;

    /// <summary>Lich's saved logins too, which can hold passwords.</summary>
    public bool Logins { get; set; }

    [JsonIgnore]
    public string Home => Folder is { } folder && Path.IsPathFullyQualified(folder) ? folder : UsualFolder;

    public static string UsualFolder => Environment.GetEnvironmentVariable("IRONMANTLE_DATA") is { Length: > 0 }
        ? Path.Combine(AppPaths.Root, "Ironmantle Backups")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Ironmantle Backups");

    public static string FilePath => Path.Combine(AppPaths.Root, "backups.json");

    public static BackupSettings Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<BackupSettings>(File.ReadAllText(FilePath)) is { } loaded)
            {
                return loaded.Repair();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // The defaults do.
        }

        return new BackupSettings();
    }

    /// <summary>A backup is of something, and the numbers are ones the page offers.</summary>
    public BackupSettings Repair()
    {
        Ironmantle |= !Lich;
        Hours = HourChoices.MinBy(choice => Math.Abs((long)choice - Hours));
        Keep = KeepChoices.MinBy(choice => Math.Abs((long)choice - Keep));
        return this;
    }

    public void Save() => AppPaths.WriteWhole(FilePath, JsonSerializer.Serialize(this));
}
