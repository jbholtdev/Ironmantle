using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Avalonia.Input;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>A row of the export and import lists, and the kinds of entry it holds.</summary>
internal sealed record SettingsGroup(string Name, string About, params string[] Kinds);

/// <summary>Reads every setting out of its own file for an export, and puts imported ones back.</summary>
internal static partial class SettingsParts
{
    private const string NewCharacters = "New characters";

    public static readonly SettingsGroup[] Groups =
    [
        new("Hotkeys", "Global and each character's", "key"),
        new("Highlights", "Colored text, names and sounds", "highlight"),
        new("Aliases", "Short commands", "alias"),
        new("Layout", "Panels, sizes and display choices", "layout"),
        new("Buttons", "Action buttons, their keys and hand clicks", "buttons"),
        new("Notes", "What is in each Notes panel", "notes"),
        new("Scripts", ".name scripts and their variables", "script", "variable"),
        new("Web panels", "Pages shown in panels", "web"),
        new("Game", "Themes, colors, fonts, alerts, logging, backups, map favorites, Group Assist", "game"),
        new("Quick play", "Has account names, no passwords", "quick", "group")
    ];

    /// <summary>Kinds that can be given to another character than the one they were saved from.</summary>
    public static readonly HashSet<string> PerCharacter = ["key", "highlight", "alias", "layout", "buttons", "notes"];

    // What is remembered for a character, by the row it is exported in. The game is asked for the rest again.
    internal static readonly Dictionary<string, string[]> HudParts = new()
    {
        ["layout"] =
        [
            nameof(HudSettings.Layout), nameof(HudSettings.Figure), nameof(HudSettings.Look), nameof(HudSettings.MapTravel), nameof(HudSettings.HideFriendlies),
            nameof(HudSettings.HideSpirits), nameof(HudSettings.HideDead), nameof(HudSettings.ShowBattleCompass),
            nameof(HudSettings.GroupTargeting), nameof(HudSettings.GroupFilter), nameof(HudSettings.ShowMe), nameof(HudSettings.GroupLayout), nameof(HudSettings.HideBounties), nameof(HudSettings.HideOfferedQuests), nameof(HudSettings.PopUpPanels), nameof(HudSettings.NewPanels),
            nameof(HudSettings.WrapWindows), nameof(HudSettings.LooseWindows), nameof(HudSettings.StorySize), nameof(HudSettings.TimestampedPanels),
            nameof(HudSettings.NewestArrows), nameof(HudSettings.KnowsUnifiedArrow), nameof(HudSettings.HiddenHandRows), nameof(HudSettings.UnifiedWithout), nameof(HudSettings.UnifiedHidesRooms)
        ],
        ["buttons"] = [nameof(HudSettings.Buttons), nameof(HudSettings.Bar), nameof(HudSettings.SecondButtons), nameof(HudSettings.SecondBar), nameof(HudSettings.LeftHandCommand), nameof(HudSettings.RightHandCommand), nameof(HudSettings.LeftEquipCommand), nameof(HudSettings.RightEquipCommand)],
        ["notes"] = [nameof(HudSettings.Notes)]
    };

    // ---- reading --------------------------------------------------------------------------

