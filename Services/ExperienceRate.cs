using System;
using System.Collections.Generic;

namespace Ironmantle.Services;

/// <summary>Experience absorbed per minute, regular and Ascension together, from the totals the game sends.</summary>
public sealed class ExperienceRate
{
    /// <summary>Experience is absorbed in pulses, so a shorter look back would jump up and down.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan Shortest = TimeSpan.FromMinutes(1);

    // Each total and when it was reached. The first one may be older than the window: it is what the window began with.
    private readonly List<(DateTime At, long Total)> _recent = [];
    private (DateTime At, long Total)? _first;

    public void Clear()
    {
        _recent.Clear();
        _first = null;
    }

    public void Note(long total, DateTime now)
    {
        // A lower total is not a loss of what was earned here; start over from it.
        if (_recent.Count > 0 && total < _recent[^1].Total)
        {
            Clear();
        }

        _first ??= (now, total);
        if (_recent.Count == 0 || total > _recent[^1].Total)
        {
            _recent.Add((now, total));
        }

        while (_recent.Count > 1 && _recent[1].At <= now - Window)
        {
            _recent.RemoveAt(0);
        }
    }

    /// <summary>Over the last ten minutes, or since login if that is shorter. Null in the first minute.</summary>
    public long? Now(DateTime now)
    {
        if (_first is not { } first || now - first.At < Shortest)
        {
            return null;
        }

        var from = now - Window;
        var start = _recent.FindLast(total => total.At <= from) is { At.Ticks: > 0 } before ? before.Total : first.Total;
        return PerMinute(_recent[^1].Total - start, now - first.At < Window ? now - first.At : Window);
    }

    /// <summary>Since login.</summary>
    public (long Gained, long PerMinute)? Session(DateTime now) =>
        _first is { } first && now - first.At >= Shortest ? (_recent[^1].Total - first.Total, PerMinute(_recent[^1].Total - first.Total, now - first.At)) : null;

    private static long PerMinute(long gained, TimeSpan time) => (long)Math.Round(gained / time.TotalMinutes);
}
