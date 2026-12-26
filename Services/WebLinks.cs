using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Ironmantle.ViewModels;

namespace Ironmantle.Services;

/// <summary>Makes web addresses in plain text clickable. Done once for each line, as it arrives.</summary>
public static partial class WebLinks
{
    public static FeedLineViewModel Mark(FeedLineViewModel line)
    {
        List<FeedSegmentViewModel>? marked = null;
        for (var i = 0; i < line.Segments.Count; i++)
        {
            var segment = line.Segments[i];
            var pieces = segment is FeedTextSegmentViewModel && MayHaveOne(segment.Text) ? Split(segment) : null;
            if (pieces is not null && marked is null)
            {
                marked = [];
                for (var before = 0; before < i; before++)
                {
                    marked.Add(line.Segments[before]);
                }
            }

            if (pieces is not null)
            {
                marked!.AddRange(pieces);
            }
            else
            {
                marked?.Add(segment);
            }
        }

        return marked is null ? line : new FeedLineViewModel(line.Prefix, marked, line.Foreground) { Mono = line.Mono };
    }

    // Nearly every line stops here, which costs next to nothing.
    private static bool MayHaveOne(string text) =>
        text.Contains("://", StringComparison.Ordinal) || text.Contains("www.", StringComparison.OrdinalIgnoreCase);

    private static List<FeedSegmentViewModel>? Split(FeedSegmentViewModel segment)
    {
        List<FeedSegmentViewModel>? pieces = null;
        var text = segment.Text;
        var done = 0;
        foreach (Match match in Address().Matches(text))
        {
            var shown = WithoutEnding(match.Value);
            var url = shown.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + shown : shown;
            if (!LinkCommands.IsWebPage(url))
            {
                continue;
            }

            pieces ??= [];
            if (match.Index > done)
            {
                pieces.Add(Plain(text[done..match.Index]));
            }

            pieces.Add(new FeedLinkSegmentViewModel(shown, FeedColors.Link, null, null, null) { Strong = segment.Strong, Background = segment.Background, Url = url });
            done = match.Index + shown.Length;
        }

        if (pieces is not null && done < text.Length)
        {
            pieces.Add(Plain(text[done..]));
        }

        return pieces;

        FeedTextSegmentViewModel Plain(string part) => new(part, segment.Foreground) { Strong = segment.Strong, Background = segment.Background };
    }

    /// <summary>The full stop of the sentence is not part of the address, but the bracket of "Troll_(race)" is.</summary>
    private static string WithoutEnding(string address)
    {
        var end = address.Length;
        while (end > 0 && (".,;:!?'*".Contains(address[end - 1]) || IsUnopened(address.AsSpan(0, end))))
        {
            end--;
        }

        return address[..end];
    }

    private static bool IsUnopened(ReadOnlySpan<char> address) => address[^1] switch
    {
        ')' => address.Count(')') > address.Count('('),
        ']' => address.Count(']') > address.Count('['),
        _ => false
    };

    [GeneratedRegex(@"(?<![\w.@/])(?:https?://|www\.)[^\s<>""|]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
