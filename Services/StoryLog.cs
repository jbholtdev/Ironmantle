using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using Avalonia.Media;
using Ironmantle.ViewModels;

namespace Ironmantle.Services;

/// <summary>
/// Writes what the game shows to log files, one a day for each character. Lines are gathered and written every
/// two seconds away from the window, and the files are only open for that moment, so playing never waits for the disk.
/// </summary>
public sealed class StoryLog : IDisposable
{
    /// <summary>When the disk cannot be written to, this much is kept to try again. After that the oldest lines go.</summary>
    private const int MostWaiting = 4_000_000;

    private const string PageStart =
        """
        <!DOCTYPE html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width">
        <title>{0}</title>
        <style>
        body { background: #090C10; color: #D9DFE7; font: 15px/1.4 "IBM Plex Sans", "Segoe UI", sans-serif; max-width: 1000px; margin: 24px auto; padding: 0 16px; }
        p { margin: 0; white-space: pre-wrap; overflow-wrap: anywhere; min-height: 1.4em; }
        p.m { font-family: "Cascadia Mono", Consolas, monospace; font-size: 13px; }
        time { color: #6F7A88; font-size: 12px; margin-right: 10px; }
        h2 { color: #F6E3B4; font-size: 17px; border-bottom: 1px solid #54482D; padding: 18px 0 4px; }
        </style>
        </head>
        <body>

        """;

    private readonly object _gate = new();
    private readonly object _disk = new();
    private readonly Timer _timer;
    private readonly Dictionary<string, StringBuilder> _waiting = [];
    private readonly HashSet<string> _begun = [];
    private readonly HashSet<string> _blank = [];
    private bool _failed;

    public StoryLog() => _timer = new Timer(_ => Flush(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));

    /// <summary>Writing stopped working, with the reason, or works again (null). Comes from another thread.</summary>
    public event Action<string?>? Trouble;

    /// <summary>The file for one day. The kind is empty for the story, or the name of a separate log.</summary>
    public static string PathFor(string home, string character, string kind, DateTime day, bool page) => Path.Combine(
        home,
        AppPaths.SafeName(character),
        day.ToString("yyyy-MM", CultureInfo.InvariantCulture),
        $"{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} {AppPaths.SafeName(character)}{(kind.Length > 0 ? " " + kind : string.Empty)}{(page ? ".html" : ".txt")}");

    /// <summary>The next line starts under a new heading. For logging in.</summary>
    public void Begin()
    {
        lock (_gate)
        {
            _begun.Clear();
        }
    }

    /// <summary>Call from the UI thread, where the colours can be read.</summary>
    public void Add(LogSettings settings, string character, string kind, FeedLineViewModel line, DateTime now, string? after = null)
    {
        if (settings.AsText)
        {
            Add(settings, character, kind, line, now, after, false);
        }

        if (settings.AsPage)
        {
            Add(settings, character, kind, line, now, after, true);
        }
    }

    /// <summary>Writes everything that is waiting.</summary>
    public void Flush()
    {
        lock (_disk)
        {
            Dictionary<string, string> writing;
            lock (_gate)
            {
                if (_waiting.Count == 0)
                {
                    return;
                }

                writing = _waiting.ToDictionary(pair => pair.Key, pair => pair.Value.ToString());
                _waiting.Clear();
            }

            string? problem = null;
            foreach (var (path, text) in writing)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    var start = file.Position > 0 || !path.EndsWith(".html", StringComparison.Ordinal) ? string.Empty
                        : PageStart.Replace("{0}", WebUtility.HtmlEncode(Path.GetFileNameWithoutExtension(path)), StringComparison.Ordinal);
                    file.Write(new UTF8Encoding(false).GetBytes(start + text));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    problem = ex.Message;
                    PutBack(path, text);
                }
            }

            if (_failed != problem is not null)
            {
                _failed = problem is not null;
                Trouble?.Invoke(problem);
            }
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        Flush();
    }

    private void PutBack(string path, string text)
    {
        lock (_gate)
        {
            var all = text + (_waiting.TryGetValue(path, out var since) ? since.ToString() : string.Empty);
            if (all.Length > MostWaiting)
            {
                all = all[(all.IndexOf('\n', all.Length - MostWaiting) + 1)..];
            }

            _waiting[path] = new StringBuilder(all);
        }
    }

    private void Add(LogSettings settings, string character, string kind, FeedLineViewModel line, DateTime now, string? after, bool page)
    {
        var path = PathFor(settings.Home, character, kind, now, page);
        var blank = line.Segments.All(segment => string.IsNullOrWhiteSpace(segment.Text));
        lock (_gate)
        {
            if (!_waiting.TryGetValue(path, out var text))
            {
                _waiting[path] = text = new StringBuilder();
            }

            if (_begun.Add(path))
            {
                var title = $"{character}, {now.ToString("d MMMM yyyy, HH:mm", CultureInfo.InvariantCulture)}";
                text.Append(page ? $"<h2>{WebUtility.HtmlEncode(title)}</h2>\r\n" : $"\r\n=== {title} ===\r\n\r\n");
                _blank.Add(path);
            }

            // One empty line in a row is enough.
            if (!blank)
            {
                _blank.Remove(path);
            }
            else if (!_blank.Add(path))
            {
                return;
            }

            var time = settings.Times && !blank ? now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) : null;
            if (page)
            {
                AddMarkup(text, line, time, after);
            }
            else
            {
                AddPlain(text, line, time, after);
            }

            text.Append("\r\n");
        }
    }

    private static void AddPlain(StringBuilder text, FeedLineViewModel line, string? time, string? after)
    {
        if (time is not null)
        {
            text.Append('[').Append(time).Append("] ");
        }

        var start = text.Length;
        foreach (var segment in line.Segments)
        {
            text.Append(segment.Text.ReplaceLineEndings(" "));
        }

        text.Append(after);
        while (text.Length > start && char.IsWhiteSpace(text[^1]))
        {
            text.Length--;
        }
    }

    private static void AddMarkup(StringBuilder text, FeedLineViewModel line, string? time, string? after)
    {
        text.Append(line.Mono ? "<p class=\"m\">" : "<p>");
        if (time is not null)
        {
            text.Append("<time>").Append(time).Append("</time>");
        }

        foreach (var segment in line.Segments)
        {
            var words = WebUtility.HtmlEncode(segment.Text.ReplaceLineEndings(" "));
            var style = Style("color", segment.Foreground) + Style("background", segment.Background) + (segment.Strong ? "font-weight:600" : string.Empty);
            text.Append(style.Length == 0 ? words : $"<span style=\"{style}\">{words}</span>");
        }

        text.Append(WebUtility.HtmlEncode(after)).Append("</p>");
    }

    private static string Style(string what, IBrush? brush) =>
        brush is ISolidColorBrush { Color: { A: > 0 } color } && !ReferenceEquals(brush, FeedColors.Text) ? $"{what}:#{color.R:X2}{color.G:X2}{color.B:X2};" : string.Empty;
}
