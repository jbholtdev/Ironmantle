using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Ironmantle.Services;

/// <summary>One thing in a settings file. No character means it is for all of them.</summary>
public sealed record SettingsEntry(string Kind, string? Character, string Name, JsonElement Data);

/// <summary>Settings saved to a file, to keep or to take to another computer. Never holds a password.</summary>
public sealed record SettingsFile(string Version, DateTime Saved, List<SettingsEntry> Entries)
{
    private const int CurrentFormat = 1;
    private const long MostBytes = 64 * 1024 * 1024;

    // Names and quotes stay readable for anyone who opens the file.
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private sealed record Whole(int IronmantleSettings, string? Version, DateTime Saved, List<SettingsEntry>? Entries);

    public void Write(string path) => AppPaths.WriteWhole(path, JsonSerializer.Serialize(new Whole(CurrentFormat, Version, Saved, Entries), Options));

    /// <summary>Throws InvalidDataException with a reason fit to show.</summary>
    public static SettingsFile Read(string path)
    {
        if (new FileInfo(path).Length > MostBytes)
        {
            throw new InvalidDataException("it is too big to be a settings file");
        }

        var text = File.ReadAllText(path).TrimStart();
        if (text.StartsWith('<'))
        {
            throw new InvalidDataException("it is not from Ironmantle. For Wrayth settings use Menu > Import > Wrayth");
        }

        Whole? whole;
        try
        {
            whole = JsonSerializer.Deserialize<Whole>(text);
        }
        catch (JsonException)
        {
            throw new InvalidDataException("it is not an Ironmantle settings file, or it is damaged");
        }

        if (whole is not { IronmantleSettings: > 0 })
        {
            throw new InvalidDataException("it is not an Ironmantle settings file");
        }

        if (whole.IronmantleSettings > CurrentFormat)
        {
            throw new InvalidDataException("it was made by a newer Ironmantle. Update this one first");
        }

        return new SettingsFile(whole.Version ?? string.Empty, whole.Saved, (whole.Entries ?? []).Where(entry => entry is { Kind: not null, Name: not null }).ToList());
    }
}
