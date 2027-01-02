using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Input;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Models;

public enum GroupLayout { Compact, Portraits, Party }

public sealed class DockGroup
{
    public List<string> Tabs { get; set; } = [];

    public string Active { get; set; } = string.Empty;

    /// <summary>Height set by the user, or null to size to content or fill.</summary>
    public double? Height { get; set; }

    public bool Shut { get; set; }

    /// <summary>Sits to the right of the group before it, sharing its row, instead of below it.</summary>
    public bool Beside { get; set; }

    /// <summary>How much of a shared row's width it gets, compared with its neighbours.</summary>
    public double Share { get; set; } = 1;

    /// <summary>Continues the previous column vertically within the same row.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Below { get; set; }

    /// <summary>Relative height within a column. Height remains the size of the entire row.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? StackShare { get; set; }

    [JsonIgnore]
    public bool StartsRow => !Beside && !Below;

    public static DockGroup Of(params string[] tabs) => new() { Tabs = [.. tabs], Active = tabs[0] };

    public static DockGroup Sized(double height, params string[] tabs)
    {
        var group = Of(tabs);
        group.Height = height;
        return group;
    }
}

public sealed class FloatBounds
{
    public int X { get; set; }

    public int Y { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    /// <summary>Came up by itself over the game: closing it closes the panel, where another floating panel docks again.</summary>
    public bool PopUp { get; set; }
}

/// <summary>Where a panel was when you closed it or popped it out.</summary>
public sealed class ClosedPlace
{
    /// <summary>0 for the left dock, 1 for the middle, 2 for the right one.</summary>
    public int Zone { get; set; }

    /// <summary>Its group's place in the dock.</summary>
    public int At { get; set; }

    /// <summary>Its place among the tabs.</summary>
    public int Tab { get; set; }

    /// <summary>The tabs it shared a group with.</summary>
    public List<string> With { get; set; } = [];

    public double? Height { get; set; }

    public bool Beside { get; set; }

    public double Share { get; set; } = 1;

