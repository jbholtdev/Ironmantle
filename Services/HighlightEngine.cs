using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.ViewModels;

namespace Ironmantle.Services;

/// <summary>Colours lines as they arrive. Whole-line rules paint first, so a shorter match shows on top of them.</summary>
public sealed class HighlightEngine
{
    private readonly record struct Paint(IBrush? Text, IBrush? Back);

    private List<HighlightRule> _saved = [];
    private readonly List<HighlightRule> _temporary = [];
    private List<HighlightRule> _rules = [];
    private readonly HashSet<string> _badSounds = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A highlight's sound could not be played: the file, and why. Once for each file.</summary>
    public event Action<string, string>? SoundFailed;

    /// <summary>The rules are different now, so text that stays on screen can be coloured again.</summary>
    public event Action? Changed;

    /// <summary>Later rules win, so pass the shared list first and the character's own after it.</summary>
    public void Use(IEnumerable<HighlightRule> rules)
    {
        _saved = rules.ToList();
        Sort();
    }

    /// <summary>Added by a script. Gone when Ironmantle closes.</summary>
    public void AddTemporary(HighlightRule rule)
    {
        HighlightStore.Put(_temporary, rule);
        Sort();
    }

    public void RemoveTemporary(string text)
    {
        _temporary.RemoveAll(rule => rule.Text.Equals(text, StringComparison.OrdinalIgnoreCase));
        Sort();
    }

    private void Sort()
    {
        _rules = _saved.Concat(_temporary).OrderByDescending(rule => rule.WholeLine).ToList();
        Changed?.Invoke();
    }

    /// <summary>Quiet is for text that is drawn again and again, or that the story has too: colours, but no sounds.</summary>
    public FeedLineViewModel Apply(FeedLineViewModel line, bool quiet = false)
    {
        if (_rules.Count == 0)
        {
            return line;
        }

        var text = string.Concat(line.Segments.Select(segment => segment.Text));
        Paint?[]? paints = null;
        string? sound = null;
        foreach (var rule in _rules)
        {
            var at = Find(text, rule, 0);
            if (at < 0)
            {
                continue;
            }

            sound ??= rule.Sound;
            paints ??= new Paint?[text.Length];
            for (; at >= 0; at = Find(text, rule, at + rule.Text.Length))
            {
                var (start, length) = rule.WholeLine ? (0, text.Length) : (at, rule.Text.Length);
                for (var i = start; i < start + length; i++)
                {
                    var under = paints[i];
                    paints[i] = new Paint(Brush(rule.Color) ?? under?.Text, Brush(rule.Background) ?? under?.Back);
                }

                if (rule.WholeLine)
                {
                    break;
                }
            }
        }

        if (!quiet && sound is not null && Sounds.PlayOnce(sound) is false && Sounds.CanPlay && !_badSounds.Contains(sound) && Sounds.Problem(sound) is { } problem)
        {
            _badSounds.Add(sound);
            SoundFailed?.Invoke(sound, problem);
        }

        return paints is null ? line : new FeedLineViewModel(line.Prefix, Cut(line.Segments, paints), line.Foreground) { Mono = line.Mono };
    }

    private static int Find(string text, HighlightRule rule, int from)
    {
        var name = rule.MatchesAsName;
        var comparison = rule.IgnoreCase || name ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        while (from <= text.Length - rule.Text.Length)
        {
            var at = text.IndexOf(rule.Text, from, comparison);
            if (at < 0 || ((!(rule.WholeWord || name) || (IsEdge(text, at) && IsEdge(text, at + rule.Text.Length))) && (!name || char.IsUpper(text[at]))))
            {
                return at;
            }

            from = at + 1;
        }

        return -1;
    }

    /// <summary>Whether a word does not carry on across this position.</summary>
    private static bool IsEdge(string text, int at) =>
        at <= 0 || at >= text.Length || !char.IsLetterOrDigit(text[at - 1]) || !char.IsLetterOrDigit(text[at]);

    private static List<FeedSegmentViewModel> Cut(IReadOnlyList<FeedSegmentViewModel> segments, Paint?[] paints)
    {
        var pieces = new List<FeedSegmentViewModel>();
        var offset = 0;
        foreach (var segment in segments)
        {
            var start = 0;
            while (start < segment.Text.Length)
            {
                var paint = paints[offset + start];
                var end = start + 1;
                while (end < segment.Text.Length && paints[offset + end] == paint)
                {
                    end++;
                }

                var piece = segment.Text[start..end];
                var brush = paint?.Text ?? segment.Foreground;
                pieces.Add(segment is FeedLinkSegmentViewModel link
                    ? new FeedLinkSegmentViewModel(piece, brush, link.ObjectId, link.Noun, link.Command) { Strong = segment.Strong, Background = paint?.Back, Url = link.Url }
                    : new FeedTextSegmentViewModel(piece, brush) { Strong = segment.Strong, Background = paint?.Back });
                start = end;
            }

            offset += segment.Text.Length;
        }

        return pieces;
    }

    public static IBrush? Brush(string? color) => color is not null && Color.TryParse(color, out _) ? HudTheme.Solid(color) : null;
}
