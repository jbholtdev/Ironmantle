using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Ironmantle.Controls;

namespace Ironmantle.Services;

/// <summary>One guide. The file is its path in the repository, such as docs/hunting.md.</summary>
public sealed record HelpTopic(string File, string Title, string About, string Shelf, string Text)
{
    /// <summary>What is under each heading, for searching.</summary>
    public IReadOnlyList<HelpSection> Sections => field ??= HelpLibrary.Split(this);
}

public sealed record HelpSection(HelpTopic Topic, string Heading, string Anchor, string Text);

/// <summary>
/// The guides on GitHub, built into the program, so both always say the same. docs/README.md decides which there are
/// and in what order.
/// </summary>
public static partial class HelpLibrary
{
    public const string Start = "docs/getting-started.md";

    private const string Index = "docs/README.md";
    private const string Repository = "https://github.com/jbholtdev/Ironmantle/blob/main/";
    private static readonly Uri Root = new("https://help.invalid/");

    /// <summary>Panels with a part of their own in a guide. The others are in the list of all panels.</summary>
    private static readonly Dictionary<string, string> Panels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["story"] = "docs/panels.md#options",
        ["battle"] = "docs/hunting.md#battlefield",
        ["board"] = "docs/hunting.md#room",
        ["body"] = "docs/hunting.md#injuries",
        ["effects"] = "docs/hunting.md#effects",
        ["spells"] = "docs/hunting.md#effects",
        ["buffs"] = "docs/hunting.md#effects",
        ["debuffs"] = "docs/hunting.md#effects",
        ["cool"] = "docs/hunting.md#effects",
        ["hands"] = "docs/hunting.md#hands",
        ["chips"] = "docs/hunting.md#roundtime",
        [ViewModels.MainWindowViewModel.FirstBar] = "docs/hunting.md#action-buttons",
        [ViewModels.MainWindowViewModel.SecondBar] = "docs/hunting.md#action-buttons",
        ["group"] = "docs/groups.md#the-group-panel",
        ["map"] = "docs/map.md",
        ["bounty"] = "docs/progress.md#quests",
        ["xp"] = "docs/progress.md#experience",
        ["shop"] = "docs/progress.md#your-player-shop",
        ["shop-prices"] = "docs/progress.md#your-player-shop",
        ["running"] = "docs/scripts.md#running-scripts"
    };

    public static IReadOnlyList<HelpTopic> Topics { get; } = ReadTopics();

    public static HelpTopic? Find(string file) => Topics.FirstOrDefault(topic => topic.File.Equals(file, StringComparison.OrdinalIgnoreCase));

    public static string ForPanel(string id, string shelf) =>
        Panels.TryGetValue(id, out var place) ? place : "docs/panels.md#" + shelf switch
        {
            "From scripts" or "Web pages" => "from-scripts-and-web-pages",
            _ => MarkdownPage.Anchor(shelf)
        };

    /// <summary>
    /// Where a link in a guide goes. A guide comes back as its file, with #part if it names one. Everything else is an
    /// address for the browser, which for other files in the repository is their page on GitHub.
    /// </summary>
    public static (string? Guide, string? Address) Follow(string from, string link)
    {
        if (!Uri.TryCreate(new Uri(Root, from), link, out var target))
        {
            return (null, null);
        }

        if (target.Host != Root.Host)
        {
            return (null, target.Scheme is "https" or "http" ? target.AbsoluteUri : null);
        }

        var file = Uri.UnescapeDataString(target.AbsolutePath.TrimStart('/'));
        return Find(file) is null ? (null, Repository + file + target.Fragment) : (file + target.Fragment, null);
    }

    /// <summary>A picture that a guide shows, or null if it is not built in.</summary>
    public static Stream? Picture(string from, string source) =>
        Uri.TryCreate(new Uri(Root, from), source, out var target) && target.Host == Root.Host ? Open(target.AbsolutePath.TrimStart('/')) : null;

    /// <summary>The parts with every one of the words, those with them in the heading first.</summary>
    public static IReadOnlyList<HelpSection> Search(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return [];
        }

        bool All(string where) => words.All(word => where.Contains(word, StringComparison.OrdinalIgnoreCase));
        return
        [
            .. Topics.SelectMany(topic => topic.Sections)
                .Where(part => All($"{part.Topic.Title} {part.Heading} {part.Text}"))
                .OrderBy(part => All(part.Heading) ? 0 : All($"{part.Topic.Title} {part.Heading}") ? 1 : All(part.Text) ? 2 : 3)
        ];
    }

    internal static IReadOnlyList<HelpSection> Split(HelpTopic topic)
    {
        var parts = new List<HelpSection>();
        var (heading, text) = (topic.Title, new List<string>());
        void Done()
        {
            if (parts.Count > 0 || text.Count > 0)
            {
                parts.Add(new HelpSection(topic, heading, MarkdownPage.Anchor(heading), string.Join(" ", text)));
            }

            text.Clear();
        }

        foreach (var block in MarkdownPage.Read(topic.Text))
        {
            if (block is MarkdownPage.Heading title)
            {
                // The first one is the title, with what comes right after it.
                if (title.Level > 1)
                {
                    Done();
                }

                heading = MarkdownPage.Plain(title.Text);
            }
            else
            {
                text.AddRange(block.Words.Select(MarkdownPage.Plain));
            }
        }

        Done();
        return parts;
    }

    private static List<HelpTopic> ReadTopics()
    {
        var topics = new List<HelpTopic>();
        var shelf = "Guides";
        foreach (var line in (ReadText(Index) ?? string.Empty).ReplaceLineEndings("\n").Split('\n'))
        {
            if (Shelf().Match(line) is { Success: true } title)
            {
                shelf = title.Groups[1].Value;
            }
            else if (Row().Match(line) is { Success: true } row)
            {
                var file = new Uri(new Uri(Root, Index), row.Groups["file"].Value).AbsolutePath.TrimStart('/');
                if (ReadText(file) is { } text)
                {
                    topics.Add(new HelpTopic(file, row.Groups["title"].Value, MarkdownPage.Plain(row.Groups["about"].Value), shelf, text));
                }
            }
        }

        return topics;
    }

    private static Stream? Open(string file) => typeof(HelpLibrary).Assembly.GetManifestResourceStream("help/" + file);

    private static string? ReadText(string file)
    {
        using var stream = Open(file);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [GeneratedRegex(@"^\*\*(.+)\*\*$")]
    private static partial Regex Shelf();

    [GeneratedRegex(@"^\| \[(?<title>[^\]]+)\]\((?<file>[^)]+)\) \| (?<about>.+?) \|$")]
    private static partial Regex Row();
}
