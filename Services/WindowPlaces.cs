using System;
using System.IO;
using System.Text.Json;

namespace Ironmantle.Services;

/// <summary>Where a character's window was. The corner is in screen pixels, the size in Avalonia's units.</summary>
public sealed record WindowPlace(int X, int Y, double Width, double Height, bool Maximized = false);

/// <summary>
/// A file for each character with the place of its window. Not part of its settings: those can be shared or moved to
/// another computer, which has other screens.
/// </summary>
public static class WindowPlaces
{
    private static string OffFile => Path.Combine(AppPaths.Root, "window-places-off.txt");

    /// <summary>One choice for every character and window.</summary>
    public static bool On => !File.Exists(OffFile);

    private static string PathFor(string character) => Path.Combine(AppPaths.Root, "window-places", AppPaths.SafeName(character.Trim().ToLowerInvariant()) + ".json");

    /// <summary>Throws if it cannot be saved, and then nothing changes.</summary>
    public static void Set(bool on)
    {
        if (on)
        {
            File.Delete(OffFile);
        }
        else
        {
            AppPaths.WriteWhole(OffFile, "Windows do not open where they were while this file is here.");
        }
    }

    /// <summary>Null if there is none, or it makes no sense.</summary>
    public static WindowPlace? Load(string character)
    {
        try
        {
            return File.Exists(PathFor(character)) && JsonSerializer.Deserialize<WindowPlace>(File.ReadAllText(PathFor(character))) is { Width: > 0, Height: > 0 } place ? place : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Save(string character, WindowPlace place)
    {
        try
        {
            AppPaths.WriteWhole(PathFor(character), JsonSerializer.Serialize(place));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It opens where it was before that.
        }
    }
}
