using System;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace Ironmantle.Services;

/// <summary>
/// The last resort for errors nobody caught. One of those would close the game in the middle of a fight, so it is
/// written down and the program keeps going.
/// </summary>
public static class ErrorLog
{
    private static readonly DebugLog Log = new("errors");
    private static DateTime _told = DateTime.MinValue;

    /// <summary>Something went wrong; carries the file it was written to. At most once a minute, on the UI thread.</summary>
    public static event Action<string>? Reported;

    public static void Start()
    {
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            // With no memory left there is no going on.
            if (e.Exception is not OutOfMemoryException)
            {
                e.Handled = true;
            }

            Report(e.Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Write(e.Exception.ToString());
            e.SetObserved();
        };

        // On any other thread the program can't be saved, but the reason can.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write(e.ExceptionObject.ToString() ?? "Unknown error");
    }

    internal static void Report(Exception error)
    {
        Log.Write(error.ToString());
        if (DateTime.UtcNow - _told < TimeSpan.FromMinutes(1))
        {
            return;
        }

        _told = DateTime.UtcNow;
        try
        {
            Reported?.Invoke(Log.FilePath);
        }
        catch (Exception ex)
        {
            Log.Write(ex.ToString());
        }
    }
}
