using System;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>The Logging page, and what goes in the logs.</summary>
public sealed partial class MainWindowViewModel
{
    private readonly StoryLog _storyLog = new();
    private LogSettings _logs = new();
    private string _logNote = string.Empty;
    private bool _alreadyLogged;

    /// <summary>The numbers of the room you are in, as the header shows them. The window knows the map.</summary>
    public Func<string>? RoomNumbers { get; set; }

    public IRelayCommand OpenProfileLoggingCommand { get; private set; } = null!;

    public bool IsLoggingSectionVisible => _profileSection == ProfileSection.Logging;

    public string LogNote
    {
        get => _logNote;
        private set => SetProperty(ref _logNote, value);
    }

    public string LogFolder => _logs.Home;

    internal Task<string> BuildReportAsync(DateTime start, DateTime end, CancellationToken token)
    {
        var root = LogFolder;
        return Task.Run(async () =>
        {
            _storyLog.Flush();
            return await CombatReports.BuildAsync(root, start, end, _startupOptions.RubyPath, token);
        }, token);
    }

    public bool HasOwnLogFolder => _logs.Folder is not null;

    /// <summary>Today's log of this character, the page if there is one, or the folder if there is only the XML, which a browser cannot show. Null if nothing has been logged today.</summary>
    public string? TodaysLog => _hudCharacter is { Length: > 0 } character
        ? new[] { true, false }.Select(page => StoryLog.PathFor(_logs.Home, character, string.Empty, DateTime.Now, page)).FirstOrDefault(File.Exists)
            ?? (StoryLog.RawPathFor(_logs.Home, character, DateTime.Now) is var raw && File.Exists(raw) ? Path.GetDirectoryName(raw) : null)
        : null;

    public bool LogOn
    {
        get => _logs.On;
        set => ChangeLogs(logs => logs.On = value);
    }

    public bool LogAsText
    {
        get => _logs.AsText;
        set => ChangeLogs(logs => (logs.AsText, logs.AsPage) = (value, logs.AsPage || (!value && !logs.AsXml)));
    }

    public bool LogAsPage
    {
        get => _logs.AsPage;
        set => ChangeLogs(logs => (logs.AsPage, logs.AsText) = (value, logs.AsText || (!value && !logs.AsXml)));
    }

    /// <summary>Everything the game sends, untouched. It can be the only log there is.</summary>
    public bool LogAsXml
    {
        get => _logs.AsXml;
        set => ChangeLogs(logs =>
        {
            logs.AsXml = value;
            logs.Repair();
        });
    }

    public bool LogTimes
    {
        get => _logs.Times;
        set => ChangeLogs(logs => logs.Times = value);
    }

    public bool LogCommands
    {
        get => _logs.Commands;
        set => ChangeLogs(logs => logs.Commands = value);
    }

    public bool LogRoomNumbers
    {
        get => _logs.RoomNumbers;
        set => ChangeLogs(logs => logs.RoomNumbers = value);
    }

    public bool LogThoughts
    {
        get => _logs.Thoughts;
        set => ChangeLogs(logs => logs.Thoughts = value);
    }

    public bool LogArrivals
    {
        get => _logs.Arrivals;
        set => ChangeLogs(logs => logs.Arrivals = value);
    }

    public bool LogThoughtsFile
    {
        get => _logs.ThoughtsFile;
        set => ChangeLogs(logs => logs.ThoughtsFile = value);
    }

    public bool LogSpeechFile
    {
        get => _logs.SpeechFile;
        set => ChangeLogs(logs => logs.SpeechFile = value);
    }

    /// <summary>Everything the game sends, kept in a file of limited size for finding out what went wrong.</summary>
    public bool LogTroubleshooting
    {
        get => _logs.Troubleshooting;
        set
        {
            ChangeLogs(logs => logs.Troubleshooting = value);
            if (!_logs.Troubleshooting)
            {
                GameLog.Close();
            }
        }
    }

    /// <summary>What the Unified Story panel shows, in a file of its own, whether or not the story is logged.</summary>
    public bool LogUnified
    {
        get => _logs.Unified;
        set => ChangeLogs(logs => logs.Unified = value);
    }