    /// <summary>The group after it shared its row.</summary>
    public bool Leads { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Below { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LeadsColumn { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? StackShare { get; set; }
}

public sealed class DockLayout
{
    /// <summary>Scripts can bring any number of panels, so only this many closed ones are remembered.</summary>
    private const int MostClosed = 100;

    public Dictionary<string, ClosedPlace> Closed { get; set; } = [];

    /// <summary>Takes a panel out and remembers where in the docks it was.</summary>
    public void Close(string id)
    {
        var zones = Zones.ToList();
        for (var zone = 0; zone < zones.Count; zone++)
        {
            var groups = zones[zone];
            var at = groups.FindIndex(group => group.Tabs.Contains(id));
            if (at < 0)
            {
                continue;
            }

            if (Closed.Count >= MostClosed && !Closed.ContainsKey(id))
            {
                Closed.Remove(Closed.Keys.First());
            }

            var group = groups[at];
            Closed[id] = new ClosedPlace
            {
                Zone = zone,
                At = at,
                Tab = group.Tabs.IndexOf(id),
                With = group.Tabs.Where(tab => tab != id).ToList(),
                Height = group.Height,
                Beside = group.Beside,
                Share = group.Share,
                Leads = group.StartsRow && at + 1 < groups.Count && groups[at + 1].Beside,
                Below = group.Below,
                LeadsColumn = !group.Below && at + 1 < groups.Count && groups[at + 1].Below,
                StackShare = group.StackShare
            };
            break;
        }

        Remove(id);
    }

    /// <summary>Puts a panel back where it was closed: with its old neighbours, or else in a box of its own. False if it never was.</summary>
    public bool Reopen(string id)
    {
        if (!Closed.Remove(id, out var place) || place is null || place.Zone is < 0 or > 2)
        {
            return false;
        }

        var groups = Zones.ElementAt(place.Zone);
        var home = groups.Where(group => group.Tabs.Any(place.With.Contains)).MaxBy(group => group.Tabs.Count(place.With.Contains));
        if (home is not null)
        {
            home.Tabs.Insert(Math.Clamp(place.Tab, 0, home.Tabs.Count), id);
            home.Active = id;
            home.Shut = false;
        }
        else
        {
            var at = Math.Clamp(place.At, 0, groups.Count);
            var next = at < groups.Count ? groups[at] : null;
            var group = DockGroup.Of(id);
            group.Height = place.Height;
            group.Share = place.Share;
            group.Below = at > 0 && place.Below;
            group.Beside = !group.Below && at > 0 && (place.Beside || next?.Beside == true);
            group.StackShare = place.StackShare;
            groups.Insert(at, group);

            // Put a promoted neighbour back in its old column or row.
            if (place.LeadsColumn && next is not null)
            {
                next.Below = true;
                next.Beside = false;
                next.Height = null;
            }
            else if (place.Leads && next is not null && !next.Below)
            {
                next.Beside = true;
                next.Height = null;
            }
        }

        if (place.Zone == 0)
        {
            HideLeft = false;
        }
        else if (place.Zone == 2)
        {
            HideRight = false;
        }

        return true;
    }

    public List<DockGroup> Left { get; set; } = [];

    public List<DockGroup> Center { get; set; } = [];

    public List<DockGroup> Right { get; set; } = [];

    public double LeftWidth { get; set; } = 252;

    public double RightWidth { get; set; } = 262;

    public bool HideLeft { get; set; }

    public bool HideRight { get; set; }

    public Dictionary<string, FloatBounds> Floating { get; set; } = [];

    [JsonIgnore]
    public IEnumerable<List<DockGroup>> Zones => [Left, Center, Right];

    public bool Contains(string id) =>
        Floating.ContainsKey(id) || Zones.Any(zone => zone.Any(group => group.Tabs.Contains(id)));

    /// <summary>Keep a single reachable Story, including in layouts saved before it could float.</summary>
    internal void EnsureStory()
    {
        var homes = Zones.SelectMany(zone => zone).Where(group => group.Tabs.Contains("story")).ToList();
        if (homes.Count == 0 && Floating.TryGetValue("story", out var bounds) &&
            bounds is { Width: > 0 and <= 16384, Height: > 0 and <= 16384 })
        {
            // A temporary pop-up disappears when closed. Story must always dock again.
            bounds.PopUp = false;
            if (Closed.TryGetValue("story", out var place) && (place is not { With: not null, Share: > 0.01 and < 100 }
                || place.Height is <= 0 or > 16384))
            {
                Closed.Remove("story");
            }

            return;
        }

        Floating.Remove("story");
        Closed.Remove("story");
        if (homes.Count != 1 || homes[0].Tabs.Count(id => id == "story") != 1)
        {
            Remove("story");
            Center.Insert(0, DockGroup.Of("story"));
            return;
        }

        var home = homes[0];
        home.Shut = false;
        if (home.Height is < 40 or > 16384) home.Height = null;
        if (Left.Contains(home))
        {
            HideLeft = false;
            if (LeftWidth is < 150 or > 16384) LeftWidth = 252;
        }
        else if (Right.Contains(home))
        {
            HideRight = false;
            if (RightWidth is < 150 or > 16384) RightWidth = 262;
        }
    }

    /// <summary>Takes a panel out of every group, dropping groups it leaves empty.</summary>
    public void Remove(string id)
    {
        Floating.Remove(id);
        foreach (var zone in Zones)
        {
            foreach (var group in zone)
            {
                var index = group.Tabs.IndexOf(id);
                if (index < 0)
                {
                    continue;
                }

                group.Tabs.RemoveAll(tab => tab == id);
                if (group.Active == id)
                {
                    group.Active = group.Tabs.Count == 0 ? string.Empty : group.Tabs[Math.Min(index, group.Tabs.Count - 1)];
                }
            }

            DropEmpty(zone);
        }
    }

    /// <summary>Takes out groups with nothing in them. If one led a shared row, the next takes over its place and height.</summary>
    internal static void DropEmpty(List<DockGroup> zone)
    {
        for (var i = zone.Count - 1; i >= 0; i--)
        {
            if (zone[i]?.Tabs is { Count: > 0 })
            {
                continue;
            }

            if (zone[i] is { Below: false } head && i + 1 < zone.Count && zone[i + 1].Below)
            {
                var promoted = zone[i + 1];
                promoted.Below = false;
                promoted.Beside = head.Beside;
                promoted.Share = head.Share;
                promoted.Height = head.Height;
            }
            else if (zone[i] is { StartsRow: true } first && i + 1 < zone.Count && zone[i + 1].Beside)
            {
                zone[i + 1].Beside = false;
                zone[i + 1].Height = first.Height;
            }

            zone.RemoveAt(i);
        }

        if (zone.Count > 0)
        {
            zone[0].Beside = false;
            zone[0].Below = false;
        }
    }

    public static DockLayout Preset(string name) => name switch
    {
        "twodocks" => new DockLayout
        {
            LeftWidth = 226,
            RightWidth = 236,
            Left =
            [
                DockGroup.Of("mind"), DockGroup.Of("stance"), DockGroup.Of("enc"), DockGroup.Of("chips"),
                DockGroup.Of("hands"), DockGroup.Of("body"), DockGroup.Sized(209, "effects", "buffs"),
                DockGroup.Of("cool"), DockGroup.Of("xp"), DockGroup.Of("bounty", "loot"), DockGroup.Of("map", "room")
            ],
            Center = [DockGroup.Of("story", "speech", "familiar")],
            Right =
            [
                DockGroup.Sized(320, "board"), DockGroup.Of("actions"),
                DockGroup.Of("thoughts", "arrivals", "deaths"), DockGroup.Of("notes", "log")
            ]
        },
        "rightdock" => new DockLayout
        {
            Center = [DockGroup.Sized(190, "thoughts", "speech", "arrivals", "deaths"), DockGroup.Of("story", "familiar")],
            Right =
            [
                DockGroup.Of("mind"), DockGroup.Of("stance"), DockGroup.Of("enc"), DockGroup.Of("chips"),
                DockGroup.Of("hands"), DockGroup.Sized(260, "board"), DockGroup.Of("actions"),
                DockGroup.Sized(209, "effects", "buffs"), DockGroup.Of("cool"),
                DockGroup.Of("body", "xp", "bounty", "loot"), DockGroup.Of("map", "room", "log")
            ]
        },
        _ => new DockLayout
        {
            Left =
            [
                DockGroup.Of("mind"), DockGroup.Of("stance"), DockGroup.Of("enc"), DockGroup.Of("chips"),
                DockGroup.Of("hands"), DockGroup.Of("body"), DockGroup.Sized(209, "effects", "buffs"),
                DockGroup.Of("cool"), DockGroup.Of("board"), DockGroup.Of("actions"),
                DockGroup.Sized(190, "map", "room", "loot", "xp")
            ],
            Center = [DockGroup.Of("story", "thoughts", "speech", "bounty", "arrivals", "deaths", "log")]
        }
    };
}

public sealed class HotButton
{
    public string Name { get; set; } = string.Empty;

    /// <summary>What it sends, or for Script Control the script's name and any parameters after it.</summary>
    public string Command { get; set; } = string.Empty;

    /// <summary>Script Control: starts the script, or stops it if it is running.</summary>
    public bool IsScript { get; set; }

    /// <summary>What to call it where only one name fits.</summary>
    [JsonIgnore]
    public string Label => Name.Length > 0 ? Name : Command;

    /// <summary>The key that presses it, by the names key bindings use. Null for none.</summary>
    public string? KeyName { get; set; }

    public string? KeyHeld { get; set; }

    [JsonIgnore]
    public Key Key => Enum.TryParse<Key>(KeyName, ignoreCase: true, out var key) ? key : Key.None;

    [JsonIgnore]
    public KeyModifiers Modifiers => Enum.TryParse<KeyModifiers>(KeyHeld, ignoreCase: true, out var modifiers) ? modifiers : KeyModifiers.None;

    [JsonIgnore]
    public bool HasKey => Key != Key.None;

    [JsonIgnore]
    public string KeyText => HasKey ? HotkeyFormatter.Format(Key, Modifiers) : string.Empty;

    /// <summary>For the corner of a small button: "C+F5" for Ctrl + F5.</summary>
    [JsonIgnore]
    public string ShortKey => KeyText.Replace("Ctrl + ", "C+").Replace("Alt + ", "A+").Replace("Shift + ", "S+").Replace("Numpad ", "Num ");

    public void SetKey(Key key, KeyModifiers modifiers)
    {
        KeyName = key == Key.None ? null : key.ToString();
        KeyHeld = key == Key.None ? null : modifiers.ToString();
    }
}

/// <summary>How a bar of buttons looks. The buttons themselves are kept beside it.</summary>
public sealed class HotBar
{
    public static readonly int[] Counts = [5, 10, 15, 20];

    /// <summary>Squares from left to right instead of rows of wide buttons.</summary>
    public bool Squares { get; set; }

    public int Count { get; set; } = 10;

    /// <summary>How wide and high a square is.</summary>
    public int Side { get; set; } = 56;

    public bool ShowKeys { get; set; } = true;

    [JsonIgnore]
    public List<HotButton> Buttons { get; private set; } = [];

    /// <summary>Those past the count are kept, for when it goes up again.</summary>
    [JsonIgnore]
    public IEnumerable<HotButton> Shown => Buttons.Take(Count);

    /// <summary>Gives it its buttons, with empty ones where some are missing.</summary>
    internal void Hold(List<HotButton> buttons)
    {
        Count = Counts.Contains(Count) ? Count : 10;
        Side = Math.Clamp(Side, 36, 96);
        buttons.RemoveAll(button => button is null);
        while (buttons.Count < Counts[^1])
        {
            buttons.Add(new HotButton());
        }

        foreach (var button in buttons)
        {
            button.Name ??= string.Empty;
            button.Command ??= string.Empty;
        }

        Buttons = buttons;
    }
}

/// <summary>Something you added to a right-click menu. Menu is players, creatures, items or all.</summary>
public sealed record ScriptMenuItem(string Menu, string Text, string Script);

/// <summary>Everything about the HUD that is remembered for one character.</summary>
public sealed class HudSettings
{
    public const string StowLeft = "stow left";
    public const string StowRight = "stow right";
    public const string ReadyLeft = "ready shield";
    public const string ReadyRight = "ready weapon";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public DockLayout Layout { get; set; } = DockLayout.Preset("leftdock");

    /// <summary>Which shared snapshot this character started from. Layout is always their own working copy.</summary>
    public string? LayoutName { get; set; }

    public string Figure { get; set; } = "male";

    /// <summary>What the game says this character is, male or female. Empty until it has been asked.</summary>
    public string Sex { get; set; } = string.Empty;

    /// <summary>Your picture in the Battlefield panel, as "class/variant". Empty until you pick one.</summary>
    public string Look { get; set; } = string.Empty;

    /// <summary>Double-clicking a room on the map walks there.</summary>
    public bool MapTravel { get; set; } = true;

    /// <summary>Leaves familiars, spirits, pets and shopkeepers out of the Battlefield panel.</summary>
    public bool HideFriendlies { get; set; } = true;

    /// <summary>Leaves spirits, familiars and other harmless things out of the Room panel.</summary>
    public bool HideSpirits { get; set; }

    /// <summary>Leaves dead creatures out of the Battlefield panel and shows how many there are instead.</summary>
    public bool HideDead { get; set; }

    /// <summary>Also shows a compass in the top left of the Battlefield.</summary>
    public bool ShowBattleCompass { get; set; }

    /// <summary>Share clicks in Battlefield and Room with linked characters shown in Group.</summary>
    public bool GroupTargeting { get; set; }

    /// <summary>Who the Group panel shows: empty for everyone, * for your in-game group, or a saved group's name.</summary>
    public string GroupFilter { get; set; } = string.Empty;

    /// <summary>The Group panel shows this character too, at the top.</summary>
    public bool ShowMe { get; set; }

    public GroupLayout GroupLayout { get; set; }

    /// <summary>Leaves the bounty circles out of the Group panel.</summary>
    public bool HideBounties { get; set; }

    /// <summary>Characters whose story is left out of the Unified Story panel.</summary>
    public HashSet<string> UnifiedWithout { get; set; } = [];

    /// <summary>Leaves the descriptions of rooms out of the Unified Story panel.</summary>
    public bool UnifiedHidesRooms { get; set; }

    /// <summary>Shuts the list of quests you could take, in the Quests panel.</summary>
    public bool HideOfferedQuests { get; set; }

    /// <summary>Where a panel opens that has no place to go back to: "" for the usual one, "largest" or "popup".</summary>
    public string NewPanels { get; set; } = string.Empty;

    /// <summary>Panels from scripts open over the game instead of in a dock.</summary>
    public bool PopUpPanels { get; set; }

    /// <summary>Puts the windows that Lich scripts open into panels.</summary>
    public bool WrapWindows { get; set; } = true;

    /// <summary>Windows of Lich scripts that were let go: they stay windows.</summary>
    public HashSet<string> LooseWindows { get; set; } = [];

    public const int SmallestUiScale = 75;
    public const int LargestUiScale = 150;
    public const int UiScaleStep = 5;

    /// <summary>Percent of the usual game interface size, on top of the screen's own scaling.</summary>
    [JsonConverter(typeof(ScaleConverter))]
    public int UiScale
    {
        get;
        set => field = (Math.Clamp(value, SmallestUiScale, LargestUiScale) + UiScaleStep / 2) / UiScaleStep * UiScaleStep;
    } = 100;

    // A bad percentage must not make the rest of the character file unreadable.
    private sealed class ScaleConverter : JsonConverter<int>
    {
        public override int Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var percent))
            {
                return percent;
            }

            reader.Skip();
            return 100;
        }

        public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
    }

