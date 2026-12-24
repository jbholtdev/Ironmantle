using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;

namespace Ironmantle.ViewModels;

/// <summary>One of the game's own on/off settings. The game's description changes with the setting.</summary>
public sealed record GameFlag(string Name, bool IsOn, string About);

/// <summary>The Flags page: asks the game for its flag list without showing the answer in the story.</summary>
public sealed partial class MainWindowViewModel
{
    private static readonly TimeSpan FlagsWait = TimeSpan.FromSeconds(8);

    private readonly List<GameFlag> _flagsRead = [];
    private DispatcherTimer? _flagsTimer;
    private bool _flagsAsked;
    private string _flagsNote = string.Empty;

    public ObservableCollection<GameFlag> GameFlags { get; } = [];

    public IRelayCommand RefreshFlagsCommand { get; private set; } = null!;

    public IRelayCommand<GameFlag> ToggleFlagCommand { get; private set; } = null!;

    public string FlagsNote
    {
        get => _flagsNote;
        private set => SetProperty(ref _flagsNote, value);
    }

    private void InitializeFlags()
    {
        RefreshFlagsCommand = new RelayCommand(AskForFlags);
        ToggleFlagCommand = new RelayCommand<GameFlag>(ToggleFlag);
        _reader.PromptSeen += () =>
        {
            if (_flagsAsked && _flagsRead.Count > 0)
            {
                TakeFlags();
            }
        };
    }

    private void ForgetFlags()
    {
        _flagsTimer?.Stop();
        _flagsAsked = false;
        _flagsRead.Clear();
        GameFlags.Clear();
        FlagsNote = string.Empty;
    }

    private void AskForFlags()
    {
        if (_client?.IsConnected != true)
        {
            FlagsNote = "Log in to a character to see its flags.";
            return;
        }

        if (GameFlags.Count == 0)
        {
            FlagsNote = "Reading your flags from the game...";
        }

        _flagsRead.Clear();
        _flagsAsked = true;
        _ = SendRawCommandAsync("flag", appendLocalEcho: false);
        After(FlagsWait, () =>
        {
            _flagsAsked = false;
            FlagsNote = "The game did not answer. Press Refresh to try again.";
        });
    }

    private void ToggleFlag(GameFlag? flag)
    {
        if (flag is null || GameFlags.IndexOf(flag) is not (>= 0 and var at))
        {
            return;
        }

        if (_client?.IsConnected != true)
        {
            FlagsNote = "Not connected, so nothing was changed.";
            return;
        }

        GameFlags[at] = flag with { IsOn = !flag.IsOn };
        _ = SendRawCommandAsync($"flag {flag.Name} {(flag.IsOn ? "off" : "on")}", appendLocalEcho: false);

        // The list then comes from the game again, so it shows what really happened. An answer to an
        // earlier question would show the old setting.
        _flagsAsked = false;
        FlagsNote = $"{flag.Name} set {(flag.IsOn ? "OFF" : "ON")}.";
        After(TimeSpan.FromMilliseconds(900), AskForFlags);
    }

    private void After(TimeSpan wait, Action act)
    {
        _flagsTimer?.Stop();
        var timer = _flagsTimer = new DispatcherTimer { Interval = wait };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            act();
        };
        timer.Start();
    }

    private void TakeFlags()
    {
        _flagsAsked = false;
        _flagsTimer?.Stop();
        if (!_flagsRead.SequenceEqual(GameFlags))
        {
            // Changed rows are replaced in place, so the list keeps its scroll position.
            for (var i = 0; i < _flagsRead.Count; i++)
            {
                if (i >= GameFlags.Count)
                {
                    GameFlags.Add(_flagsRead[i]);
                }
                else if (GameFlags[i] != _flagsRead[i])
                {
                    GameFlags[i] = _flagsRead[i];
                }
            }

            while (GameFlags.Count > _flagsRead.Count)
            {
                GameFlags.RemoveAt(GameFlags.Count - 1);
            }
        }

        if (FlagsNote.StartsWith("Reading", StringComparison.Ordinal) || FlagsNote.StartsWith("The game", StringComparison.Ordinal) || FlagsNote.StartsWith("Log in", StringComparison.Ordinal))
        {
            FlagsNote = string.Empty;
        }
    }

    /// <summary>True hides the line: it is part of the list we asked for. Anything else goes to the story as usual.</summary>
    private bool TakeFlagLine(string text)
    {
        if (!_flagsAsked)
        {
            return false;
        }

        if (FlagRow().Match(text) is { Success: true } row)
        {
            _flagsRead.Add(new GameFlag(row.Groups[1].Value, row.Groups[2].Value == "ON", row.Groups[3].Value.Trim()));
            return true;
        }

        return FlagFrame().IsMatch(text);
    }

    [GeneratedRegex(@"^  (\w+) +(ON|OFF) +(\S.*)$")]
    private static partial Regex FlagRow();

    /// <summary>The help and headings the game puts around the list, and its blank lines.</summary>
    [GeneratedRegex(@"^\s*(You may also access these settings through .*|Usage:|Example:|FLAG (\{flag_name\} \{ON\|OFF\}|LOGON (ON|OFF))|Flag +Status +Behavior for this setting)?\s*$")]
    private static partial Regex FlagFrame();
}
