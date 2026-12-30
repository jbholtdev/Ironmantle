using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;

namespace Ironmantle.Controls;

/// <summary>Shows the notes of a release, which are written in Markdown for its page on GitHub.</summary>
public static class ReleaseNotes
{
    /// <summary>What comes before the first heading is about which file to download, which does not matter here.</summary>
    public static Control Build(string notes)
    {
        var lines = notes.ReplaceLineEndings("\n").Split('\n');
        var first = Array.FindIndex(lines, line => MarkdownPage.Read(line) is [MarkdownPage.Heading]);
        return new MarkdownPage(string.Join('\n', lines.Skip(Math.Max(0, first))), notes: true) { Margin = new Thickness(0, 0, 16, 0) };
    }
}