    /// <summary>Game text at the size chosen in Game settings.</summary>
    public const double UsualTextSize = 14;

    /// <summary>Above or below the usual size makes all of this character's game text that much bigger or smaller.</summary>
    public double StorySize { get; set; } = UsualTextSize;

    /// <summary>Panels that put the local time in front of new messages.</summary>
    public HashSet<string> TimestampedPanels { get; set; } = UsualTimestamps();

    private static HashSet<string> UsualTimestamps() => ["arrivals", "deaths"];

    internal static bool CanTimestamp(string panel) => panel is "thoughts" or "arrivals" or "deaths";

    /// <summary>Text panels that show an arrow back to the newest line while you are scrolled up.</summary>
    public HashSet<string> NewestArrows { get; set; } = UsualArrows();

    /// <summary>The Unified Story has had its arrow turned on. Layouts from before there was one do not list it, and turning it off has to last.</summary>
    public bool KnowsUnifiedArrow { get; set; }

    private static HashSet<string> UsualArrows() => ["story", "unified", "deaths", "thoughts", "speech"];

    /// <summary>What clicking the left hand in the Hands panel sends while it holds something.</summary>
    public string LeftHandCommand { get; set; } = StowLeft;

    public string RightHandCommand { get; set; } = StowRight;

    /// <summary>The same for an empty hand. Null in a file from before there were two.</summary>
    public string? LeftEquipCommand { get; set; }

