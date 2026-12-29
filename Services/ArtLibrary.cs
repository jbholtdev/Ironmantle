using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Ironmantle.ViewModels;

namespace Ironmantle.Services;

/// <summary>One creature in the library's index.</summary>
public sealed record CreatureEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("noun")] string? Noun,
    [property: JsonPropertyName("family")] string? Family,
    [property: JsonPropertyName("body")] string Body,
    [property: JsonPropertyName("size")] string? Size,
    [property: JsonPropertyName("height_ft")] double? HeightFeet,
    [property: JsonPropertyName("zones")] List<string>? Zones,
    [property: JsonPropertyName("terrain")] List<string>? Terrain = null,
    [property: JsonPropertyName("level")] int? Level = null,
    [property: JsonPropertyName("undead")] bool? Undead = null);

/// <summary>A kind of place many zones share, from Backgrounds/scenes.json. Terrain and Climate are the game's numbers for rooms it suits; Until stands in while File is not painted.</summary>
public sealed record SharedScene(
    [property: JsonPropertyName("scene")] string Scene,
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("until")] string? Until = null,
    [property: JsonPropertyName("inside")] bool? Inside = null,
    [property: JsonPropertyName("terrain")] List<int>? Terrain = null,
    [property: JsonPropertyName("climate")] List<int>? Climate = null);

/// <summary>One spell in the library's list. Effect names its picture; an Attack goes on the target, the rest on whoever it helps.</summary>
public sealed record SpellEntry(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("effect")] string Effect,
    [property: JsonPropertyName("scale")] double Scale = 1);

public sealed record CombatTrigger(
    [property: JsonPropertyName("effect")] string Effect,
    [property: JsonPropertyName("recipient")] string Recipient,
    [property: JsonPropertyName("patterns")] string[] Patterns,
    [property: JsonPropertyName("hints")] string[] Hints);

/// <summary>Something drawn into a room. Art is a picture or a folder of poses in the Library; X runs from 0 (left) to 1; Height 1 is as tall as a person.</summary>
public sealed record RoomSprite(
    [property: JsonPropertyName("art")] string Art,
    [property: JsonPropertyName("x")] double X = 0.7,
    [property: JsonPropertyName("height")] double Height = 1);

/// <summary>The look of one particular room, from Backgrounds/rooms.json. Room is part of its title, or its number.</summary>
public sealed record RoomScene(
    [property: JsonPropertyName("room")] string Room,
    [property: JsonPropertyName("file")] string? File = null,
    [property: JsonPropertyName("sprites")] List<RoomSprite>? Sprites = null);

/// <summary>One picture. Box is where something is drawn, as a share of the square canvas; Solid is how much of it is filled.</summary>
public sealed record SpriteFrame(Bitmap Image, Rect Source, Rect Box, double Solid);

/// <summary>The pictures of one creature, character or spell. Empty until they have been read from disk.</summary>
public sealed class Sprite
{
    public const string Idle = "idle";

    public Dictionary<string, SpriteFrame[]> Poses { get; internal set; } = [];

    /// <summary>quadruped, biped and so on, which decides how it falls over.</summary>
    public string Body { get; init; } = "biped";

    internal string Folder { get; init; } = string.Empty;

    internal DateTime FolderTime { get; init; }

    internal long LastUsed { get; set; }

    public bool Has(string pose) => Poses.ContainsKey(pose);

    public SpriteFrame[] Frames(string pose) =>
        Poses.TryGetValue(pose, out var frames) || Poses.TryGetValue(Idle, out frames) ? frames : [];

    /// <summary>
    /// A lunge is wider than a standing pose, so on the same canvas the body is drawn smaller.
    /// The filled area puts it back to the size it had.
    /// </summary>
    public double ScaleOf(SpriteFrame frame) =>
        Poses.TryGetValue(Idle, out var idle) && frame.Solid > 0 ? Math.Clamp(Math.Sqrt(idle[0].Solid / frame.Solid), 0.7, 1.6) : 1;
}