    /// <summary>Everything there is to export. Files that could not be read are named in the problems.</summary>
    public static List<SettingsEntry> Gather(string? lichScripts, List<string> problems)
    {
        var all = new List<SettingsEntry>();
        void Add(string kind, string? character, string name, object data) => all.Add(new SettingsEntry(kind, character, name, JsonSerializer.SerializeToElement(data)));
        void Try(string what, Action read)
        {
            try
            {
                read();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                problems.Add(what);
            }
        }

        foreach (var (character, path) in Files("Profiles", "hotkeys.", "global"))
        {
            Try(Path.GetFileName(path), () =>
            {
                foreach (var key in KeyFile.Read(path))
                {
                    Add("key", character, key.GestureDisplay, KeyFile.Saved(key));
                }
            });
        }

        foreach (var (character, path) in Files("highlights", string.Empty, "_all"))
        {
            Try("highlights " + Path.GetFileName(path), () =>
            {
                foreach (var rule in HighlightStore.Load(character))
                {
                    Add("highlight", character, rule.Text, rule);
                }
            });
        }

        foreach (var (character, path) in Files("aliases", string.Empty, "_all"))
        {
            Try("aliases " + Path.GetFileName(path), () =>
            {
                foreach (var alias in Aliases.Load(character))
                {
                    Add("alias", character, alias.Trigger, alias);
                }
            });
        }

        foreach (var (character, path) in Files("hud", string.Empty, "_default"))
        {
            Try("layout " + Path.GetFileName(path), () =>
            {
                var hud = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new JsonException();
                foreach (var (kind, names) in HudParts)
                {
                    var part = new JsonObject(names.Where(hud.ContainsKey).Select(name => KeyValuePair.Create(name, hud[name]?.DeepClone())));
                    if (part.Count > 0 && (kind != "notes" || !string.IsNullOrWhiteSpace((string?)part[nameof(HudSettings.Notes)])))
                    {
                        Add(kind, character, kind, part);
                    }
                }
            });
        }

        foreach (var script in TypedScripts.List())
        {
            Try("." + script.Name, () => Add("script", null, script.Name, File.ReadAllText(script.Path)));
        }

        foreach (var (name, value) in TypedScripts.LoadVariables())
        {
            Add("variable", null, name, value);
        }

        foreach (var panel in WebPanel.Load())
        {
            Add("web", null, panel.Title, panel);
        }

        GameColors.Load();
        Add("game", null, "Text colors", GameColors.All.ToDictionary(color => color.Id, GameColors.Hex));
        Add("game", null, "Themes", Themes.Now());
        GameFonts.Load();
        Add("game", null, "Fonts", GameFonts.All.ToDictionary(font => font.Id, font => font.Choice));
        Add("game", null, "Alerts", AlertSettings.Load());
        var logs = LogSettings.Load();
        logs.Folder = null;
        Add("game", null, "Logging", logs);
        var backups = BackupSettings.Load();
        backups.Folder = null;
        Add("game", null, "Backups", backups);
        Add("game", null, "Group Assist", AssistSettings.Load());
        if (MapFavorites.Load() is { Count: > 0 } favorites)
        {
            Add("game", null, "Map favorites", favorites);
        }

        StoryLinks.Check();
        Add("game", null, "Clickable links", StoryLinks.On);
        StoryHistory.Check();
        Add("game", null, "Story lines", StoryHistory.Lines);
        Add("game", null, "Highlight sounds", !Sounds.Muted);

        foreach (var quick in LoginSettings.Load().Quick)
        {
            Add("quick", quick.CharacterName, quick.CharacterName, quick);
        }

        Try("saved groups", () =>
        {
            foreach (var (name, members) in SavedGroups.Load(lichScripts))
            {
                Add("group", null, name, members);
            }
        });
        return all;
    }

    /// <summary>The files of one folder with the character each is for; the shared one first, with none.</summary>
    private static List<(string? Character, string Path)> Files(string folder, string start, string shared)
    {
        folder = Path.Combine(AppPaths.Root, folder);
        return !Directory.Exists(folder)
            ? []
            : Directory.EnumerateFiles(folder, start + "*.json")
                .Select(path => (Name: Path.GetFileNameWithoutExtension(path)[start.Length..], Path: path))
                .Where(file => file.Name == shared || IsCharacter(file.Name))
                .Select(file => (Character: file.Name == shared ? null : Capital(file.Name), file.Path))
                .OrderBy(file => file.Character, StringComparer.OrdinalIgnoreCase)
                .ToList();
    }

    /// <summary>A character's name ends up in file names, so nothing else gets through.</summary>
    private static bool IsCharacter(string name) => CharacterName().IsMatch(name) && !name.Equals("global", StringComparison.OrdinalIgnoreCase);

