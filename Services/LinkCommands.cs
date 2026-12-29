using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Ironmantle.Services;

/// <summary>One line of a right-click menu. Group is the game's order; Path is the submenus it sits in.</summary>
public sealed record LinkMenuItem(string Text, string Command, int Group, IReadOnlyList<string> Path);

/// <summary>
/// What clicking a link does. The game names commands by a code (coord="2524,1864") that is looked up in
/// a list it sends to the front end. We keep our own copy, starting from Wrayth's if that is newer.
/// UI thread only.
/// </summary>
public static partial class LinkCommands
{
    /// <summary>The command list this copy is for; the game says which one it wants refreshed.</summary>
    public const string ListName = "GS4";

    private const string GameSite = "https://www.play.net";
    private const int LastGroup = 1000;

    // In these templates @ is the thing's noun, # its id, and % something else the game names, such as what you hold.
    private sealed record Entry(string Menu, string Command, string Category);

    private static readonly Dictionary<string, Entry> List = new()
    {
        // Enough for exits, spells and news until a full list is there.
        ["2524,1864"] = new("go @", "go @", "4"),
        ["2524,1865"] = new("prepare @", "prepare @", "0"),
        ["2524,1790"] = new("news @", "news @", "0")
    };

    private static bool _loaded;
    private static string _serial = "1";

    private static string OwnFile => Path.Combine(AppPaths.Root, "cmdlist1.xml");

    /// <summary>Which list we hold, so the game sends only what is newer.</summary>
    public static string Serial
    {
        get
        {
            Load();
            return _serial;
        }
    }

    /// <summary>The command for a link's code, or null if it is unknown or needs something typed in.</summary>
    public static string? ForCode(string code, string objectId, string noun) =>
        code.Length > 0 && Find(code) is { } entry ? Fill(entry.Command, objectId, noun, null) : null;

    /// <summary>A menu line for a code the game offered, or null if we cannot act on it.</summary>
    public static LinkMenuItem? ForMenu(string code, string objectId, string noun, string? other)
    {
        if (Find(code) is not { } entry || Fill(entry.Command, objectId, noun, other) is not { } command)
        {
            return null;
        }

        // "5_roleplay-swear" is group 5, submenu Roleplay, submenu Swear. Group 0 goes last.
        var parts = entry.Category.Trim().Split('_', 2);
        var group = int.TryParse(parts[0], out var number) && number > 0 ? number : LastGroup;
        var path = parts.Length < 2 ? [] : parts[1].Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Capital).ToList();
        var text = entry.Menu.Replace('#', '@').Replace("%", other ?? string.Empty, StringComparison.Ordinal).Replace("@", noun, StringComparison.Ordinal).Trim();
        return new LinkMenuItem(text, command, group, path);
    }

    /// <summary>The game never offers RECALL, so it goes after ANALYZE, which it offers for items.</summary>
    public static List<LinkMenuItem> WithRecall(List<LinkMenuItem> menu, string objectId, string noun)
    {
        var at = menu.FindIndex(item => item.Command == $"analyze #{objectId}");
        if (at >= 0 && !menu.Exists(item => item.Command.StartsWith("recall ", StringComparison.Ordinal)))
        {
            menu.Insert(at + 1, menu[at] with { Text = $"recall {noun}", Command = $"recall #{objectId}" });
        }

        return menu;
    }

    /// <summary>Takes in commands the game just sent, and keeps them for next time.</summary>
    public static void Add(IEnumerable<(string Code, string Menu, string Command, string Category)> commands)
    {
        Load();
        foreach (var (code, menu, command, category) in commands)
        {
            List[code] = new Entry(menu, command, category);
        }
    }

    public static void Save(string serial)
    {
        Load();
        _serial = serial;
        var text = new StringBuilder($"<cmdlist timestamp=\"{WebUtility.HtmlEncode(serial)}\" count=\"{List.Count}\">\n");
        foreach (var (code, entry) in List)
        {
            text.Append($"<cli coord=\"{WebUtility.HtmlEncode(code)}\" menu=\"{WebUtility.HtmlEncode(entry.Menu)}\" command=\"{WebUtility.HtmlEncode(entry.Command)}\" menu_cat=\"{WebUtility.HtmlEncode(entry.Category)}\"/>\n");
        }

        try
        {
            AppPaths.WriteWhole(OwnFile, text.Append("</cmdlist>\n").ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The game sends it again next time.
        }
    }

    /// <summary>The page the game asked to open (GOALS and the like). It sends only the part after play.net.</summary>
    public static string? GamePage(string source) =>
        source.StartsWith('/') && Uri.TryCreate(GameSite + source, UriKind.Absolute, out var page) && page.Host == new Uri(GameSite).Host
            ? page.AbsoluteUri
            : null;

    /// <summary>Web pages only: anything else a link might name could start a program.</summary>
    public static bool IsWebPage(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var page) && (page.Scheme == Uri.UriSchemeHttps || page.Scheme == Uri.UriSchemeHttp);

    private static Entry? Find(string code)
    {
        Load();
        return List.GetValueOrDefault(code);
    }

    private static string? Fill(string command, string objectId, string noun, string? other)
    {
        if ((command.Contains('@') && noun.Length == 0) || (command.Contains('#') && objectId.Length == 0) || (command.Contains('%') && string.IsNullOrEmpty(other)))
        {
            return null;
        }

        // In one pass, so a name with one of these characters in it is left alone.
        return PlaceRegex().Replace(command, place => place.Value switch
        {
            "#" => "#" + objectId,
            "@" => noun,
            _ => other!
        });
    }

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private static void Load()
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        string[] files =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "SIMU", "Wrayth", "settings", ListName, "cmdlist1.xml"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Wrayth", ListName, "cmdlist1.xml"),
            OwnFile
        ];
        var lists = new List<(long Age, string Serial, string Text)>();
        foreach (var file in files.Where(File.Exists))
        {
            try
            {
                var text = File.ReadAllText(file);
                if (SerialRegex().Match(text) is { Success: true } serial)
                {
                    lists.Add((long.Parse(serial.Groups[2].Value), serial.Groups[1].Value, text));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException)
            {
                // Do without that one.
            }
        }

        // Newest last, so its wording wins.
        foreach (var (_, serial, text) in lists.OrderBy(list => list.Age))
        {
            foreach (Match entry in EntryRegex().Matches(text))
            {
                string Part(int index) => WebUtility.HtmlDecode(entry.Groups[index].Value);
                List[Part(1)] = new Entry(Part(2), Part(3), Part(4));
            }

            _serial = serial;
        }
    }

    [GeneratedRegex("<cli coord=\"([^\"]+)\" menu=\"([^\"]*)\" command=\"([^\"]*)\" menu_cat=\"([^\"]*)\"")]
    private static partial Regex EntryRegex();

    [GeneratedRegex("<cmdlist timestamp=\"((\\d+)[\\d.]*)\"")]
    private static partial Regex SerialRegex();

    [GeneratedRegex("[#@%]")]
    private static partial Regex PlaceRegex();
}