/// <summary>
/// Finds and reads pictures from the Library folder. Pictures are read when first needed, so art
/// added while playing shows up the next time that creature appears. Call it from the UI thread.
/// </summary>
public static partial class ArtLibrary
{
    /// <summary>Plenty for how big anything is drawn, at under half the memory of the full picture.</summary>
    private const int DecodedSize = 512;

    private const int MaxFrames = 160;

    private const int MaxPaintings = 12;

    private static readonly JsonSerializerOptions Forgiving = new() { AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip };

    internal static readonly string[] PoseNames = [Sprite.Idle, "attack", "cast", "hurt", "prone", "sit", "kneel", "dead"];
    private static readonly Dictionary<string, Sprite> Sprites = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Bitmap?> Backdrops = new(StringComparer.OrdinalIgnoreCase);
    private static Lazy<string?> FoundRoot = null!;
    private static Lazy<Dictionary<string, CreatureEntry>> Index = null!;
    private static Lazy<Dictionary<string, string>> Zones = null!;
    private static Lazy<List<SharedScene>> Scenes = null!;
    private static Lazy<Dictionary<string, List<string>>> ZoneTerrain = null!;
    private static Lazy<Dictionary<string, SpellEntry>> Spells = null!;
    private static Lazy<Dictionary<string, double>> EffectSizes = null!;
    private static Lazy<(List<CombatTrigger> Rules, SearchValues<string> Hints)> Triggers = null!;
    private static List<RoomScene> _rooms = [];
    private static DateTime _roomsTime;
    private static long _uses;

    /// <summary>Pictures asked for earlier are ready to draw.</summary>
    public static event Action? Loaded;

    /// <summary>A character got new pictures while playing.</summary>
    public static event Action? LooksChanged;

    public static void AnnounceLooks() => LooksChanged?.Invoke();

    static ArtLibrary() => Forget();

    /// <summary>Reads everything again, after new artwork was put in place.</summary>
    public static void Reload()
    {
        Forget();
        Sprites.Clear();
        Backdrops.Clear();
        _roomsTime = default;
        LooksChanged?.Invoke();
        Loaded?.Invoke();
    }

    private static void Forget()
    {
        FoundRoot = new(FindRoot);
        Index = new(ReadIndex);
        Zones = new(ReadZones);
        Scenes = new(() => ReadList<SharedScene>("Backgrounds", "scenes.json").Where(scene => scene?.Scene is not null && scene.File is not null).ToList());
        ZoneTerrain = new(ReadZoneTerrain);
        Spells = new(ReadSpells);
        EffectSizes = new(() => Spells.Value.Values.Where(x => x.Scale > 1)
            .GroupBy(x => x.Id.ToString()).ToDictionary(g => g.Key, g => Math.Min(2, g.First().Scale)));
        Triggers = new(() =>
        {
            var rules = ReadList<CombatTrigger>("Flares", "triggers.json");
            var hints = rules.Where(r => r?.Hints != null).SelectMany(r => r.Hints)
                .Where(h => !string.IsNullOrEmpty(h)).Distinct().ToArray();
            return (rules, SearchValues.Create(hints, StringComparison.OrdinalIgnoreCase));
        });
    }

    public static string? Root => FoundRoot.Value;

    /// <summary>Where downloaded artwork goes.</summary>
    private static string OwnRoot => Path.Combine(AppPaths.Root, "Library");

    /// <summary>True if the artwork is the downloaded kind, which updates may change. A Library beside the program is not.</summary>
    public static bool IsOurs => Root == OwnRoot;

