using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Media;
using Ironmantle.Controls;

namespace Ironmantle.Services;

/// <summary>What is saved of one font choice. No family means Ironmantle's own.</summary>
public sealed record FontChoice(string? Family, double Size);

/// <summary>One kind of game text whose font can be changed.</summary>
public sealed class GameFont(string id, string name, string sample, double size)
{
    public string Id { get; } = id;

    public string Name { get; } = name;

    public string Sample { get; } = sample;

    public FontChoice Default { get; } = new(null, size);

    public FontChoice Choice { get; internal set; } = new(null, size);

    /// <summary>What to draw with: the chosen font, or Ironmantle's own if this computer does not have it.</summary>
    public FontFamily Family => Choice.Family is { } family && GameFonts.Installed.Contains(family, StringComparer.OrdinalIgnoreCase) ? new FontFamily(family) : HudTheme.Story;

    /// <summary>The size for a character who has all text made bigger or smaller by some steps.</summary>
    public double SizeWith(double steps) => Math.Clamp(Choice.Size + steps, GameFonts.Smallest, GameFonts.Largest);
}

/// <summary>The fonts of the game text, kept in one file for all characters. UI thread only.</summary>
public static class GameFonts
{
    public const double Smallest = 9;
    public const double Largest = 32;

    private static readonly Lazy<IReadOnlyList<string>> FoundFonts = new(() => FontManager.Current.SystemFonts
        .Select(font => font.Name)
        .Where(name => name.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Order(StringComparer.CurrentCultureIgnoreCase)
        .ToList());

    public static GameFont Story { get; } = new("story", "Story", "You swing a broadsword at a kobold!", 14);

    public static GameFont Tabs { get; } = new("tabs", "Thoughts and the other text tabs", "[General] Someone thinks, \"Hello there!\"", 13);

    public static GameFont Room { get; } = new("room", "Room text", "A wide path winds between the old oaks.", 13);

    public static IReadOnlyList<GameFont> All { get; } = [Story, Tabs, Room];

    /// <summary>The fonts on this computer.</summary>
    public static IReadOnlyList<string> Installed => FoundFonts.Value;

    /// <summary>Text already on screen changes too.</summary>
    public static event Action? Changed;

    private static string FilePath => Path.Combine(AppPaths.Root, "fonts.json");

    /// <summary>Reads the saved fonts. Anything missing goes to its default.</summary>
    public static void Load()
    {
        Dictionary<string, FontChoice>? saved = null;
        try
        {
            if (File.Exists(FilePath))
            {
                saved = JsonSerializer.Deserialize<Dictionary<string, FontChoice>>(File.ReadAllText(FilePath));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return;
        }

        Use(saved);
    }

    /// <summary>Takes these fonts, and the default for any that is missing or makes no sense.</summary>
    public static void Use(IReadOnlyDictionary<string, FontChoice>? saved)
    {
        var changed = false;
        foreach (var font in All)
        {
            var choice = saved?.GetValueOrDefault(font.Id) is { Size: >= Smallest and <= Largest } chosen
                ? chosen with { Family = string.IsNullOrWhiteSpace(chosen.Family) ? null : chosen.Family }
                : font.Default;
            changed |= choice != font.Choice;
            font.Choice = choice;
        }

        if (changed)
        {
            Changed?.Invoke();
        }
    }

    public static void Set(GameFont font, FontChoice choice) => Use(All.ToDictionary(each => each.Id, each => each == font ? choice : each.Choice));

    public static void Save() =>
        AppPaths.WriteWhole(FilePath, JsonSerializer.Serialize(All.Where(font => font.Choice != font.Default).ToDictionary(font => font.Id, font => font.Choice)));

    /// <summary>Room for a row of text. Tall fonts get more, or their rows would run into each other.</summary>
    public static double LineHeight(Typeface face, double size)
    {
        var tall = 0.0;
        if (FontManager.Current.TryGetGlyphTypeface(face, out var glyphs) && glyphs.Metrics is { DesignEmHeight: > 0 } metrics)
        {
            tall = (double)metrics.LineSpacing / metrics.DesignEmHeight;
        }

        return Math.Round(size * Math.Clamp(tall, 1.34, 1.8));
    }

    /// <summary>A choice in a few words, for the import list.</summary>
    public static string Describe(IReadOnlyDictionary<string, FontChoice> fonts) =>
        string.Join(", ", All.Where(font => fonts.GetValueOrDefault(font.Id) is not null)
            .Select(font => string.Create(CultureInfo.InvariantCulture, $"{font.Id} {fonts[font.Id].Family ?? "standard"} {fonts[font.Id].Size:0}")));
}
