using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia.Media;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.ViewModels;

namespace Ironmantle.Services;

/// <summary>Which lines of a character's story are for everyone's.</summary>
public static partial class StoryFeed
{
    /// <summary>The line as it goes to the others, or null for prompts, empty lines and what Lich and its scripts say.</summary>
    public static ToldLine? Keep(FeedLineViewModel line)
    {
        var text = string.Concat(line.Segments.Select(segment => segment.Text)).TrimEnd();
        return line.Mono || line.IsCommand || string.IsNullOrWhiteSpace(text) || Noise().IsMatch(text) ? null : new ToldLine(text, line);
    }

    public static bool IsPrompt(FeedLineViewModel line) => !line.IsCommand && Prompt().IsMatch(string.Concat(line.Segments.Select(segment => segment.Text)));

    [GeneratedRegex(@"^\s*[A-Za-z!]{0,10}>\s*$")]
    private static partial Regex Prompt();

    /// <summary>A connection ends at a longer line than 16 KB, and some leave less room.</summary>
    internal const int Longest = 12_000;

    /// <summary>A block as it goes to other windows. One that is too long goes in pieces, and a line that is too long is cut.</summary>
    public static IEnumerable<GroupStory> Pack(StoryBlock block, List<string> to)
    {
        var story = new GroupStory(block.Who, to, block.Room, block.Stamp, block.Lines.Select(line => Words((FeedLineViewModel)line.Source!)).ToList());
        return Fit(story);
    }

    private static IEnumerable<GroupStory> Fit(GroupStory story)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(LocalGroup.Line(story)) <= Longest)
        {
            return [story];
        }

        if (story.Lines.Count > 1)
        {
            var half = story.Lines.Count / 2;
            return Fit(story with { Lines = story.Lines[..half] }).Concat(Fit(story with { Lines = story.Lines[half..] }));
        }

        var text = string.Concat(story.Lines[0].Select(words => words.Text));
        return [story with { Lines = [[new GroupWords(text.Length > 2000 ? text[..2000] + "..." : text)]] }];
    }

    public static StoryBlock Unpack(GroupStory story) => new(
        story.Who, story.Room, story.Stamp,
        story.Lines.Select(words => Line(words)).Select(line => new ToldLine(string.Concat(line.Segments.Select(segment => segment.Text)).TrimEnd(), line)).ToList());

    private static List<GroupWords> Words(FeedLineViewModel line) => line.Segments.Select(segment =>
    {
        var link = segment as FeedLinkSegmentViewModel;
        return new GroupWords(segment.Text)
        {
            Color = ReferenceEquals(segment.Foreground, FeedColors.Text) ? null : Hex(segment.Foreground),
            Back = Hex(segment.Background),
            Strong = segment.Strong,
            Id = link?.ObjectId,
            Noun = link?.Noun,
            Command = link?.Command,
            Url = link?.Url
        };
    }).ToList();

    private static FeedLineViewModel Line(List<GroupWords> words) => new(
        string.Empty,
        words.Select(word =>
        {
            var color = word.Color is null ? FeedColors.Text : Brush(word.Color) ?? FeedColors.Text;
            return word.Id is null && word.Command is null && word.Url is null
                ? (FeedSegmentViewModel)new FeedTextSegmentViewModel(word.Text, color) { Strong = word.Strong, Background = Brush(word.Back) }
                : new FeedLinkSegmentViewModel(word.Text, color, word.Id, word.Noun, word.Command) { Strong = word.Strong, Background = Brush(word.Back), Url = word.Url };
        }).ToList(),
        FeedColors.Text);

    private static string? Hex(IBrush? brush) => (brush as ISolidColorBrush)?.Color.ToString();

    private static IBrush? Brush(string? color) => color is not null && Color.TryParse(color, out _) ? HudTheme.Solid(color) : null;

    // A prompt, what a script sent ("[go2]>north") and Lich's own lines.
    [GeneratedRegex(@"^\s*(?:[A-Za-z!]{0,6}>|\[[^\]]{1,60}\]>.*|--- Lich:.*|\[[\w./ -]+: .*\]|\.\.\.wait \d+ seconds?\.)$")]
    private static partial Regex Noise();
}