    /// <summary>
    /// Before 1.0.3 the Library was installed beside the program. Brings over what people put in it themselves:
    /// their characters' pictures and the list of rooms. The old files stay where they are.
    /// </summary>
    public static void BringOwnFiles()
    {
        var old = Path.Combine(AppContext.BaseDirectory, "Library");
        var done = Path.Combine(OwnRoot, "brought-over.txt");
        if (!IsOurs || !Directory.Exists(old) || File.Exists(done))
        {
            return;
        }

        try
        {
            var looks = Path.Combine(old, OwnLooks);
            var files = (Directory.Exists(looks) ? Directory.GetFiles(looks, "*", SearchOption.AllDirectories) : []).Append(Path.Combine(old, "Backgrounds", "rooms.json"));
            foreach (var file in files.Where(File.Exists))
            {
                var place = Path.Combine(OwnRoot, Path.GetRelativePath(old, file));
                if (!File.Exists(place))
                {
                    AppPaths.WriteWhole(place, File.ReadAllBytes(file));
                }
            }

            AppPaths.WriteWhole(done, "Your own pictures and rooms.json were copied here from " + old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tried again the next time Ironmantle starts.
        }
    }

    // ---- creatures ------------------------------------------------------------------------

    /// <summary>
    /// The creature the game means. It may put words in front ("a glittering barghest"), so they are
    /// dropped one at a time until the rest is a creature we know.
    /// </summary>
    public static CreatureEntry? FindCreature(string name)
    {
        name = name.Trim().ToLowerInvariant();
        var rest = name;
        while (rest.Length > 0)
        {
            if (Index.Value.TryGetValue(rest, out var entry))
            {
                return entry;
            }

            // Keep the faction even when the job is shared with bandits, as in "Grimswarm orc marauder".
            if (rest.StartsWith("grimswarm ", StringComparison.Ordinal))
            {
                return Grimswarm(rest);
            }

            var space = rest.IndexOf(' ');
            if (space < 0)
            {
                return rest == name ? Bandit("", rest) : null;
            }

            if (space == rest.LastIndexOf(' ') && Bandit(rest[..space], rest[(space + 1)..]) is { } bandit)
            {
                return bandit;
            }

            rest = rest[(space + 1)..];
        }

        return null;
    }

    /// <summary>
    /// The level of a released undead. The game leaves the first word out there: "the Citadel guardsman's body" is a
    /// decaying Citadel guardsman. So the creatures in the room come first, the dead ones before the rest. Otherwise it
    /// is any undead that name fits, but only if they are all the same level.
    /// </summary>
    public static int? UndeadLevel(string released, IEnumerable<Foe> room)
    {
        bool Fits(string name) => name.Equals(released, StringComparison.OrdinalIgnoreCase) || name.EndsWith(" " + released, StringComparison.OrdinalIgnoreCase);

        foreach (var foe in room.Where(foe => Fits(foe.Name)).OrderByDescending(foe => foe.Status.Contains("dead", StringComparison.OrdinalIgnoreCase)))
        {
            if (FindCreature(foe.Name)?.Level is { } level)
            {
                return level;
            }
        }

        var levels = Index.Value.Values.Where(entry => entry.Undead == true && entry.Level is not null && Fits(entry.Name)).Select(entry => entry.Level).Distinct().ToList();
        return levels.Count == 1 ? levels[0] : null;
    }

    // BanditPatrol's ten nouns, paired with Lich's bandit races so unrelated thieves and rogues keep their art.
    private static CreatureEntry? Bandit(string race, string job)
    {
        var picture = job switch
        {
            "thief" or "rogue" or "mugger" or "robber" => "human thief",
            "marauder" or "brigand" or "thug" => "human brigand",
            "bandit" or "outlaw" or "highwayman" => "bandit",
            _ => null
        };
        if (picture is null)
        {
            return null;
        }

        var look = race switch
        {
            "halfling" => "halfling highwayman",
            "half-elven" => "half-elven highwayman",
            "half-krolvin" => "half-krolvin marauder",
            "" or "dwarven" or "elven" or "erithian" or "human" or "giantman" or "gnomish" => picture,
            _ => null
        };
        return look is null ? null : Index.Value.GetValueOrDefault(look) ?? Index.Value.GetValueOrDefault("bandit");
    }

    private static CreatureEntry? Grimswarm(string name)
    {
        var words = name.Split(' ');
        var race = words[1];
        var job = words[^1] switch
        {
            "spellbinder" or "healer" or "empath" or "warlock" or "sorcerer" or "sorceress" or "elementalist"
                or "mage" or "wizard" or "acolyte" or "battlemage" or "shaman" or "cleric" or "initiate"
                or "dissembler" or "warmage" or "witch" or "adept" => race == "orc" ? "sorceress" : "shaman",
            "sniper" or "archer" or "ranger" or "scout" or "hunter" or "huntmaster" or "huntmistress" =>
                race == "orc" ? "archer" : "ranger",
            _ => race switch { "troll" => "soldier", "orc" => "raider", _ => "skirmisher" }
        };
        return Index.Value.GetValueOrDefault($"grimswarm {race} {job}")
            ?? Index.Value.GetValueOrDefault($"grimswarm {race} skirmisher")
            ?? Index.Value.GetValueOrDefault("grimswarm");
    }

    public static Sprite CreatureSprite(string name, CreatureEntry? entry)
    {
        if (Root is null)
        {
            return new Sprite();
        }

        var home = Path.Combine(Root, "Creatures");
        if (entry is not null)
        {
            var folder = Path.Combine(home, "creatures", entry.Id);
            if (File.Exists(Path.Combine(folder, "idle.png")))
            {
                return Get(folder, entry.Body, () => PoseFiles(folder));
            }

            var family = Path.Combine(home, "families", entry.Family + ".png");
            if (entry.Family is not null && File.Exists(family))
            {
                return Get(family, entry.Body, () => Single(family));
            }
        }

        var fallback = Path.Combine(home, "default.png");
        return Get(fallback, "biped", () => Single(fallback));
    }

    // ---- characters -----------------------------------------------------------------------

    /// <summary>The folder in Library for pictures made on this computer. Git leaves them out.</summary>
    public const string OwnLooks = "custom";

    /// <summary>Every look there is a picture for, as "class/variant". Your own are "custom/name".</summary>
    public static List<string> Looks()
    {
        if (Root is null)
        {
            return [];
        }

        return Folders(Path.Combine(Root, "Characters"))
            .Append(Path.Combine(Root, OwnLooks))
            .SelectMany(Folders)
            .Where(folder => !Path.GetFileName(folder).Contains('.'))
            .Select(folder => $"{Path.GetFileName(Path.GetDirectoryName(folder))}/{Path.GetFileName(folder)}")
            .Where(look => File.Exists(Path.Combine(LookFolder(look), "idle.png")))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

        static string[] Folders(string home) => Directory.Exists(home) ? Directory.GetDirectories(home) : [];
    }

    /// <summary>Where the pictures of a look are: Library/custom/name for your own, Library/Characters/class/variant for the rest.</summary>
    public static string LookFolder(string look) =>
        look.StartsWith(OwnLooks + "/", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(Root ?? string.Empty, look)
            : Path.Combine(Root ?? string.Empty, "Characters", look);

    /// <summary>What you look like until you pick something.</summary>
    public static string DefaultLook(string figure)
    {
        var looks = Looks();
        return looks.FirstOrDefault(look => look.Contains($"/{figure}_", StringComparison.OrdinalIgnoreCase)) ?? looks.FirstOrDefault() ?? string.Empty;
    }

    /// <summary>The look made for one character, in custom/name. Null if there is none.</summary>
    public static string? LookNamed(string character) =>
        Root is null || character.Length == 0 || character != AppPaths.SafeName(character) ? null
            : File.Exists(Path.Combine(LookFolder($"{OwnLooks}/{character}"), "idle.png")) ? $"{OwnLooks}/{character}" : null;

    /// <summary>The pictures of a look: "class/variant" or "custom/name".</summary>
    public static Sprite CharacterSprite(string look)
    {
        var parts = look.Split('/');
        if (Root is null || parts.Length != 2 || parts.Any(part => part.Length == 0 || part != AppPaths.SafeName(part) || part.StartsWith('.')))
        {
            return new Sprite();
        }

        var folder = LookFolder(look);
        return Get(folder, "biped", () => PoseFiles(folder));
    }

    // ---- spells and places ----------------------------------------------------------------

    private static readonly (string Other, string Name)[] OtherSpellNames = [("Heal", "Harm"), ("Traveller's Song", "Traveler's Song")];

    public static SpellEntry? FindSpell(string name) => Spells.Value.GetValueOrDefault(name.Trim());

    public static double EffectScale(string effect) => EffectSizes.Value.GetValueOrDefault(effect, 1d);
    public static IReadOnlyList<CombatTrigger> CombatTriggers => Triggers.Value.Rules;
    public static bool MayFlare(string text) => text.AsSpan().ContainsAny(Triggers.Value.Hints);

    /// <summary>
    /// The spell named in a line such as "...in the prayer for Mantle of Faith..." or "...to aid you with
    /// the Fire Spirit spell...", which is how the game names one prepared and cast in a single step.
    /// </summary>
    public static SpellEntry? SpellNamedIn(string line)
    {
        line = line.Trim();
        return !line.EndsWith("...", StringComparison.Ordinal) ? null : Spells.Value
            .Where(spell => HasWords(line, spell.Key))
            .OrderByDescending(spell => spell.Key.Length)
            .Select(spell => spell.Value)
            .FirstOrDefault();
    }

    private static bool HasWords(string line, string words)
    {
        var at = line.IndexOf(words, StringComparison.Ordinal);
        return at > 0 && !char.IsLetter(line[at - 1]) && !char.IsLetter(line[at + words.Length]);
    }

    /// <summary>What a spell without a picture of its own looks like.</summary>
    public const string AnySpell = "arcane";

    /// <summary>The spell's own picture (Spells/908.png), or one for its kind if there is such a file, otherwise the one for any spell.</summary>
    public static string EffectOf(SpellEntry spell) =>
        Array.Find([spell.Id.ToString(), spell.Effect], name => Root is not null && File.Exists(Path.Combine(Root, "Spells", name + ".png"))) ?? AnySpell;

    public static Sprite EffectSprite(string effect)
    {
        if (Root is null || effect.Length == 0 || !effect.All(char.IsAsciiLetterOrDigit))
        {
            return new Sprite();
        }

        var triggered = effect.StartsWith("flare", StringComparison.Ordinal) || effect.StartsWith("proc", StringComparison.Ordinal);
        var file = Path.Combine(Root, triggered ? "Flares" : "Spells", effect + ".png");
        return Get(file, "biped", () => Single(file), ReadSheet);
    }

    /// <summary>What the battlefield shows until it knows of a better place.</summary>
    public const string DefaultPlace = "scenes/castle.png";

    /// <summary>
    /// The painting for a fight, as a file in Backgrounds: the zone's own if it has one, otherwise the
    /// shared scene that best suits the creatures and what the game says about the room. Null if none does.
    /// </summary>
    public static string? PlaceFor(string roomTitle, RoomSetting? room, IReadOnlyCollection<CreatureEntry> creatures)
    {
        // A zone's painting shows it from outside, which is wrong for its crypts and cellars.
        bool Suits(string zone) => room is not { Inside: true } || Scenes.Value.Find(scene => scene.Scene == TerrainOf(zone).FirstOrDefault())?.Inside != false;
        if (Zones.Value.Keys.FirstOrDefault(zone => roomTitle.Contains(Short(zone), StringComparison.OrdinalIgnoreCase)) is { } named && Suits(named))
        {
            return Zones.Value[named];
        }

        // "Lower Trollfang, Forest" names a zone even though it has no painting.
        var area = roomTitle.Split(',')[0].Trim('[', ']', ' ');
        var here = ZoneTerrain.Value.Keys.FirstOrDefault(zone => area.Equals(Short(zone), StringComparison.OrdinalIgnoreCase) || area.Equals(zone, StringComparison.OrdinalIgnoreCase));
        var local = here is null ? [] : TerrainOf(here);
        var living = creatures.Where(creature => creature.Terrain is { Count: > 0 }).ToList();
        double Score(SharedScene scene)
        {
            var score = living.Sum(creature => Rank(creature.Terrain!, scene.Scene)) / Math.Max(1, living.Count) + (2 * Rank(local, scene.Scene));
            if (room is null)
            {
                return score;
            }

            var ground = scene.Terrain?.Contains(room.Terrain) == true && !room.Inside;
            var weather = scene.Climate?.Contains(room.Climate) == true && !room.Inside;
            if (score <= 0 && !ground && !weather)
            {
                return 0;
            }

            return score + (ground ? 0.75 : 0) + (weather ? 1.5 : 0) + (scene.Inside is { } inside ? inside == room.Inside ? 0.5 : -1 : 0);
        }

        foreach (var scene in Scenes.Value.Select(scene => (Scene: scene, Score: Score(scene))).Where(item => item.Score > 0).OrderByDescending(item => item.Score).Select(item => item.Scene))
        {
            // One of the places these creatures live may have a painting of just this kind.
            var own = creatures.SelectMany(creature => creature.Zones ?? [])
                .Where(zone => Zones.Value.ContainsKey(zone) && TerrainOf(zone).FirstOrDefault() == scene.Scene)
                .GroupBy(zone => zone)
                .MaxBy(group => group.Count())?.Key;
            if (new[] { own is null ? null : Zones.Value[own], scene.File, scene.Until }.FirstOrDefault(Painted) is { } file)
            {
                return file;
            }
        }

        return creatures.SelectMany(creature => creature.Zones ?? [])
            .Where(zone => Zones.Value.ContainsKey(zone) && Suits(zone))
            .GroupBy(zone => zone)
            .MaxBy(group => group.Count()) is { } last ? Zones.Value[last.Key] : null;
    }

    private static string Short(string zone) => zone.StartsWith("The ", StringComparison.Ordinal) ? zone[4..] : zone;

    private static List<string> TerrainOf(string zone) => ZoneTerrain.Value.GetValueOrDefault(zone) ?? [];

    // The first is the most typical; the rest count a little less.
    private static double Rank(List<string> terrain, string scene) => terrain.IndexOf(scene) switch { < 0 => 0, 0 => 1, _ => 0.6 };

    private static bool Painted(string? name) => name is not null && Inside("Backgrounds", name) is { } file && File.Exists(file);

    /// <summary>What was set up for this very room, if anything. Edits to the file count from the next room on.</summary>
    public static RoomScene? RoomFor(string title, string id)
    {
        if (Root is null)
        {
            return null;
        }

        var time = File.GetLastWriteTimeUtc(Path.Combine(Root, "Backgrounds", "rooms.json"));
        if (time != _roomsTime)
        {
            _roomsTime = time;
            _rooms = ReadList<RoomScene>("Backgrounds", "rooms.json").Where(room => !string.IsNullOrWhiteSpace(room?.Room)).ToList();
        }

        // The most exact name wins: "Tykel's Arms, Bar" over "Tykel's Arms".
        return _rooms.Where(room => room.Room.All(char.IsAsciiDigit)
                ? room.Room == id || NumberRegex().Matches(title).Any(number => number.Value == room.Room)
                : title.Contains(room.Room.Trim(), StringComparison.OrdinalIgnoreCase))
            .MaxBy(room => room.Room.Length);
    }

    public static Sprite RoomArt(string art)
    {
        if (Inside(string.Empty, art) is not { } path)
        {
            return new Sprite();
        }

        return Directory.Exists(path) ? Get(path, "biped", () => PoseFiles(path)) : Get(path, "biped", () => Single(path));
    }

    /// <summary>A picture in Backgrounds. Null until it has been read, or if there is none.</summary>
    public static Bitmap? Painting(string name)
    {
        if (Backdrops.TryGetValue(name, out var known))
        {
            return known;
        }

        if (Inside("Backgrounds", name) is not { } file || !File.Exists(file))
        {
            return null;
        }

        while (Backdrops.Count >= MaxPaintings)
        {
            Backdrops.Remove(Backdrops.Keys.First());
        }

        Backdrops[name] = null;
        _ = Task.Run(() =>
        {
            Bitmap? image = null;
            try
            {
                image = new Bitmap(file);
            }
            catch (Exception)
            {
                // A half-written picture leaves the plain background.
            }

            Dispatcher.UIThread.Post(() =>
            {
                Backdrops[name] = image;
                Loaded?.Invoke();
            });
        });
        return null;
    }

    /// <summary>The full path of something in a Library folder, or null if the name leads out of it.</summary>
    private static string? Inside(string folder, string? name)
    {
        if (Root is null || string.IsNullOrWhiteSpace(name) || name.Contains('\0'))
        {
            return null;
        }

        var home = Path.GetFullPath(Path.Combine(Root, folder)).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(home, name));
        return path.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    // ---- reading --------------------------------------------------------------------------

    private static Sprite Get(string key, string body, Func<Dictionary<string, List<string>>> files, Func<string, List<SpriteFrame>>? read = null)
    {
        // A folder's time changes when a picture is added to it.
        var time = Directory.Exists(key) ? Directory.GetLastWriteTimeUtc(key) : default;
        if (Sprites.TryGetValue(key, out var known) && known.FolderTime == time)
        {
            known.LastUsed = ++_uses;
            return known;
        }

        var sprite = new Sprite { Body = body, Folder = key, FolderTime = time, LastUsed = ++_uses };
        Sprites[key] = sprite;
        _ = Task.Run(() =>
        {
            var poses = new Dictionary<string, SpriteFrame[]>();
            try
            {
                foreach (var (pose, paths) in files())
                {
                    var frames = paths.SelectMany(read ?? ReadFrames).ToArray();
                    if (frames.Length > 0)
                    {
                        poses[pose] = frames;
                    }
                }
            }
            catch (IOException)
            {
                // The folder went away while it was being read.
            }

            Dispatcher.UIThread.Post(() =>
            {
                sprite.Poses = poses;
                Trim();
                Loaded?.Invoke();
            });
        });
        return sprite;
    }

    // Whatever is still on screen keeps its own reference, so forgetting it here is safe.
    private static void Trim()
    {
        var total = Sprites.Values.Sum(sprite => sprite.Poses.Values.Sum(frames => frames.Length));
        foreach (var old in Sprites.Values.OrderBy(sprite => sprite.LastUsed).ToList())
        {
            if (total <= MaxFrames)
            {
                return;
            }

            total -= old.Poses.Values.Sum(frames => frames.Length);
            Sprites.Remove(old.Folder);
        }
    }

    private static Dictionary<string, List<string>> Single(string file) => new() { [Sprite.Idle] = File.Exists(file) ? [file] : [] };

    // attack.png, then attack_2.png, attack_3.png and so on.
    private static Dictionary<string, List<string>> PoseFiles(string folder) =>
        PoseNames.ToDictionary(pose => pose, pose => Numbered(folder, pose + "*.png")
            .Where(file => PoseRegex().Replace(Path.GetFileNameWithoutExtension(file), string.Empty) == pose)
            .ToList());

    private static IEnumerable<string> Numbered(string folder, string pattern) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, pattern).OrderBy(file => int.TryParse(LastNumberRegex().Match(Path.GetFileNameWithoutExtension(file)).Value, out var at) ? at : 0).ThenBy(file => file, StringComparer.OrdinalIgnoreCase)
            : [];

    /// <summary>One picture, or several side by side when the file is a strip of squares.</summary>
    private static List<SpriteFrame> ReadFrames(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            var header = new byte[24];
            stream.ReadExactly(header);
            var width = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
            var height = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
            var count = height > 0 && width % height == 0 ? Math.Clamp(width / height, 1, 16) : 1;
            stream.Position = 0;
            var image = Bitmap.DecodeToHeight(stream, Math.Min(DecodedSize, Math.Max(1, height)));
            var each = image.PixelSize.Width / count;
            return Enumerable.Range(0, count).Select(at => Measure(image, new PixelRect(at * each, 0, each, image.PixelSize.Height))).ToList();
        }
        catch (Exception)
        {
            // Art may be half written while another program saves it; it is read again when the folder changes.
            return [];
        }
    }

