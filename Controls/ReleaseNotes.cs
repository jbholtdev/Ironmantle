using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Ironmantle.Controls;

/// <summary>
/// Shows the notes of a release, which are written in Markdown for its page on GitHub. Knows what those notes use:
/// headings, bullets, bold, code and links. Anything else is shown as it is written.
/// </summary>
public static partial class ReleaseNotes
{
    public static Control Build(string notes)
    {
        var list = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 16, 0) };
        var code = new List<string>();
        var inCode = false;
        foreach (var raw in WhatIsNew(notes))
        {
            var line = raw.TrimEnd();
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                AddCode();
                inCode = !inCode;
            }
            else if (inCode)
            {
                code.Add(line);
            }
            else if (Heading().Match(line) is { Success: true } heading)
            {
                var title = Text(heading.Groups[1].Value);
                title.Foreground = HudTheme.Gold;
                title.FontSize = 15;
                title.FontWeight = FontWeight.SemiBold;
                list.Children.Add(title);
            }
            else if (Bullet().Match(line) is { Success: true } bullet)
            {
                var text = Text(bullet.Groups[2].Value);
                Grid.SetColumn(text, 1);
                list.Children.Add(new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("14,*"),
                    Margin = new Thickness(bullet.Groups[1].Length * 6, 0, 0, 0),
                    Children = { new TextBlock { Text = "•", FontSize = 13, Foreground = HudTheme.Brass }, text }
                });
            }
            else if (line.Length > 0)
            {
                list.Children.Add(Text(line));
            }
        }

        AddCode();
        return list;

        void AddCode()
        {
            if (code.Count > 0)
            {
                list.Children.Add(new TextBlock { Text = string.Join('\n', code), FontFamily = HudTheme.Mono, FontSize = 12, Foreground = HudTheme.Ink, TextWrapping = TextWrapping.Wrap });
                code.Clear();
            }
        }
    }

    /// <summary>What comes before the first heading is about which file to download, which does not matter here.</summary>
    private static string[] WhatIsNew(string notes)
    {
        var lines = notes.ReplaceLineEndings("\n").Split('\n');
        var first = Array.FindIndex(lines, line => Heading().IsMatch(line));
        return first > 0 ? lines[first..] : lines;
    }

    private static TextBlock Text(string line)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = HudTheme.Ink };
        var at = 0;
        foreach (Match mark in Mark().Matches(line))
        {
            block.Inlines!.Add(new Run(line[at..mark.Index]));
            block.Inlines.Add(mark.Groups["bold"] is { Success: true } bold ? new Run(bold.Value.Replace("`", string.Empty)) { FontWeight = FontWeight.Bold }
                : mark.Groups["code"] is { Success: true } code ? new Run(code.Value) { FontFamily = HudTheme.Mono }
                : new Run(mark.Groups["link"].Value));
            at = mark.Index + mark.Length;
        }

        block.Inlines!.Add(new Run(line[at..]));
        return block;
    }

    [GeneratedRegex(@"^#{1,6}\s+(.+)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^(\s*)[-*]\s+(.+)$")]
    private static partial Regex Bullet();

    [GeneratedRegex(@"\*\*(?<bold>.+?)\*\*|`(?<code>[^`]+)`|\[(?<link>[^\]]+)\]\([^)\s]+\)")]
    private static partial Regex Mark();
}
