using System;
using System.Collections.Generic;

namespace Ironmantle.Services;

/// <summary>Experience absorbed since login and per minute, regular and Ascension together, from the totals the game sends.</summary>
public sealed class ExperienceRate
{
    /// <summary>Experience is absorbed in pulses, so a shorter look back would jump up and down.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan Shortest = TimeSpan.FromMinutes(1);

    // What had been gained and when. The first one may be older than the window: it is what the window began with.
    private readonly List<(DateTime At, long Gained)> _recent = [];
    private DateTime _began;
    private long _total;

    /// <summary>Since login. Null before the game has sent a total.</summary>
    public long? Gained => _recent.Count > 0 ? _recent[^1].Gained : null;

    public void Clear() => _recent.Clear();

    public void Note(long total, DateTime now)
    {
        if (_recent.Count == 0)
        {
            _began = now;
            _recent.Add((now, 0));
        }
        else if (total > _total)
        {
            _recent.Add((now, _recent[^1].Gained + total - _total));
        }

        // A lower total takes nothing away from what was earned.
        _total = total;
        while (_recent.Count > 1 && _recent[1].At <= now - Window)
        {
            _recent.RemoveAt(0);
        }
    }

    /// <summary>Over the last ten minutes, or since login if that is shorter. Null in the first minute.</summary>
    public long? Now(DateTime now)
    {
        if (Gained is not { } gained || now - _began < Shortest)
        {
            return null;
        }

        var before = Math.Max(0, _recent.FindLastIndex(entry => entry.At <= now - Window));
        return PerMinute(gained - _recent[before].Gained, now - _began < Window ? now - _began : Window);
    }

    /// <summary>Per minute since login. Null in the first minute.</summary>
    public long? Session(DateTime now) => Gained is { } gained && now - _began >= Shortest ? PerMinute(gained, now - _began) : null;

    private static long PerMinute(long gained, TimeSpan time) => (long)Math.Round(gained / time.TotalMinutes);
}
