using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ironmantle.Services;

/// <summary>What is kept of the game in log files, and where. Shared by all characters.</summary>
public sealed class LogSettings
{
    public bool On { get; set; }

    /// <summary>Null for the usual folder. Only for this computer, so exports leave it out.</summary>
    public string? Folder { get; set; }

    public bool AsText { get; set; } = true;

    /// <summary>A page that opens in a browser with the colours of the game window.</summary>
    public bool AsPage { get; set; }

    /// <summary>What the game sends, untouched, for other programs to read.</summary>
    public bool AsXml { get; set; }

    public bool Times { get; set; } = true;

    public bool Commands { get; set; } = true;

    public bool RoomNumbers { get; set; }

    public bool Thoughts { get; set; } = true;

    /// <summary>Who logs on and off, and who dies.</summary>
    public bool Arrivals { get; set; } = true;

    /// <summary>Thoughts in a file of their own.</summary>
    public bool ThoughtsFile { get; set; }

    /// <summary>Speech and whispers in a file of their own.</summary>
    public bool SpeechFile { get; set; }

    /// <summary>Everything the game sends, for finding out what went wrong. Only for this computer, like the folder.</summary>
    public bool Troubleshooting { get; set; }

    /// <summary>The Unified Story panel in a file of its own, for finding out what went wrong. Needs no other log. Only for this computer.</summary>
    public bool Unified { get; set; }

    /// <summary>Times to the millisecond.</summary>
    [JsonIgnore]
    public bool Exact { get; init; }

    [JsonIgnore]
    public string Home => Folder is { } folder && Path.IsPathFullyQualified(folder) ? folder : UsualFolder;

    public static string UsualFolder => Environment.GetEnvironmentVariable("IRONMANTLE_DATA") is { Length: > 0 }
        ? Path.Combine(AppPaths.Root, "Ironmantle Logs")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Ironmantle Logs");

    public static string FilePath => Path.Combine(AppPaths.Root, "logs.json");

    public static LogSettings Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<LogSettings>(File.ReadAllText(FilePath)) is { } loaded)
            {
                return loaded.Repair();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // The defaults do.
        }

        return new LogSettings();
    }

    /// <summary>A log is saved as something.</summary>
    public LogSettings Repair()
    {
        AsText |= !AsPage && !AsXml;
        return this;
    }

    public void Save() => AppPaths.WriteWhole(FilePath, JsonSerializer.Serialize(this));
}
