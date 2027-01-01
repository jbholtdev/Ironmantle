using System;
using System.Diagnostics;
using System.ComponentModel;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>The in-game HUD: live state, text streams, script windows and per-character settings.</summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>Server stream name to panel id. Streams not listed here go to the story.</summary>
    private static readonly Dictionary<string, string> StreamPanels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["thoughts"] = "thoughts",
        ["speech"] = "speech",
        ["whispers"] = "speech",
        ["talk"] = "speech",
        ["logons"] = "arrivals",
        ["death"] = "deaths",
        ["announcements"] = "announce",
        ["familiar"] = "familiar",
        ["society"] = "society",
        ["bounty"] = "bounty",
        ["ambients"] = "ambient",
        ["loot"] = "loot",
        ["Spells"] = "spellbook",
        ["inv"] = "inventory"
    };

    // These repeat text the story already has, or lists that only make sense in their own panel.
    private static readonly HashSet<string> PanelOnly = ["speech", "society", "bounty", "ambient", "loot", "spellbook", "inventory"];

    // Panels whose lines say when they came.
    private static readonly HashSet<string> Timed = ["arrivals", "deaths"];

    private readonly Dictionary<string, ObservableCollection<FeedLineViewModel>> _streams = new(StringComparer.OrdinalIgnoreCase);
    private GameStreamReader _reader = null!;
    private string? _hudCharacter;

    /// <summary>Whose settings these are: the character playing here, or the last one.</summary>
    public string? HudCharacter => _hudCharacter;

    private bool _isLoginBusy;
    private bool _rememberAccount;
    private bool _savePending;

    public GameState Game { get; } = new();

    public HudSettings Hud { get; private set; } = new();

    public bool HasHudCharacter => !string.IsNullOrWhiteSpace(HudCharacter);
    public string UiScaleScope => HasHudCharacter ? $"For {HudCharacter} only" : "Sign in to set UI Scale for a character.";
    public int UiScale => HasHudCharacter ? Hud.UiScale : 100;
    public bool CanShrinkUi => HasHudCharacter && UiScale > HudSettings.SmallestUiScale;
    public bool CanGrowUi => HasHudCharacter && UiScale < HudSettings.LargestUiScale;

    public void SetUiScale(int percent)
    {
        if (!HasHudCharacter) return;
        var old = Hud.UiScale;
        Hud.UiScale = percent;
        if (Hud.UiScale == old) return;
        NotifyUiScale();
        QueueHudSave();
    }

    private void NotifyUiScale()
    {
        OnPropertyChanged(nameof(UiScale));
        OnPropertyChanged(nameof(UiScaleScope));
        OnPropertyChanged(nameof(HasHudCharacter));
        OnPropertyChanged(nameof(CanShrinkUi));
        OnPropertyChanged(nameof(CanGrowUi));
    }

    /// <summary>Who hits whom, for the Battlefield panel.</summary>
    public BattleReader Battle { get; private set; } = null!;

    public bool IsLoginBusy
    {
        get => _isLoginBusy;
        private set => SetProperty(ref _isLoginBusy, value);
    }

    /// <summary>Save the typed account once the server has accepted it.</summary>
    public bool RememberAccount
    {
        get => _rememberAccount;
        set => SetProperty(ref _rememberAccount, value);
    }

    /// <summary>Set by the view: whether a panel is on screen or tabbed somewhere.</summary>
    public Func<string, bool> IsPanelOpen { get; set; } = _ => true;

    /// <summary>Whether the player can see the panel's contents when a line arrives.</summary>
    internal Func<string, bool>? IsPanelShowing { get; set; }

    /// <summary>A different character's layout and buttons were loaded.</summary>
    public event Action? HudLoaded;

    /// <summary>A Lich script opened or updated a window: id, title, contents, and whether to bring it up.</summary>
    public event Action<string, string, Control, bool>? ScriptWindowChanged;

    public event Action<string>? ScriptWindowClosed;

    public ObservableCollection<FeedLineViewModel> StreamLines(string panel)
    {
        if (!_streams.TryGetValue(panel, out var lines))
        {
            _streams[panel] = lines = [];
        }

        return lines;
    }

    /// <summary>Feeds raw server text to the HUD. UI thread only.</summary>
    public void ReceiveText(string chunk)
    {
        _reader.Feed(chunk);
        FeedScripts(chunk);
    }

    /// <summary>Sends what a button, compass point or creature row stands for.</summary>
    public Task SendFromHudAsync(string command) => RunCommandAsync(command);

    /// <summary>Opens the default browser. Tests put something else here.</summary>
    internal Action<string> OpenBrowser { get; set; } = address => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();

    internal void OpenPage(string address)
    {
        try
        {
            OpenBrowser(address);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            AppendLines(FeedLines, WarningBrush, $"Could not open your browser: {ex.Message}");
        }
    }

    /// <summary>The game answers with the address of the page for skill goals.</summary>
    public void OpenGoals() => _ = SendRawCommandAsync("goals", appendLocalEcho: false);

    public void FollowLink(FeedLinkSegmentViewModel link)
    {
        if (link.Url is { Length: > 0 } url)
        {
            if (LinkCommands.IsWebPage(url))
            {
                OpenPage(url);
            }

            return;
        }

        var command = !string.IsNullOrWhiteSpace(link.Command) ? link.Command
            : !string.IsNullOrWhiteSpace(link.ObjectId) ? $"look #{link.ObjectId}"
            : null;
        if (command is not null)
        {
            _ = SendRawCommandAsync(command, appendLocalEcho: false);
        }
    }

    /// <summary>Saves soon, so dragging a splitter doesn't write the file on every move.</summary>
    public void QueueHudSave()
    {
        if (_savePending)
        {
            return;
        }

        _savePending = true;
        DispatcherTimer.RunOnce(SaveHud, TimeSpan.FromMilliseconds(600));
    }

    private void SaveHud()
    {
        if (!_savePending)
        {
            return;
        }

        _savePending = false;
        try
        {
            if (_hudCharacter is { Length: > 0 } && HasChanged(HudSettings.PathFor(_hudCharacter)))
            {
                // Settings were imported in another window; saving now would undo that.
                ReadHud();
                return;
            }

            Hud.Save(_hudCharacter);
            MarkHud();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppendLines(StatusLines, WarningBrush, $"Could not save the layout: {ex.Message}");
        }
    }

    public void ActivateCharacter(string character)
    {
        SaveHud();
        _storyLog.Begin();
        _hudCharacter = character;
        _requestedCharacterName = character;
        CharacterName = character;
        MarkHud();
        Hud = HudSettings.Load(character);
        StopTypedScript();
        StopCSharpScripts();
        RefreshKeyBindings();
        OnPropertyChanged(nameof(CanMoveKeyBindings));
        OnPropertyChanged(nameof(OtherKeyBindingSet));
        ReloadHighlights();
        ReloadAliases();
        ReloadVariables();
        _listPending = false;
        _lichRunning = [];
        _scriptFeed = null;
        _everyScript = [];
        _hiddenPending = false;
        ForgetLichVersions();
        _menuAsked = null;
        ShowRunning();

        _reader.Reset();
        Battle.Reset();
        _lastCast = null;
        ForgetForms();
        ForgetFlags();
        ForgetInfo();
        ForgetParty();
        FeedLines.Clear();
        foreach (var lines in _streams.Values)
        {
            lines.Clear();
        }

        Game.Reset();
        Game.Publish();
        HudLoaded?.Invoke();
    }

    public ShopKeeper Shop { get; private set; } = null!;

    public PackKeeper Packs { get; private set; } = null!;

    private void InitializeHud()
    {
        _hudCharacter = _startupOptions.CharacterName;
        MarkHud();
        Hud = HudSettings.Load(_hudCharacter);
        HudLoaded += NotifyUiScale;
        RefreshVisibleKeyBindings();
        _reader = new GameStreamReader(Game);
        _reader.LineReady += OnLine;
        _reader.PromptSeen += OnPrompt;
        _reader.PageRequested += OpenPage;
        _reader.ScriptListRead += OnScriptList;
        _reader.GameNamed += LichMapStore.Use;
        Battle = new BattleReader(Game) { FindMember = BattleMember };
        _reader.CreatureRead += Battle.OnHealth;
        Game.Changed += OnExperience;
        Game.Changed += OnObjectives;
        _reader.SpellReleased += Battle.OnSpellReleased;
        _reader.CastTimeStarted += Battle.OnCastTime;
        Battle.Acted += ShareCast;
        InitializeLinks();
        InitializeForms();
        InitializeFlags();
        InitializeSex();
        InitializeParty();
        Shop = new ShopKeeper(Game, () => Hud, command => SendRawCommandAsync(command, appendLocalEcho: true), QueueHudSave) { SendQuietly = command => SendRawCommandAsync(command, appendLocalEcho: false) };
        Packs = new PackKeeper(Game, () => Hud, command => SendRawCommandAsync(command, appendLocalEcho: true), command => SendRawCommandAsync(command, appendLocalEcho: false), QueueHudSave);
        _reader.QuietLine = Packs.TakeLine;
        _reader.RoomChanged += () =>
        {
            _lastCast = null;
            _typedScript?.OnRoomChanged();
        };
        _reader.Intercept = TakeLichLine;
        _reader.Quiet = text => TakeFlagLine(text) || TakeInfoLine(text) || TakePartyLine(text) || Shop.TakeLine(text);
        _reader.StreamCleared += stream =>
        {
            if (StreamPanels.TryGetValue(stream, out var panel))
            {
                StreamLines(panel).Clear();
            }
        };
    }

    private void OnChunkReceived(string chunk)
    {
        WriteGameChunkLog(chunk);
        LogRaw(chunk);
        Dispatcher.UIThread.Post(() => ReceiveText(chunk));
    }

    private void OnLine(string stream, FeedLineViewModel line)
    {
        if (stream != "container")
        {
            _typedScript?.OnGameLine(string.Concat(line.Segments.Select(segment => segment.Text)));
        }

        if (stream.Length == 0)
        {
            WatchHiding(string.Concat(line.Segments.Select(segment => segment.Text)));
            WatchParty(string.Concat(line.Segments.Select(segment => segment.Text)));
            WatchClosedGroup(string.Concat(line.Segments.Select(segment => segment.Text)));
            HearForScripts(string.Concat(line.Segments.Select(segment => segment.Text)));
            WatchDisarm(line, DateTime.UtcNow);
            WatchPull(string.Concat(line.Segments.Select(segment => segment.Text)));
            WatchAscension(string.Concat(line.Segments.Select(segment => segment.Text)));
            WatchRelease(string.Concat(line.Segments.Select(segment => segment.Text)));
        }

        if (stream.Length == 0)
        {
            Shop.OnLine(line);
        }

        if (_updating is not null)
        {
            WatchUpdate(string.Concat(line.Segments.Select(segment => segment.Text)));
        }

        _updateWatch?.Invoke(string.Concat(line.Segments.Select(segment => segment.Text)));

        if (stream.Length == 0)
        {
            Battle.OnLine(line);
        }

        if (stream.Length == 0 || StreamPanels.GetValueOrDefault(stream) == "speech")
        {
            WatchWhispers(line);
        }

        line = _highlighter.Apply(WebLinks.Mark(line));
        if (stream.Length == 0)
        {
            _fromGame = true;
            AddLine(FeedLines, line);
            _fromGame = false;
            return;
        }

        if (stream == "container")
        {
            AddLine(Game.ContainerLines, line);
            return;
        }

        // Shown in the Hands panel.
        if (stream.Equals("reserve", StringComparison.OrdinalIgnoreCase))
        {
            TakeReserveLine(string.Concat(line.Segments.Select(segment => segment.Text)));
            return;
        }
        // The room panel is built from the room's parts instead.
        if (stream.Equals("room", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!StreamPanels.TryGetValue(stream, out var panel))
        {
            AddLine(FeedLines, line);
            return;
        }

        var copyToStory = (panel is "thoughts" or "arrivals" or "deaths") && IsPanelShowing is not null
            ? !IsPanelShowing(panel)
            : !PanelOnly.Contains(panel) && !IsPanelOpen(panel);
        LogTab(panel, line);
        AddLine(StreamLines(panel), Timed.Contains(panel) ? WithTime(line) : line);
        if (copyToStory)
        {
            _alreadyLogged = true;
            AddLine(FeedLines, line);
            _alreadyLogged = false;
        }
    }

    /// <summary>"  Slot 2: a silver wand" or "  Slot 2: (empty)". The game sends every slot each time.</summary>
    private void TakeReserveLine(string text)
    {
        if (ReserveSlot().Match(text) is not { Success: true } match || int.Parse(match.Groups[1].Value) is not (> 0 and <= 9 and var slot))
        {
            return;
        }

        while (Game.Reserve.Count < slot)
        {
            Game.Reserve.Add(string.Empty);
        }

        Game.Reserve[slot - 1] = match.Groups[2].Value is "(empty)" ? string.Empty : match.Groups[2].Value;
        Game.Touch(HudTopic.Hands);
    }

    [GeneratedRegex(@"^\s*Slot (\d):\s*(?:(?:an?|some|the)\s+)?(\S.*?)\s*$")]
    private static partial Regex ReserveSlot();
    /// <summary>The line with the time it arrived in front, in the style Windows is set to.</summary>
    private static FeedLineViewModel WithTime(FeedLineViewModel line) =>
        line.Segments.All(segment => string.IsNullOrWhiteSpace(segment.Text))
            ? line
            : new FeedLineViewModel(line.Prefix, [new FeedTextSegmentViewModel($"{DateTime.Now:t}  ", DimTextBrush), .. line.Segments], line.Foreground) { Mono = line.Mono };

    private void OnPrompt()
    {
        SendTold();
        _typedScript?.OnPrompt();
        _promptForScripts = true;
        Battle.OnPrompt();
        Shop.OnPrompt();
        Packs.OnPrompt();
        if (_initialLookSent || _client?.IsConnected != true)
        {
            return;
        }

        _initialLookSent = true;
        _ = SendRawCommandAsync("look", appendLocalEcho: false);
        AskForSex();
    }

    private void AddLine(ObservableCollection<FeedLineViewModel> target, FeedLineViewModel line)
    {
        target.Add(line);
        Trim(target);
    }

    /// <summary>Forgets the oldest lines.</summary>
    private void Trim(ObservableCollection<FeedLineViewModel> lines)
    {
        var most = ReferenceEquals(lines, FeedLines) || ReferenceEquals(lines, StreamLines(UnifiedPanel)) ? StoryHistory.Lines : MaxFeedLines;
        while (lines.Count > most)
        {
            lines.RemoveAt(0);
        }
    }

    private async Task OpenAccountAsync(SavedAccountInfo? account)
    {
        if (account is null || IsLoginBusy)
        {
            return;
        }

        // Leave the password box empty: the saved password is read only when signing in.
        SelectedSavedAccount = account;
        AccountName = account.AccountName;
        ClearPassword();
        LoginCharacters.Clear();
        await FetchCharactersAsync();
    }
}
