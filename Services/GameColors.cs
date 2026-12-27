using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Media;

namespace Ironmantle.Services;

/// <summary>A story colour that can be changed. Text already on screen changes with it.</summary>
public sealed record GameColor(string Id, string Name, string Sample, string Default, SolidColorBrush Brush);

/// <summary>The story colours you can choose, kept in one file for all characters.</summary>
public static class GameColors
{
    public static IReadOnlyList<GameColor> All { get; } =
    [
        Make("creature", "Creatures (monsterbold)", "a lesser ghoul", "#FF7B7B"),
        Make("friendly", "Familiars and friendlies", "a weepy snow spirit", "#C9A6FF"),
        Make("room", "Room names", "[Town Square, Central]", "#FF7AA6"),
        Make("speech", "Speech", "Hello there!", "#7FD694"),
        Make("exits", "Directions", "Obvious paths: north, east", "#A8DCFF"),
        Make("whisper", "Whispers and Lich script messages", "Someone whispers,", "#3FC8C8"),
        Make("link", "Links", "a granite crypt", "#7DB4FF")
    ];

    private static string FilePath => Path.Combine(AppPaths.Root, "colors.json");

    public static SolidColorBrush Brush(string id) => All.First(color => color.Id == id).Brush;

    public static string Hex(GameColor color) => $"#{color.Brush.Color.R:X2}{color.Brush.Color.G:X2}{color.Brush.Color.B:X2}";

    /// <summary>Reads the saved colours. Anything missing or unreadable goes to its default.</summary>
    public static void Load()
    {
        Dictionary<string, string>? saved = null;
        try
        {
            if (File.Exists(FilePath))
            {
                saved = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return;
        }

        Use(saved);
    }

    /// <summary>Takes these colours, and the default for any that is missing or makes no sense.</summary>
    public static void Use(IReadOnlyDictionary<string, string>? saved)
    {
        foreach (var color in All)
        {
            color.Brush.Color = Color.TryParse(saved?.GetValueOrDefault(color.Id), out var chosen) ? chosen : Color.Parse(color.Default);
        }
    }

    public static void Save() =>
        AppPaths.WriteWhole(FilePath, JsonSerializer.Serialize(All.Where(color => Hex(color) != color.Default).ToDictionary(color => color.Id, Hex)));

    private static GameColor Make(string id, string name, string sample, string color) => new(id, name, sample, color, new SolidColorBrush(Color.Parse(color)));
}