    public static string Capital(string name) => char.ToUpper(name[0], CultureInfo.InvariantCulture) + name[1..];

    // ---- showing --------------------------------------------------------------------------

    /// <summary>The entry as the list shows it. One that is damaged can be seen but not ticked.</summary>
    public static ImportItemViewModel Item(SettingsEntry entry)
    {
        object? data = null;
        try
        {
            data = Open(entry);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException or ArgumentException or NullReferenceException)
        {
            // Said below.
        }

        var who = entry.Character ?? (entry.Kind == "key" ? "Global" : entry.Kind is "layout" or "buttons" or "notes" ? NewCharacters : "Everyone");
        var (title, details) = data switch
        {
            HotkeyBindingViewModel key => (entry.Name, $"{who}: {key.ActionText.ReplaceLineEndings(" ")}"),
            HighlightRule rule => (rule.Text, $"{who}: {HighlightRowViewModel.Describe(rule)}".TrimEnd(' ', ':')),
            Alias alias => (alias.Trigger, $"{who}: {alias.Commands.ReplaceLineEndings("  |  ")}"),
            HudSettings hud => (who, entry.Kind switch
            {
                "buttons" => string.Join(", ", hud.Buttons.Concat(hud.SecondButtons).Where(button => button is { IsScript: true, Command.Length: > 0 } or { Name.Length: > 0 }).Select(button => button.Label)),
                "notes" => hud.Notes.ReplaceLineEndings(" ").Trim(),
                _ => $"{hud.Layout.Zones.Sum(zone => zone.Sum(group => group.Tabs.Count)) + hud.Layout.Floating.Count} panels"
            }),
            WebPanel panel => (panel.Title, panel.Address),
            QuickLogin quick => (quick.CharacterName, $"account {quick.AccountName}, {quick.Detail}"),
            List<string> members => ($"Group {entry.Name}", string.Join(", ", members)),
            string text when entry.Kind == "variable" => ("%" + entry.Name, text),
            string text => ("." + entry.Name, $"{text.Count(ch => ch == '\n')} lines"),
            Dictionary<string, FontChoice> fonts => (entry.Name, GameFonts.Describe(fonts)),
            bool on => (entry.Name, on ? "on" : "off"),
            _ => (entry.Name, string.Empty)
        };

        return new ImportItemViewModel(title, details, entry, data is null ? "damaged" : null)
        {
            Foreground = data is HighlightRule colored ? HighlightEngine.Brush(colored.Color) ?? HudTheme.Ink : HudTheme.Ink,
            Background = data is HighlightRule backed ? HighlightEngine.Brush(backed.Background) ?? HudTheme.Clear : HudTheme.Clear
        };
    }

    /// <summary>What an entry holds, or null if it makes no sense. The file may come from anybody, so nothing in it is trusted.</summary>
    private static object? Open(SettingsEntry entry)
    {
        if (entry.Character is not null && !IsCharacter(entry.Character))
        {
            return null;
        }