    /// <summary>A spell: sixteen pictures in four rows of four.</summary>
    private static List<SpriteFrame> ReadSheet(string file)
    {
        try
        {
            var image = new Bitmap(file);
            var each = image.PixelSize.Width / 4;
            return Enumerable.Range(0, 16).Select(at => new SpriteFrame(image, new Rect(at % 4 * each, at / 4 * each, each, each), new Rect(0, 0, 1, 1), 1)).ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    internal static SpriteFrame Measure(Bitmap image, PixelRect area)
    {
        var stride = area.Width * 4;
        var pixels = new byte[stride * area.Height];
        var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            image.CopyPixels(area, pinned.AddrOfPinnedObject(), pixels.Length, stride);
        }
        finally
        {
            pinned.Free();
        }

        var (left, top, right, bottom, solid) = (area.Width, area.Height, 0, 0, 0);
        for (var y = 0; y < area.Height; y++)
        {
            for (var x = 0; x < area.Width; x++)
            {
                if (pixels[(y * stride) + (x * 4) + 3] > 100)
                {
                    solid++;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x + 1);
                    top = Math.Min(top, y);
                    bottom = y + 1;
                }
            }
        }

        double w = area.Width, h = area.Height;
        var box = solid == 0 ? new Rect(0, 0, 1, 1) : new Rect(left / w, top / h, (right - left) / w, (bottom - top) / h);
        return new SpriteFrame(image, new Rect(area.X, area.Y, area.Width, area.Height), box, solid / (w * h));
    }

