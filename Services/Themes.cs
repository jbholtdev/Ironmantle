using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;

namespace Ironmantle.Services;

/// <summary>One of the colours a theme is made of.</summary>
public sealed record ThemePart(string Id, string Name, string Default);

/// <summary>A name and a colour for each part. A part that is missing has the colour of Iron and brass.</summary>
public sealed record Theme(string Name, Dictionary<string, string> Colors)
{
    public string this[string part] => Colors.TryGetValue(part, out var color) ? color : Themes.Parts.First(each => each.Id == part).Default;
}

/// <summary>
/// The colours of the program itself: windows, panels, bars, buttons, borders and plain text. Each is written in the code
/// as it is in Iron and brass, and belongs to one part of a theme. In another theme it becomes that part's colour, as much
/// lighter or darker as it was. Everything on screen shares the brushes made here, so it all changes at once. Colours that
/// mean something (health, wounds, story colours, highlights) and the pictures are not in the table and never change.
/// </summary>
public static class Themes
{
    public const int LongestName = 40;
    private const int MostOwn = 100;
    private const int LargestFile = 100_000;

    public static IReadOnlyList<ThemePart> Parts { get; } =
    [
        new("window", "Window and story", "#090C10"),
        new("panel", "Panels and pop-ups", "#0D1116"),
        new("bar", "Title bars and tabs", "#1D2229"),
        new("button", "Buttons", "#2A3038"),
        new("field", "Boxes you type in", "#0B0E13"),
        new("line", "Borders", "#54482D"),
        new("accent", "Accent", "#D3AB58"),
        new("heading", "Headings", "#F6E3B4"),
        new("text", "Text", "#D9DFE7"),
        new("quiet", "Quiet text", "#A4A9B0")
    ];

    private static readonly Dictionary<string, string> PartOf = new[]
    {
        ("window", "090C10 0C0F13 0A0C0F 080A0D"),
        ("panel", "0D1116 12161B 1A1F25 0F1317 151A20"),
        ("bar", "1D2229 14181D 262C34 20252C 13171C 1C2027"),
        ("button", "2A3038 191D23 3A424D 242A32 2A313A 2B333D"),
        ("field", "0B0E13 141A21"),
        ("line", "54482D 6B5A36 6B5A30 3D3524 4A4029 4A3F26 2B2820 8D7440 3B3322 17140E"),
        ("accent", "D3AB58 C2A05A E0B04C C9A24B E0BE70 9A7932 F2D48C B08C3E A88B4D C08A2E FFE09A"),
        ("heading", "F6E3B4 F1E6CC"),
        ("text", "D9DFE7"),
        ("quiet", "A4A9B0 95A0AF 7A7360"),
        (OnAccent, "17120A")
    }.SelectMany(row => row.Item2.Split(' ').Select(color => (Color: color, Part: row.Item1))).ToDictionary(row => row.Color, row => row.Part);

    // Letters on an accent-coloured button. Dark or white, whichever can be read.
    private const string OnAccent = "on accent";

    private static readonly Dictionary<string, SolidColorBrush> Plain = [];
    private static readonly Dictionary<(string From, string To, bool Across), LinearGradientBrush> Shaded = [];

    public static IReadOnlyList<Theme> BuiltIn { get; } =
    [
        new("Iron and brass", []),
        Make("Midnight blue", "080C14 0B111C 18233A 243250 0A101B 2C4166 6FA8E8 CFE3FF DCE4F0 9DAABD"),
        Make("Deep forest", "090E0B 0D1410 1A2720 263A2E 0B110D 3A5440 8FBF6A DCEFC8 DCE6DD 9FAEA2"),
        Make("Ember", "0F090A 160D0F 2A181B 3C2226 130B0D 5C2E34 D9737B FFD9D4 EADFDF B3A2A3"),
        Make("Amethyst", "0D0A13 130F1C 231B35 33284C 100D18 4A3A6E B493E6 E9DCFF E2DEEC A8A1B8"),
        Make("Graphite", "0C0C0D 121213 202022 303033 0F0F10 454549 B8BCC4 F2F2F2 E4E4E6 A6A6AA"),
        Make("High contrast", "000000 000000 141414 262626 000000 6A6A6A FFD400 FFFFFF FFFFFF D0D0D0")
    ];

    /// <summary>The ones you made or brought in, for all characters.</summary>
    public static IReadOnlyList<Theme> Own { get; private set; } = [];

    public static Theme Current { get; private set; } = BuiltIn[0];

    public static IEnumerable<Theme> All => BuiltIn.Concat(Own);

    public static string FilePath => Path.Combine(AppPaths.Root, "themes.json");

    /// <summary>For what is drawn from colours instead of the shared brushes.</summary>
    public static event Action? Changed;

    public static bool IsBuiltIn(Theme theme) => BuiltIn.Any(each => Same(each.Name, theme.Name));

    // ---- colours --------------------------------------------------------------------------

