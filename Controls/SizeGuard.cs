using System;
using System.Diagnostics;
using Avalonia.Layout;
using Avalonia.Threading;
using Ironmantle.Services;

namespace Ironmantle.Controls;

/// <summary>
/// Keeps a resize from locking the program up. A size at which the layout never comes to rest, or takes far too long,
/// is given up for the last one that was fine.
/// </summary>
internal sealed class SizeGuard(Layoutable watched)
{
    /// <summary>Avalonia itself gives up after about 150 in a row. An ordinary resize needs a few.</summary>
    internal const int MostPasses = 60;

    private Action? _back;
    private string _what = string.Empty;
    private bool _timed;
    private int _passes;
    private long _started;

    internal static TimeSpan Slow { get; set; } = TimeSpan.FromSeconds(1.5);

    /// <summary>What was resized last and to what, for the log if the program stops answering.</summary>
    public static string Last { get; private set; } = "nothing yet";

    /// <summary>
    /// Call before a new size is set. Of several in a row, before the layout has come to rest, the first way back
    /// counts, as only the size before that one is known to be fine.
    /// </summary>
    /// <param name="timed">False where being slow says nothing about the size, such as a window that is just opening.</param>
    public void Step(string what, Action back, bool timed = true)
    {
        Last = _what = what;
        if (_back is not null)
        {
            return;
        }

        (_back, _timed, _passes, _started) = (back, timed, 0, Stopwatch.GetTimestamp());
        watched.LayoutUpdated += OnLayout;

        // Layout goes before input, so this has to wait until the layout is done.
        Dispatcher.UIThread.Post(Settled, DispatcherPriority.Input);
    }

    private void OnLayout(object? sender, EventArgs e)
    {
        if (++_passes > MostPasses)
        {
            GoBack("the layout did not come to rest");
        }
    }

    private void Settled()
    {
        if (_back is null)
        {
            return;
        }

        var took = Stopwatch.GetElapsedTime(_started);
        if (_timed && took > Slow)
        {
            GoBack($"the layout took {took.TotalSeconds:0.0} seconds");
        }
        else
        {
            Rest();
        }
    }

    private void Rest()
    {
        watched.LayoutUpdated -= OnLayout;
        _back = null;
    }

    private void GoBack(string why)
    {
        var back = _back;
        Rest();
        FreezeWatch.Note($"Resizing {_what}: {why}, so it went back to the size before.");
        back?.Invoke();
    }
}