    private static string? FindRoot()
    {
        if (Environment.GetEnvironmentVariable("IRONMANTLE_LIBRARY") is { Length: > 0 } custom)
        {
            return Directory.Exists(custom) ? custom : null;
        }

        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var library = Path.Combine(folder.FullName, "Library");
            if (File.Exists(Path.Combine(library, "Creatures", "creatures.json")))
            {
                return library;
            }
        }

        return OwnRoot;
    }

    private static Dictionary<string, CreatureEntry> ReadIndex()
    {
        var index = new Dictionary<string, CreatureEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in ReadList<CreatureEntry>("Creatures", "creatures.json"))
        {
            index.TryAdd(entry.Name, entry);
        }

        return index;
    }

    private static Dictionary<string, string> ReadZones()
    {
        var zones = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var zone in ReadList<ZoneEntry>("Backgrounds", "zones.json"))
        {
            zones.TryAdd(zone.Zone, zone.File);
        }

        return zones;
    }

    private static Dictionary<string, List<string>> ReadZoneTerrain()
    {
        try
        {
            if (Root is not null && JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(Path.Combine(Root, "Backgrounds", "zone-terrain.json")), Forgiving) is { } read)
            {
                return new Dictionary<string, List<string>>(read, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Creatures still bring their own.
        }

        return new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, SpellEntry> ReadSpells()
    {
        var spells = new Dictionary<string, SpellEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var spell in ReadList<SpellEntry>("Spells", "spells.json"))
        {
            // One entry can go by two names: "Smite/Bane" is Smite in the game's tag and Bane in its text.
            foreach (var name in spell.Name.Split('/'))
            {
                spells.TryAdd(name.Trim(), spell);
            }
        }

        foreach (var (other, name) in OtherSpellNames)
        {
            if (spells.TryGetValue(name, out var spell))
            {
                spells.TryAdd(other, spell);
            }
        }

        return spells;
    }

    private static List<T> ReadList<T>(params string[] path)
    {
        if (Root is null)
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<T>>(File.ReadAllText(Path.Combine([Root, .. path])), Forgiving) ?? [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private sealed record ZoneEntry([property: JsonPropertyName("zone")] string Zone, [property: JsonPropertyName("file")] string File);

    [GeneratedRegex(@"_?\d+$")]
    private static partial Regex PoseRegex();

    [GeneratedRegex(@"\d+")]
    private static partial Regex NumberRegex();

    [GeneratedRegex(@"\d+$")]
    private static partial Regex LastNumberRegex();
}