    /// <summary>The shared brush for a colour (#RRGGBB or #AARRGGBB) that belongs to the theme, or null for one that doesn't.</summary>
    public static IBrush? Find(string color)
    {
        if (!Plain.TryGetValue(color, out var brush))
        {
            if (!Belongs(color))
            {
                return null;
            }

            Plain[color] = brush = new SolidColorBrush(Now(color));
        }

        return brush;
    }

    /// <summary>A shared brush that goes from one colour to another. Null if neither belongs to the theme.</summary>
    public static IBrush? Find(string from, string to, bool across)
    {
        if (!Shaded.TryGetValue((from, to, across), out var brush))
        {
            if (!Belongs(from) && !Belongs(to))
            {
                return null;
            }

            Shaded[(from, to, across)] = brush = new LinearGradientBrush
            {
                StartPoint = RelativePoint.TopLeft,
                EndPoint = across ? new RelativePoint(1, 0, RelativeUnit.Relative) : new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = Stops(from, to)
            };
        }

        return brush;
    }

    /// <summary>What a colour of Iron and brass is in the theme you use.</summary>
    public static Color Now(string color) => In(Current, color);

    public static Color In(Theme theme, string color)
    {
        var old = Color.Parse(color);
        if (!Belongs(color))
        {
            return old;
        }

        var part = PartOf[color[^6..]];
        if (part == OnAccent)
        {
            return IsLight(Color.Parse(theme["accent"])) ? old : Colors.White;
        }

        return Shade(old, part, theme);
    }

    private static Color Shade(Color old, string part, Theme theme)
    {
        var was = Color.Parse(Parts.First(each => each.Id == part).Default);
        var now = Color.Parse(theme[part]);
        if (was == now)
        {
            return old;
        }

        var shade = now.ToHsl();
        var lighter = Math.Clamp(shade.L + old.ToHsl().L - was.ToHsl().L, 0, 1);
        var made = new HslColor(1, shade.H, shade.S, lighter).ToRgb();
        return old.WithRgb(old == new Color(old.A, was.R, was.G, was.B) ? now : made);
    }

    private static Color WithRgb(this Color from, Color color) => new(from.A, color.R, color.G, color.B);

    private static bool Belongs(string color) => color.Length is 7 or 9 && PartOf.ContainsKey(color[^6..]);

    /// <summary>How bright a colour is to the eye, from 0 to 1.</summary>
    public static double Brightness(Color color)
    {
        static double Part(byte value) => value / 255.0 is var part && part <= 0.04045 ? part / 12.92 : Math.Pow(((value / 255.0) + 0.055) / 1.055, 2.4);
        return (0.2126 * Part(color.R)) + (0.7152 * Part(color.G)) + (0.0722 * Part(color.B));
    }

    private static bool IsLight(Color color) => Brightness(color) > 0.18;

    private static GradientStops Stops(string from, string to) => [new GradientStop(Now(from), 0), new GradientStop(Now(to), 1)];

    private static void Use(Theme theme)
    {
        Current = theme;
        foreach (var (color, brush) in Plain)
        {
            brush.Color = Now(color);
        }

        foreach (var (key, brush) in Shaded)
        {
            brush.GradientStops = Stops(key.From, key.To);
        }

        // Tick boxes, sliders and the like take theirs from here.
        if (Application.Current is { } app)
        {
            foreach (var (name, color) in new[]
            {
                (string.Empty, "#C2A05A"), ("Dark1", "#A88B4D"), ("Dark2", "#8D7440"), ("Dark3", "#6B5A30"), ("Light1", "#D3AB58"), ("Light2", "#E0B04C"), ("Light3", "#F6E3B4")
            })
            {
                app.Resources["SystemAccentColor" + name] = Shade(Color.Parse(color), "accent", theme);
            }
        }

        Changed?.Invoke();
    }

    // ---- keeping --------------------------------------------------------------------------

    /// <summary>What is saved: the name of the one in use, and every one that is not built in.</summary>
    public sealed record Saved(string? Current, List<Theme?>? Own);

    public static Saved Now() => new(Current.Name, [.. Own]);