    public string? RightEquipCommand { get; set; }

    /// <summary>Rows left out of the Hands panel: "spell", "reserve1", "reserve2" and so on.</summary>
    public HashSet<string> HiddenHandRows { get; set; } = [];

    /// <summary>Percent of experience going to Ascension, as last shown by ASCENSION EXP. Null until then.</summary>
    public int? AscensionRate { get; set; }

    /// <summary>Releases counted for this character's next Voln step.</summary>
    public VolnPace Voln { get; set; } = new();

    /// <summary>The rooms of this character's shop.</summary>
    public List<ShopRoom> ShopRooms { get; set; } = [];

    /// <summary>Containers left out of the inventory window, by name.</summary>
    public HashSet<string> IgnoredBags { get; set; } = [];

    /// <summary>What you added to the right-click menus. Each starts a C# script.</summary>
    public List<ScriptMenuItem> MenuItems { get; set; } = [];

    /// <summary>The spells this character knows. The game lists them only at login, and a window may join later.</summary>
    public List<int> KnownSpells { get; set; } = [];

    public string Notes { get; set; } = string.Empty;

    public List<HotButton> Buttons { get; set; } =
    [
        new() { Name = "Attack", Command = "attack" },
        new() { Name = "Random target", Command = "target random" },
        new() { Name = "Ambush", Command = "ambush" },
        new() { Name = "Search", Command = "search" },
        new() { Name = "Skin", Command = "skin" },
        new() { Name = "Loot", Command = "loot room" }
    ];