    /// <summary>Null goes back to the usual folder. Logs that are already written stay where they are.</summary>
    public void SetLogFolder(string? folder)
    {
        try
        {
            if (folder is not null)
            {
                var probe = Path.Combine(folder, $"ironmantle-{Environment.ProcessId}.tmp");
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            LogNote = $"Logs cannot be saved there: {ex.Message}";
            return;
        }

        FlushLogs();
        ChangeLogs(logs => logs.Folder = folder);
    }

    public void SayAboutLogs(string? note) => LogNote = note ?? string.Empty;

    /// <summary>Puts what is waiting in the files now, so they can be read.</summary>
    public void FlushLogs() => _storyLog.Flush();

    private void InitializeLogs()
    {
        _logs = LogSettings.Load();
        OpenProfileLoggingCommand = new RelayCommand(() => OpenProfileSection(ProfileSection.Logging));
        FeedLines.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add && !_alreadyLogged)
            {
                foreach (FeedLineViewModel line in e.NewItems!)
                {
                    LogStory(line);
                }
            }
        };
        _storyLog.Trouble += problem => Dispatcher.UIThread.Post(() =>
        {
            LogNote = problem is null ? "The logs are being saved again." : $"The logs cannot be saved right now: {problem}";
            AppendLines(StatusLines, problem is null ? DimTextBrush : WarningBrush, LogNote);
        });
    }

    private void ShowLogs()
    {
        _logs = LogSettings.Load();
        LogNote = string.Empty;
        OnLogsChanged();
    }

    private void ChangeLogs(Action<LogSettings> change)
    {
        try
        {
            // Another window may have changed the rest.
            var settings = LogSettings.Load();
            change(settings);
            settings.Save();
            _logs = settings;
            LogNote = "Saved.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogNote = $"Could not save: {ex.Message}";
        }

        if (!_logs.On || !_logs.AsXml)
        {
            _storyLog.EndRaw();
        }

        OnLogsChanged();
    }

    /// <summary>Called where the game is read, away from the window.</summary>
    private void LogRaw(string chunk)
    {
        if (_logs is { On: true, AsXml: true } settings && _hudCharacter is { Length: > 0 } character)
        {
            _storyLog.AddRaw(settings, character, chunk, DateTime.Now);
        }
    }

    private void OnLogsChanged()
    {
        foreach (var name in new[]
        {
            nameof(LogOn), nameof(LogFolder), nameof(HasOwnLogFolder), nameof(LogAsText), nameof(LogAsPage), nameof(LogAsXml), nameof(LogTimes), nameof(LogCommands),
            nameof(LogRoomNumbers), nameof(LogThoughts), nameof(LogArrivals), nameof(LogThoughtsFile), nameof(LogSpeechFile), nameof(LogTroubleshooting), nameof(LogUnified)
        })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>A line of the story window.</summary>
    private void LogStory(FeedLineViewModel line)
    {
        if (!_logs.On || (line.IsCommand && !_logs.Commands))
        {
            return;
        }

        var text = string.Concat(line.Segments.Select(segment => segment.Text));
        if (!line.IsCommand && EmptyPrompt().IsMatch(text))
        {
            return;
        }

        string? after = null;
        if (_logs.RoomNumbers && text.StartsWith('[') && line.Segments[0].Strong && RoomNumbers?.Invoke() is { Length: > 0 } numbers && !text.Contains(Game.RoomId, StringComparison.Ordinal))
        {
            after = "  " + numbers;
        }

        WriteLog(string.Empty, line, after);
    }

    /// <summary>A line of one of the text tabs, whether or not the story shows it too.</summary>
    private void LogTab(string panel, FeedLineViewModel line)
    {
        if (!_logs.On)
        {
            return;
        }

        if (panel == "thoughts" ? _logs.Thoughts : panel is "arrivals" or "deaths" ? _logs.Arrivals : !PanelOnly.Contains(panel))
        {
            WriteLog(string.Empty, line);
        }

        if (panel == "thoughts" ? _logs.ThoughtsFile : panel == "speech" && _logs.SpeechFile)
        {
            WriteLog(panel, line);
        }
    }

    private void WriteLog(string kind, FeedLineViewModel line, string? after = null)
    {
        if (_hudCharacter is { Length: > 0 } character)
        {
            _storyLog.Add(_logs, character, kind, line, DateTime.Now, after);
        }
    }

    /// <summary>A line as the Unified Story panel shows it, the moment it does.</summary>
    private void LogUnifiedLine(FeedLineViewModel line)
    {
        if (_logs.Unified && _hudCharacter is { Length: > 0 } character)
        {
            _storyLog.Add(new LogSettings { Folder = _logs.Folder, Exact = true }, character, "unified", line, DateTime.Now);
        }
    }

    [GeneratedRegex(@"^\s*[A-Za-z!]{0,10}>\s*$")]
    private static partial Regex EmptyPrompt();
}
