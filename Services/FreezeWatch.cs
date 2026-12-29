using System;
using System.Diagnostics;
using System.Threading;
using Avalonia.Threading;

namespace Ironmantle.Services;

/// <summary>
/// Writes down when the program stops answering and what was resized last. Nothing can free it from outside, but the
/// log tells where to look.
/// </summary>
public static class FreezeWatch
{
    private static readonly DebugLog Log = new("freezes");

    public static void Start(Func<string> lastResized) =>
        new Thread(() => Watch(lastResized, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), Note)) { IsBackground = true, Name = "Freeze watch" }.Start();

    public static void Note(string text) => Log.Write(text);

    internal static void Watch(Func<string> lastResized, TimeSpan every, TimeSpan patience, Action<string> note, CancellationToken stop = default)
    {
        while (!stop.WaitHandle.WaitOne(every))
        {
            using var answered = new ManualResetEventSlim();
            var asked = Stopwatch.GetTimestamp();
            var answer = answered;
            var question = Dispatcher.UIThread.InvokeAsync(answer.Set, DispatcherPriority.Input);
            if (answered.Wait(patience, CancellationToken.None))
            {
                continue;
            }

            note($"Ironmantle has not answered for {patience.TotalSeconds:0} seconds. Resized last: {lastResized()}.");
            while (!answered.Wait(every, CancellationToken.None))
            {
                if (stop.IsCancellationRequested)
                {
                    question.Abort();
                    return;
                }
            }

            note($"It answers again, after {Stopwatch.GetElapsedTime(asked).TotalSeconds:0} seconds.");
        }
    }
}
