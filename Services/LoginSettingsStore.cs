using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Ironmantle.Models;

namespace Ironmantle.Services;

/// <summary>What the login screen remembers, apart from passwords.</summary>
public sealed class LoginSettings
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public bool ThroughLich { get; set; } = true;

    public List<QuickLogin> Quick { get; set; } = [];

    private static string FilePath => Path.Combine(AppPaths.Root, "login.json");

    public static LoginSettings Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<LoginSettings>(File.ReadAllText(FilePath), Options) is { } loaded)
            {
                loaded.Quick ??= [];
                return loaded;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Start fresh; the accounts themselves live in another file.
        }

        return new LoginSettings();
    }

    /// <summary>Reads the file again first, so several open windows do not undo each other's changes.</summary>
    public static LoginSettings Change(Action<LoginSettings> change)
    {
        var settings = Load();
        change(settings);
        Directory.CreateDirectory(AppPaths.Root);
        var temp = $"{FilePath}.{Environment.ProcessId}.tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options));
        File.Move(temp, FilePath, overwrite: true);
        return settings;
    }
}