        var data = entry.Data;
        switch (entry.Kind)
        {
            case "key":
                return data.Deserialize<PersistedHotkeyBinding>() is { ActionText: not null } key ? KeyFile.Open(key) : null;
            case "highlight":
                // Playing a sound off another computer's share would sign in there.
                return data.Deserialize<HighlightRule>() is { Text.Length: > 0 } rule ? rule with { Sound = IsLocal(rule.Sound) ? rule.Sound : null } : null;
            case "alias":
                return data.Deserialize<Alias>() is { Trigger: not null, Commands: not null } alias ? Aliases.Clean(alias.Trigger, alias.Commands) : null;
            case "layout" or "buttons" or "notes":
                return Merge(new HudSettings(), entry);
            case "script":
                return entry.Name.Length > 0 && entry.Name == AppPaths.SafeName(entry.Name) ? data.GetString() : null;
            case "variable":
                return entry.Name.Length > 0 ? data.GetString() : null;
            case "web":
                return data.Deserialize<WebPanel>() is { IsWhole: true } panel ? panel : null;
            case "game" when entry.Name == "Text colors":
                return data.Deserialize<Dictionary<string, string>>();
            case "game" when entry.Name == "Themes":
                return data.Deserialize<Themes.Saved>();
            case "game" when entry.Name == "Fonts":
                return data.Deserialize<Dictionary<string, FontChoice>>();
            case "game" when entry.Name == "Alerts":
                return data.Deserialize<AlertSettings>();
            case "game" when entry.Name == "Logging":
                return data.Deserialize<LogSettings>()?.Repair();
            case "game" when entry.Name == "Group Assist":
                return data.Deserialize<AssistSettings>()?.Repair();
            case "game" when entry.Name == "Map favorites":
                return MapFavorites.Clean(data.Deserialize<List<MapFavorite?>>());
            case "game" when entry.Name == "Backups":
                return data.Deserialize<BackupSettings>()?.Repair();
            case "game" when entry.Name is "Clickable links" or "Highlight sounds":
                return data.GetBoolean();
            case "game" when entry.Name == "Story lines":
                return StoryHistory.Fit(data.GetInt32());
            case "quick":
                return data.Deserialize<QuickLogin>() is { AccountName.Length: > 0, CharacterName.Length: > 0, GameCode.Length: > 0 } quick ? quick : null;
            case "group":
                return entry.Name.Length > 0 && data.Deserialize<List<string>>() is { Count: > 0 } members && members.TrueForAll(member => member is not null) ? members : null;
            default:
                return null;
        }
    }

    private static bool IsLocal(string? path) => path is null || (Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith("//", StringComparison.Ordinal));

    /// <summary>A character's settings with one exported part laid over them. Null if the part has nothing for it.</summary>
    private static HudSettings? Merge(HudSettings into, SettingsEntry entry)
    {
        if (JsonNode.Parse(entry.Data.GetRawText()) is not JsonObject part || JsonSerializer.SerializeToNode(into) is not JsonObject whole)
        {
            return null;
        }

        var found = false;
        foreach (var name in HudParts[entry.Kind].Where(name => part[name] is not null))
        {
            whole[name] = part[name]!.DeepClone();
            if (name == nameof(HudSettings.Layout))
            {
                // A settings transfer replaces the working arrangement independently of the local library.
                whole.Remove(nameof(HudSettings.LayoutName));
            }

            found = true;
        }

        return found ? whole.Deserialize<HudSettings>()?.Repair() : null;
    }

    // ---- writing --------------------------------------------------------------------------