    /// <summary>Reads the saved themes and puts the chosen one on. Keeps what there is if the file cannot be read.</summary>
    public static void Load()
    {
        try
        {
            Use(File.Exists(FilePath) ? JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath)) : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // As it was.
        }
    }

    private static void Use(Saved? saved)
    {
        var own = new List<Theme>();
        foreach (var theme in saved?.Own ?? [])
        {
            if (Clean(theme) is { } clean && own.Count < MostOwn && !BuiltIn.Concat(own).Any(each => Same(each.Name, clean.Name)))
            {
                own.Add(clean);
            }
        }

        Own = own;
        Use(All.FirstOrDefault(theme => Same(theme.Name, saved?.Current ?? string.Empty)) ?? BuiltIn[0]);
    }

    private static void Save() => AppPaths.WriteWhole(FilePath, JsonSerializer.Serialize(Now()));

    public static void Pick(Theme theme)
    {
        Use(theme);
        Save();
    }

    /// <summary>Adds a theme under a name that is still free, and puts it on.</summary>
    public static Theme Add(Theme theme)
    {
        if (Own.Count >= MostOwn)
        {
            throw new InvalidDataException($"There is room for {MostOwn} themes of your own. Delete one first.");
        }

        var named = theme with { Name = FreeName(theme.Name) };
        Own = [.. Own, named];
        Pick(named);
        return named;
    }

    /// <summary>A copy of the theme you use, to change.</summary>
    public static Theme Copy() => Add(new Theme(Current.Name.StartsWith("My ", StringComparison.Ordinal) ? Current.Name : $"My {Current.Name}", Parts.ToDictionary(part => part.Id, part => Current[part.Id])));

    public static void SetColor(string part, string color)
    {
        var changed = Current with { Colors = new Dictionary<string, string>(Current.Colors) { [part] = color } };
        Replace(changed);
    }

    /// <summary>False if the name is empty or taken.</summary>
    public static bool Rename(string name)
    {
        name = CleanName(name);
        if (name.Length == 0 || All.Any(each => each != Current && Same(each.Name, name)))
        {
            return false;
        }

        Replace(Current with { Name = name });
        return true;
    }

    /// <summary>Deletes the theme you use, and goes back to Iron and brass.</summary>
    public static void Delete()
    {
        Own = [.. Own.Where(theme => theme != Current)];
        Pick(BuiltIn[0]);
    }

    private static void Replace(Theme changed)
    {
        if (IsBuiltIn(Current))
        {
            throw new InvalidOperationException("A built-in theme stays as it is.");
        }

        Own = [.. Own.Select(theme => theme == Current ? changed : theme)];
        Pick(changed);
    }

    /// <summary>Puts themes from an export with the ones here, in place of any with the same name, and uses the same one.</summary>
    public static void Bring(Saved saved)
    {
        var brought = (saved.Own ?? []).Select(Clean).OfType<Theme>().ToList();
        Use(new Saved(saved.Current, [.. brought, .. Own.Where(theme => !brought.Any(each => Same(each.Name, theme.Name)))]));
        Save();
    }

    // ---- sharing --------------------------------------------------------------------------

    private sealed record Shared(int IronmantleTheme, string? Name, Dictionary<string, string>? Colors);

    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static void Export(Theme theme, string path) =>
        AppPaths.WriteWhole(path, JsonSerializer.Serialize(new Shared(1, theme.Name, Parts.ToDictionary(part => part.Id, part => theme[part.Id])), Readable));

    /// <summary>Adds a theme from a file and puts it on. Throws with a reason to show if it is not one.</summary>
    public static Theme Import(string path)
    {
        const string wrong = "That file is not an Ironmantle theme.";
        if (new FileInfo(path).Length > LargestFile)
        {
            throw new InvalidDataException(wrong);
        }

        Shared? shared;
        try
        {
            shared = JsonSerializer.Deserialize<Shared>(File.ReadAllText(path), Readable);
        }
        catch (JsonException)
        {
            throw new InvalidDataException(wrong);
        }

        if (shared?.IronmantleTheme > 1)
        {
            throw new InvalidDataException("That theme was made with a newer Ironmantle. Update this one first.");
        }

        return shared is { IronmantleTheme: 1, Colors: not null } && Clean(new Theme(shared.Name ?? string.Empty, shared.Colors)) is { Colors.Count: > 0 } theme
            ? Add(theme)
            : throw new InvalidDataException(wrong);
    }

    // ---- helpers --------------------------------------------------------------------------

    /// <summary>Only the parts and colours that make sense. Null if there is no name.</summary>
    private static Theme? Clean(Theme? theme)
    {
        if (theme is not { Name: not null, Colors: not null } || CleanName(theme.Name) is not { Length: > 0 } name)
        {
            return null;
        }

        var colors = new Dictionary<string, string>();
        foreach (var part in Parts)
        {
            if (theme.Colors.GetValueOrDefault(part.Id) is { Length: 7 } color && color[0] == '#' && color.Skip(1).All(char.IsAsciiHexDigit))
            {
                colors[part.Id] = color.ToUpperInvariant();
            }
        }

        return new Theme(name, colors);
    }

    private static string CleanName(string name)
    {
        var clean = new string([.. name.Where(letter => !char.IsControl(letter))]).Trim();
        return clean.Length > LongestName ? clean[..LongestName].Trim() : clean;
    }

    private static string FreeName(string name)
    {
        name = CleanName(name);
        for (var number = 2; ; number++)
        {
            if (!All.Any(each => Same(each.Name, name)))
            {
                return name;
            }

            var end = $" {number}";
            var start = name.LastIndexOf(' ') is > 0 and var at && int.TryParse(name[(at + 1)..], out _) ? name[..at] : name;
            name = start[..Math.Min(start.Length, LongestName - end.Length)] + end;
        }
    }

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private static Theme Make(string name, string colors) =>
        new(name, Parts.Zip(colors.Split(' ')).ToDictionary(pair => pair.First.Id, pair => "#" + pair.Second));
}