    /// <summary>How the first bar, with the buttons above, looks.</summary>
    public HotBar Bar { get; set; } = new();

    public HotBar SecondBar { get; set; } = new() { Squares = true };

    public List<HotButton> SecondButtons { get; set; } = [];

    internal static string PathFor(string? character)
    {
        var name = string.IsNullOrWhiteSpace(character) ? "_default" : character.Trim().ToLowerInvariant();
        name = string.Concat(name.Where(ch => !Path.GetInvalidFileNameChars().Contains(ch)));
        return Path.Combine(AppPaths.Root, "hud", name + ".json");
    }

    /// <summary>Loads a character's HUD, falling back to the shared default for a new character.</summary>
    public static HudSettings Load(string? character)
    {
        foreach (var path in new[] { PathFor(character), PathFor(null) }.Distinct())
        {
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                if (JsonSerializer.Deserialize<HudSettings>(File.ReadAllText(path), Options) is { } loaded)
                {
                    return loaded.Repair();
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                // Keep the unreadable file so nothing the user made is lost.
                try
                {
                    File.Copy(path, path + ".bad", overwrite: true);
                }
                catch (IOException)
                {
                }
            }
        }

        return new HudSettings().Repair();
    }

    public void Save(string? character)
    {
        var path = PathFor(character);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Environment.ProcessId + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Fills in whatever a file from an older version, or an imported one, does not have.</summary>
    internal HudSettings Repair()
    {
        Buttons ??= [];
        SecondButtons ??= [];
        Voln ??= new VolnPace();
        ShopRooms ??= [];
        IgnoredBags ??= [];
        (MenuItems ??= []).RemoveAll(item => item is not { Menu.Length: > 0, Text.Length: > 0, Script.Length: > 0 });
        (Bar ??= new HotBar()).Hold(Buttons);
        (SecondBar ??= new HotBar { Squares = true }).Hold(SecondButtons);

        LeftHandCommand = string.IsNullOrWhiteSpace(LeftHandCommand) ? StowLeft : LeftHandCommand;
        RightHandCommand = string.IsNullOrWhiteSpace(RightHandCommand) ? StowRight : RightHandCommand;

        // A command of their own used to be sent for an empty hand too, and may be a script that does both.
        LeftEquipCommand = !string.IsNullOrWhiteSpace(LeftEquipCommand) ? LeftEquipCommand : LeftHandCommand == StowLeft ? ReadyLeft : LeftHandCommand;
        RightEquipCommand = !string.IsNullOrWhiteSpace(RightEquipCommand) ? RightEquipCommand : RightHandCommand == StowRight ? ReadyRight : RightHandCommand;

        HiddenHandRows ??= [];
        LooseWindows ??= [];
        NewPanels ??= string.Empty;
        UnifiedWithout ??= [];
        TimestampedPanels ??= UsualTimestamps();
        TimestampedPanels.RemoveWhere(panel => !CanTimestamp(panel));
        NewestArrows ??= UsualArrows();
        if (!KnowsUnifiedArrow)
        {
            NewestArrows.Add("unified");
            KnowsUnifiedArrow = true;
        }

        KnownSpells ??= [];
        Figure ??= "male";
        Look ??= string.Empty;
        GroupFilter ??= string.Empty;
        Notes ??= string.Empty;
        Layout ??= DockLayout.Preset("leftdock");
        Layout.Left ??= [];
        Layout.Center ??= [];
        Layout.Right ??= [];
        Layout.Floating ??= [];
        Layout.Closed ??= [];
        foreach (var place in Layout.Closed.Values.Where(place => place is not null))
        {
            place.With ??= [];
            if (place.StackShare is <= 0 or > 16384) place.StackShare = null;
        }

        foreach (var gone in Layout.Floating.Where(panel => panel.Value is null).Select(panel => panel.Key).ToList())
        {
            Layout.Floating.Remove(gone);
        }

        foreach (var zone in Layout.Zones)
        {
            foreach (var group in zone)
            {
                group?.Tabs?.RemoveAll(string.IsNullOrWhiteSpace);
            }

            DockLayout.DropEmpty(zone);
            foreach (var group in zone)
            {
                group.Share = group.Share is > 0.01 and < 100 ? group.Share : 1;
                if (group.Below) group.Beside = false;
                if (group.StackShare is <= 0 or > 16384) group.StackShare = null;
            }

            foreach (var group in zone.Where(group => !group.Tabs.Contains(group.Active)))
            {
                group.Active = group.Tabs[0];
            }
        }

        // Society tasks are part of the Quests panel now, which keeps the bounty panel's id.
        if (Layout.Contains("society"))
        {
            var alone = !Layout.Contains("bounty");
            if (alone)
            {
                foreach (var group in Layout.Zones.SelectMany(zone => zone).Where(group => group.Tabs.Contains("society")))
                {
                    group.Tabs[group.Tabs.IndexOf("society")] = "bounty";
                    group.Active = group.Active == "society" ? "bounty" : group.Active;
                }

                if (Layout.Floating.Remove("society", out var bounds))
                {
                    Layout.Floating["bounty"] = bounds;
                }
            }

            Layout.Remove("society");
        }

        Layout.EnsureStory();

        StorySize = Math.Clamp(StorySize, 11, 20);
        return this;
    }
}

/// <summary>A room of your shop. Id is the game's own number for it; Spots are the names of the furniture you sell from.</summary>
public sealed class ShopRoom
{
    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public List<string> Spots { get; set; } = [];

    /// <summary>The ways to the shop's other rooms: the game's word for the direction, and the room's id.</summary>
    public Dictionary<string, string> Exits { get; set; } = [];

    /// <summary>The one with the way out of the shop.</summary>
    public bool Main { get; set; }
}