    /// <summary>
    /// Puts entries in their files. What is already there stays unless an entry replaces it. A target gives everything
    /// that belongs to a character to that one instead.
    /// </summary>
    public static void Apply(IEnumerable<SettingsEntry> entries, string? target, string? lichScripts)
    {
        var opened = entries.Select(entry => (Entry: entry, Data: Open(entry))).Where(pair => pair.Data is not null).ToList();
        IEnumerable<IGrouping<string?, T>> For<T>(string kind) => opened
            .Where(pair => pair.Entry.Kind == kind)
            .GroupBy(pair => pair.Entry.Character is null ? null : target ?? Capital(pair.Entry.Character), pair => (T)pair.Data!, StringComparer.OrdinalIgnoreCase);

        foreach (var set in For<HotkeyBindingViewModel>("key"))
        {
            KeyFile.Change(KeyFile.PathFor(set.Key), bindings =>
            {
                foreach (var key in set)
                {
                    bindings.RemoveAll(old => old.Matches(key.Key, key.Modifiers));
                    bindings.Add(key);
                }
            });
        }

        foreach (var set in For<HighlightRule>("highlight"))
        {
            HighlightStore.Change(set.Key, rules =>
            {
                foreach (var rule in set)
                {
                    HighlightStore.Put(rules, rule);
                }
            });
        }

        foreach (var set in For<Alias>("alias"))
        {
            Aliases.Put(set.Key, set);
        }

        foreach (var set in opened.Where(pair => pair.Data is HudSettings).GroupBy(pair => pair.Entry.Character is null ? null : target ?? Capital(pair.Entry.Character), StringComparer.OrdinalIgnoreCase))
        {
            var hud = HudSettings.Load(set.Key);
            foreach (var (entry, _) in set)
            {
                hud = Merge(hud, entry) ?? hud;
            }

            hud.Save(set.Key);
        }

        var variables = opened.Where(pair => pair.Entry.Kind == "variable").ToList();
        foreach (var (entry, data) in opened.Where(pair => pair.Entry.Kind == "script"))
        {
            if (TypedScripts.Find(entry.Name) is { } existing)
            {
                if (File.ReadAllText(existing) == (string)data!)
                {
                    continue;
                }

                LichScripts.BackUp(existing);
            }

            AppPaths.WriteWhole(TypedScripts.PathFor(entry.Name), (string)data!);
        }

        if (variables.Count > 0)
        {
            var saved = TypedScripts.LoadVariables();
            variables.ForEach(pair => saved[pair.Entry.Name] = (string)pair.Data!);
            TypedScripts.SaveVariables(saved);
        }

        var pages = opened.Select(pair => pair.Data).OfType<WebPanel>().ToList();
        if (pages.Count > 0)
        {
            var panels = WebPanel.Load();
            foreach (var page in pages)
            {
                var at = panels.FindIndex(panel => panel.Id == page.Id);
                if (at >= 0)
                {
                    panels[at] = page;
                }
                else
                {
                    panels.Add(page);
                }
            }

            WebPanel.Save(panels);
        }

        foreach (var (entry, data) in opened.Where(pair => pair.Entry.Kind == "game"))
        {
            switch (data)
            {
                case Dictionary<string, string> colors:
                    GameColors.Use(colors);
                    GameColors.Save();
                    break;
                case Themes.Saved themes:
                    Themes.Bring(themes);
                    break;
                case Dictionary<string, FontChoice> fonts:
                    GameFonts.Use(fonts);
                    GameFonts.Save();
                    break;
                case LogSettings logs:
                    (logs.Folder, logs.Troubleshooting, logs.Unified) = LogSettings.Load() is var mine ? (mine.Folder, mine.Troubleshooting, mine.Unified) : default;
                    logs.Save();
                    break;
                case BackupSettings backups:
                    backups.Folder = BackupSettings.Load().Folder;
                    backups.Save();
                    break;
                case AssistSettings assist:
                    assist.Save();
                    break;
                case List<MapFavorite> favorites:
                    MapFavorites.Add(favorites);
                    break;
                case AlertSettings alerts:
                    alerts.Save();
                    break;
                case int lines when entry.Name == "Story lines":
                    StoryHistory.Set(lines);
                    break;
                case bool on when entry.Name == "Clickable links":
                    StoryLinks.Set(on);
                    break;
                case bool on:
                    Sounds.Muted = !on;
                    break;
            }
        }

        var logins = opened.Select(pair => pair.Data).OfType<QuickLogin>().ToList();
        if (logins.Count > 0)
        {
            LoginSettings.Change(settings =>
            {
                foreach (var login in logins)
                {
                    var at = settings.Quick.FindIndex(login.IsSameAs);
                    if (at >= 0)
                    {
                        settings.Quick[at] = login;
                    }
                    else
                    {
                        settings.Quick.Add(login);
                    }
                }
            });
        }

        var groups = opened.Where(pair => pair.Entry.Kind == "group").ToDictionary(pair => pair.Entry.Name.ToLowerInvariant(), pair => (List<string>)pair.Data!);
        if (groups.Count > 0)
        {
            SavedGroups.Put(lichScripts, groups);
        }
    }

    [GeneratedRegex(@"\A\p{L}[\p{L}' -]{0,39}\z")]
    private static partial Regex CharacterName();
}
