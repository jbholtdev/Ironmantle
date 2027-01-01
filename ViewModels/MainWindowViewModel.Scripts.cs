using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>A script on the Running scripts panel. Typed ones are Ironmantle's own .name scripts.</summary>
public sealed record RunningScript(string Name, bool Paused, bool IsTyped, bool IsCSharp = false)
{
    public string Display => IsCSharp ? "#" + Name : IsTyped ? "." + Name : Name;

    /// <summary>One-off ";e" code has no file to start again.</summary>
    public bool CanRestart => IsTyped || IsCSharp || !Regex.IsMatch(Name, @"^(exec|eval)\d*$", RegexOptions.IgnoreCase);
}

/// <summary>Lich's scripts folder, what is running, and the .name scripts you start by typing them.</summary>
public sealed partial class MainWindowViewModel : IScriptHost
{
    private const string LichPrefix = "--- Lich: ";
    private static readonly TimeSpan ListWait = TimeSpan.FromSeconds(8);

    private readonly List<LichScriptFile> _lichScripts = [];
    private List<RunningScript> _lichRunning = [];
    private DispatcherTimer? _runningTimer;
    private DateTime _listAskedAt;
    private bool _listPending;

    /// <summary>What Lich last told us is running. Null until it does: Lich before 5.26 has to be asked.</summary>
    private List<RunningScript>? _scriptFeed;

    /// <summary>Every script by name as of the last time a button needed to know, those that hide themselves too.</summary>
    private HashSet<string> _everyScript = [];

    private bool _hiddenPending;
    private DateTime _hiddenAskedAt;
    private int _runningWatchers;
    private bool _showHiddenScripts;
    private string _scriptFilter = string.Empty;
    private LichScriptFile? _selectedLichScript;
    private TypedScriptFile? _selectedTypedScript;
    private bool _showTypedScripts;
    private string _scriptsNote = string.Empty;
    private LichScriptFile? _deleting;
    private (string Name, DateTime At)? _updating;
    private TypedScriptRunner? _typedScript;

    public ObservableCollection<LichScriptFile> LichScriptList { get; } = [];

    public ObservableCollection<TypedScriptFile> TypedScriptList { get; } = [];

    public ObservableCollection<RunningScript> RunningScripts { get; } = [];

    /// <summary>Asks the view to open a file in the script editor.</summary>
    public event Action<string>? EditorRequested;

    /// <summary>Asks the view to bring up a HUD panel.</summary>
    public event Action<string>? PanelRequested;

    public event Action? RunningScriptsChanged;

    public IAsyncRelayCommand RunLichScriptCommand { get; private set; } = null!;

    public IAsyncRelayCommand UpdateLichScriptCommand { get; private set; } = null!;

    public IRelayCommand EditScriptCommand { get; private set; } = null!;

    public IRelayCommand RefreshScriptsCommand { get; private set; } = null!;

    public IRelayCommand DeleteTypedScriptCommand { get; private set; } = null!;

    /// <summary>Asks first; the second command does it.</summary>
    public IRelayCommand DeleteLichScriptCommand { get; private set; } = null!;

    public IRelayCommand ConfirmDeleteLichScriptCommand { get; private set; } = null!;

    public IRelayCommand CancelDeleteLichScriptCommand { get; private set; } = null!;

    public IRelayCommand ShowLichScriptsCommand { get; private set; } = null!;

    public IRelayCommand ShowTypedScriptsCommand { get; private set; } = null!;

    public IRelayCommand ShowRunningScriptsCommand { get; private set; } = null!;

    public bool IsThroughLich => _client is { IsConnected: true, IsLich: true };

    /// <summary>Lich is on this computer. Without it, what only Lich can do is left out.</summary>
    public bool HasLich => LichScriptsFolder is not null;

    public string? LichScriptsFolder => LichSessionLauncher.ScriptsOption ?? (LichSessionLauncher.FindLich(_startupOptions.LichPath) is { } lich
        ? Path.Combine(Path.GetDirectoryName(lich)!, "scripts")
        : null);

    public string ScriptFilter
    {
        get => _scriptFilter;
        set
        {
            if (SetProperty(ref _scriptFilter, value ?? string.Empty))
            {
                FilterScripts();
            }
        }
    }

    public LichScriptFile? SelectedLichScript
    {
        get => _selectedLichScript;
        set
        {
            if (SetProperty(ref _selectedLichScript, value))
            {
                Deleting = null;
                OnScriptButtonsChanged();
            }
        }
    }

    public TypedScriptFile? SelectedTypedScript
    {
        get => _selectedTypedScript;
        set
        {
            if (SetProperty(ref _selectedTypedScript, value))
            {
                OnScriptButtonsChanged();
            }
        }
    }

    public bool ShowTypedScripts
    {
        get => _showTypedScripts;
        private set
        {
            if (SetProperty(ref _showTypedScripts, value))
            {
                Deleting = null;
                OnPropertyChanged(nameof(ShowLichScripts));
                OnScriptButtonsChanged();
            }
        }
    }

    public bool ShowLichScripts => !ShowTypedScripts;

    public bool CanEditScript => ShowTypedScripts ? SelectedTypedScript is not null : SelectedLichScript is not null;

    public bool CanDeleteTypedScript => SelectedTypedScript is { } script && script.Path != CSharpScripts.BundledInvDb;

    public bool CanRunLichScript => SelectedLichScript is not null && IsThroughLich;

    public bool CanUpdateLichScript => SelectedLichScript is { CanUpdate: true } && IsThroughLich && !IsUpdatingAll;

    /// <summary>What the Scripts page last did, or why its buttons are off.</summary>
    public string ScriptsNote
    {
        get => _scriptsNote;
        private set => SetProperty(ref _scriptsNote, value);
    }

    public bool ShowHiddenScripts
    {
        get => _showHiddenScripts;
        set
        {
            if (SetProperty(ref _showHiddenScripts, value))
            {
                AskWhatIsRunning();
            }
        }
    }

    private void InitializeScripts()
    {
        RunLichScriptCommand = new AsyncRelayCommand(async () =>
        {
            if (SelectedLichScript is { } script && IsThroughLich)
            {
                CloseProfileOverlay();
                await SendRawCommandAsync($";{script.Name}", appendLocalEcho: true);
            }
        });
        UpdateLichScriptCommand = new AsyncRelayCommand(UpdateLichScriptAsync);
        InitializeUpdateAll();
        EditScriptCommand = new RelayCommand(() =>
        {
            if ((ShowTypedScripts ? SelectedTypedScript?.Path : SelectedLichScript?.Path) is { } path)
            {
                if (path == CSharpScripts.BundledInvDb)
                {
                    // The install folder may be read-only. Edit a private override instead.
                    path = CSharpScripts.PathFor("invdb");
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        if (!File.Exists(path)) File.Copy(CSharpScripts.BundledInvDb, path);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        ScriptsNote = $"Could not create a personal copy of #invdb: {ex.Message}";
                        return;
                    }

                    FilterScripts();
                    SelectedTypedScript = TypedScriptList.FirstOrDefault(script => script.Path == path);
                }
                EditorRequested?.Invoke(path);
            }
        });
        RefreshScriptsCommand = new RelayCommand(LoadScripts);
        DeleteTypedScriptCommand = new RelayCommand(DeleteTypedScript);
        DeleteLichScriptCommand = new RelayCommand(() =>
        {
            IsAddingScript = false;
            Deleting = SelectedLichScript;
        });
        ConfirmDeleteLichScriptCommand = new RelayCommand(DeleteLichScript);
        CancelDeleteLichScriptCommand = new RelayCommand(() => Deleting = null);
        ShowLichScriptsCommand = new RelayCommand(() => ShowTypedScripts = false);
        ShowTypedScriptsCommand = new RelayCommand(() => ShowTypedScripts = true);
        ShowRunningScriptsCommand = new RelayCommand(() => PanelRequested?.Invoke("running"));
    }

    private void OnScriptButtonsChanged()
    {
        OnPropertyChanged(nameof(CanEditScript));
        OnPropertyChanged(nameof(CanDeleteTypedScript));
        OnPropertyChanged(nameof(CanRunLichScript));
        OnPropertyChanged(nameof(CanRunTypedScript));
        OnPropertyChanged(nameof(CanUpdateLichScript));
        OnPropertyChanged(nameof(IsThroughLich));
        OnPropertyChanged(nameof(HasLich));
    }

    // ---- the lists ------------------------------------------------------------------------

    public void LoadScripts()
    {
        _lichScripts.Clear();
        ScriptsNote = IsUpdatingAll ? ScriptsNote : IsThroughLich ? string.Empty : "Run and Update need a character logged in through Lich. Edit always works.";
        try
        {
            if (LichScriptsFolder is { } folder && Directory.Exists(folder))
            {
                _lichScripts.AddRange(LichScripts.List(folder));
            }
            else if (HasLich)
            {
                ScriptsNote = "Could not find Lich's scripts folder.";
            }
            else
            {
                ScriptsNote = string.Empty;
                ShowTypedScripts = true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ScriptsNote = $"Could not read the scripts folder: {ex.Message}";
        }

        FilterScripts();
        OnScriptButtonsChanged();
    }

    private void FilterScripts()
    {
        var filter = ScriptFilter.Trim();
        var (lich, typed) = (SelectedLichScript?.Path, SelectedTypedScript?.Path);
        LichScriptList.Clear();
        foreach (var script in _lichScripts.Where(script => script.Matches(filter)))
        {
            LichScriptList.Add(script);
        }

        TypedScriptList.Clear();
        foreach (var script in CSharpScripts.List().Concat(TypedScripts.List()).Where(script =>
                     script.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || script.About.Contains(filter, StringComparison.OrdinalIgnoreCase)))
        {
            TypedScriptList.Add(script);
        }

        SelectedLichScript = LichScriptList.FirstOrDefault(script => script.Path == lich);
        SelectedTypedScript = TypedScriptList.FirstOrDefault(script => script.Path == typed);
    }

    private async Task UpdateLichScriptAsync()
    {
        if (SelectedLichScript is not { CanUpdate: true } script || !IsThroughLich || LichScriptsFolder is not { } folder)
        {
            return;
        }

        try
        {
            LichScripts.BackUp(script.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ScriptsNote = $"Not updated: could not back up {script.Name} first. {ex.Message}";
            return;
        }

        _updating = (script.Name, DateTime.UtcNow);
        ScriptsNote = $"Updating {script.Name}...";
        await SendRawCommandAsync(LichScripts.UpdateCommand(folder, script.Name), appendLocalEcho: true);
    }

    /// <summary>Follows an update through what Lich prints about it.</summary>
    private void WatchUpdate(string text)
    {
        if (_updating is not { } update || !text.Contains(update.Name + ".lic", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (DateTime.UtcNow - update.At > TimeSpan.FromMinutes(3))
        {
            _updating = null;
        }
        else if (text.Contains("is not available via lich5-update", StringComparison.OrdinalIgnoreCase))
        {
            // Not one of Lich's core scripts, so try the public repository.
            ScriptsNote = $"{update.Name} is not a core script. Trying the script repository...";
            _ = SendRawCommandAsync(LichScripts.RepositoryCommand(update.Name), appendLocalEcho: true);
        }
        else if (!text.StartsWith("download ", StringComparison.Ordinal) && !text.StartsWith("Error updating", StringComparison.Ordinal) && !text.StartsWith("The existing", StringComparison.Ordinal))
        {
            LoadScripts();
            ScriptsNote = text.Trim();
        }
    }

    /// <summary>The Lich script that is about to be deleted, once you say yes.</summary>
    private LichScriptFile? Deleting
    {
        get => _deleting;
        set
        {
            _deleting = value;
            OnPropertyChanged(nameof(IsDeletingLichScript));
            OnPropertyChanged(nameof(DeleteQuestion));
            OnPropertyChanged(nameof(DeleteDetails));
        }
    }

    public bool IsDeletingLichScript => Deleting is not null;

    public string DeleteQuestion => $"Delete {Deleting?.Name}.lic?";

    public string DeleteDetails => Deleting is not { } script ? string.Empty
        : $"{script.Path}\nA copy is kept in {Path.Combine(AppPaths.Root, "script-backups")}." +
          (_lichRunning.Exists(running => running.Name.Equals(script.Name, StringComparison.OrdinalIgnoreCase)) ? " It is running now and goes on until it is stopped." : string.Empty);

    private void DeleteLichScript()
    {
        if (Deleting is not { } script)
        {
            return;
        }

        Deleting = null;
        try
        {
            var copy = LichScripts.BackUp(script.Path);
            File.Delete(script.Path);
            LoadScripts();
            ScriptsNote = $"Deleted {script.Name}.lic. A copy is in {copy}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ScriptsNote = $"Could not delete {script.Name}.lic: {ex.Message}";
        }
    }

    private void DeleteTypedScript()
    {
        if (!CanDeleteTypedScript || SelectedTypedScript is not { } script)
        {
            return;
        }

        try
        {
            LichScripts.BackUp(script.Path);
            File.Delete(script.Path);
            FilterScripts();
            ScriptsNote = $"Deleted {script.Display}. A copy is in {Path.Combine(AppPaths.Root, "script-backups")}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ScriptsNote = $"Could not delete {script.Display}: {ex.Message}";
        }
    }

    // ---- what is running ------------------------------------------------------------------

    /// <summary>Called by the panel as it comes and goes; Lich is only asked while someone is looking.</summary>
    public void WatchRunningScripts(bool watch)
    {
        _runningWatchers += watch ? 1 : -1;
        _runningTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) =>
        {
            AskWhatIsRunning();

            // Lich says nothing when a script starts or stops quietly.
            if (DateTime.UtcNow - _hiddenAskedAt > ListWait)
            {
                AskForHidden();
            }
        });
        if (_runningWatchers > 0)
        {
            _runningTimer.Start();
            AskWhatIsRunning();
            AskForHidden();
        }
        else
        {
            _runningTimer.Stop();
        }
    }

    private void AskWhatIsRunning()
    {
        if (!IsThroughLich)
        {
            _listPending = false;
            _lichRunning = [];
            ShowRunning();
            return;
        }

        if (_scriptFeed is { } feed && !ShowHiddenScripts)
        {
            _listPending = false;
            _lichRunning = feed;
            ShowRunning();
            return;
        }

        if (_runningWatchers > 0 && (!_listPending || DateTime.UtcNow - _listAskedAt > ListWait))
        {
            _listPending = true;
            _listAskedAt = DateTime.UtcNow;
            _ = SendRawCommandAsync(ShowHiddenScripts ? ";listall" : ";list", appendLocalEcho: false);
        }
    }

    /// <summary>Lich's own feed: "go2:0,bigshot:1", where 1 is paused. It leaves hidden scripts out.</summary>
    private void OnScriptList(string list)
    {
        _scriptFeed = list.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(item => item.Split(':'))
            .Select(parts => new RunningScript(Uri.UnescapeDataString(parts[0]), parts.Length > 1 && parts[1] == "1", false))
            .ToList();
        AskWhatIsRunning();
        AskForHidden();
    }

    /// <summary>Reads Lich's own messages. True hides the line: it answers a question the panel asked.</summary>
    private bool TakeLichLine(string text)
    {
        if (!text.StartsWith(LichPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        if (TakeLichAnswer(text))
        {
            return true;
        }

        var rest = text[LichPrefix.Length..].Trim();
        if (TakeLichVersion(rest))
        {
            return true;
        }

        if (_listPending && ReadScriptNames(rest) is { } names)
        {
            _listPending = false;
            _lichRunning = names;
            ShowRunning();
            return true;
        }

        if (_hiddenPending && ReadScriptNames(rest) is { } every)
        {
            _hiddenPending = false;
            _everyScript = every.Select(script => script.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            RunningScriptsChanged?.Invoke();
            return true;
        }

        if (!_listPending && LifecycleLine().IsMatch(rest))
        {
            AskWhatIsRunning();
            AskForHidden();
        }

        return false;
    }

    /// <summary>
    /// Lich's feed leaves out scripts that hide themselves. If a Script Control button is for one the feed does not
    /// have, asks for the whole list, out of sight.
    /// </summary>
    private void AskForHidden()
    {
        if (_scriptFeed is not { } feed || _listPending || !IsThroughLich || (_hiddenPending && DateTime.UtcNow - _hiddenAskedAt < ListWait) ||
            !OpenButtons().Any(button => button is { IsScript: true, Command.Length: > 0 } && button.Command[0] is not ('.' or '#') && !feed.Exists(script => IsNamed(script, button.Command))))
        {
            return;
        }

        _hiddenPending = true;
        _hiddenAskedAt = DateTime.UtcNow;
        _ = SendRawCommandAsync(";listall", appendLocalEcho: false);
    }

    /// <summary>"bigshot quick" is the script bigshot; ".loot" is Ironmantle's own script loot.</summary>
    private static bool IsNamed(RunningScript script, string text) => script.Display.Equals(NameIn(text), StringComparison.OrdinalIgnoreCase);

    private static string NameIn(string text) => text.Split(' ', 2)[0];

    /// <summary>What a script is called, from what somebody typed: Lich's ; in front is not part of it.</summary>
    public static string ScriptNamed(string typed) => typed.Trim().TrimStart(';').Trim();

    /// <summary>The name and the parameters in what a Script Control button holds: "bigshot quick" is bigshot with quick.</summary>
    public static (string Name, string Parameters) SplitScript(string text) => (NameIn(text), text[NameIn(text).Length..].Trim());

    public bool IsScriptRunning(string text) =>
        text.Length > 0 && (RunningScripts.Any(script => IsNamed(script, text)) || (IsThroughLich && _everyScript.Contains(NameIn(text))));

    /// <summary>Starts a script, or stops it if it is running.</summary>
    public async Task ToggleScriptAsync(string text)
    {
        if (text.StartsWith('.'))
        {
            if (IsScriptRunning(text))
            {
                StopTypedScript();
            }
            else
            {
                StartTypedScript(text[1..]);
            }

            return;
        }

        if (text.StartsWith('#'))
        {
            RunCSharpCommand(IsScriptRunning(text) ? "kill " + NameIn(text) : text[1..]);
            return;
        }

        if (!IsThroughLich)
        {
            AppendLines(FeedLines, WarningBrush, $"{NameIn(text)} is a Lich script. Sign in through Lich to use it.");
            return;
        }

        var (name, parameters) = SplitScript(text);
        await SendRawCommandAsync(LichScripts.ToggleCommand(name, parameters), appendLocalEcho: false);
    }

    private static List<RunningScript>? ReadScriptNames(string text)
    {
        if (text == "no active scripts")
        {
            return [];
        }

        // Every other message from Lich is a sentence, or has a colon in it.
        if (text.EndsWith('.') || text.EndsWith('!') || text.Contains(':') || (text.EndsWith(')') && !text.EndsWith("(paused)", StringComparison.Ordinal)))
        {
            return null;
        }

        return text.Split(", ").Select(item => item.EndsWith(" (paused)", StringComparison.Ordinal)
            ? new RunningScript(item[..^9], true, false)
            : new RunningScript(item, false, false)).ToList();
    }

    private void ShowRunning()
    {
        var now = new List<RunningScript>();
        if (_typedScript is { } typed)
        {
            now.Add(new RunningScript(typed.Name, typed.IsPaused, true));
        }

        now.AddRange(_csharp.Select(script => new RunningScript(script.Name, false, false, true)));
        now.AddRange(_lichRunning);
        if (!now.SequenceEqual(RunningScripts))
        {
            RunningScripts.Clear();
            foreach (var script in now)
            {
                RunningScripts.Add(script);
            }
        }

        RunningScriptsChanged?.Invoke();
    }

    /// <summary>Walks to a room with Lich's go2 script, which may ask first before a long trip.</summary>
    public void TravelTo(long room, string title)
    {
        if (!IsThroughLich)
        {
            AppendLines(FeedLines, WarningBrush, "Walking by map uses Lich's go2 script. Sign in through Lich to use it.");
            return;
        }

        Echo($";go2 {room}" + (title.Length > 0 ? $" ({title})" : string.Empty));
        _ = SendRawCommandAsync(LichScripts.TravelCommand(room), appendLocalEcho: false);
    }

    public void SetMapTravel(bool on)
    {
        Hud.MapTravel = on;
        QueueHudSave();
    }

    public void KillScript(RunningScript script)
    {
        if (script.IsCSharp)
        {
            _csharp.Where(running => running.Name == script.Name).ToList().ForEach(StopCSharpScript);
            return;
        }

        if (script.IsTyped)
        {
            StopTypedScript();
            return;
        }

        _ = SendRawCommandAsync($";kill {script.Name}", appendLocalEcho: false);
    }

    public void RestartScript(RunningScript script)
    {
        if (!script.CanRestart)
        {
            return;
        }

        if (script.IsCSharp)
        {
            StartCSharpScript(script.Name, _csharp.Find(running => running.Name == script.Name)?.Arguments ?? string.Empty);
        }
        else if (!script.IsTyped)
        {
            _ = SendRawCommandAsync(LichScripts.RestartCommand(script.Name), appendLocalEcho: false);
        }
        else if (_typedScript is { } typed)
        {
            StartTypedScript($"{typed.Name} {typed.Arguments}".TrimEnd());
        }
    }

    // ---- .name scripts --------------------------------------------------------------------

    /// <summary>Sends a command from the player: typed, on a key or on a button. Aliases count here and nowhere else.</summary>
    public async Task SubmitAsync(string command)
    {
        foreach (var line in ExpandAlias(command))
        {
            await RunCommandAsync(line, playerCommand: true);
        }
    }

    /// <summary>Sends a command as it is. ".name" and "#name" start a script here, and "!im" goes to your other characters.</summary>
    private async Task RunCommandAsync(string command, bool playerCommand = false)
    {
        if (command.Length > 1 && command[0] == '.' && char.IsLetterOrDigit(command[1]))
        {
            StartTypedScript(command[1..]);
            return;
        }

        if (IsCSharpCommand(command))
        {
            RunCSharpCommand(command[1..]);
            return;
        }

        if (command.StartsWith(ImPrefix, StringComparison.OrdinalIgnoreCase) && (command.Length == ImPrefix.Length || command[ImPrefix.Length] == ' '))
        {
            RunImCommand(command[ImPrefix.Length..].Trim(), playerCommand);
            return;
        }

        // Both typed scripts and C# scripts call this method too. Only the player's game lines
        // (including those addressed here by !im) get variables, after all routing decisions.
        if (playerCommand)
        {
            try
            {
                command = CommandVariables.Expand(VariableCharacter, command);
            }
            catch (Exception ex) when (IsVariableError(ex))
            {
                Im($"Command not sent. Could not expand variables: {ex.Message}");
                return;
            }
        }

        await SendRawCommandAsync(command, appendLocalEcho: true);
    }

    public bool HasTypedScript => _typedScript is not null;

    private void StartTypedScript(string commandLine)
    {
        var parts = commandLine.Split(' ', 2, StringSplitOptions.TrimEntries);
        if (TypedScripts.Find(parts[0]) is not { } path)
        {
            AppendLines(FeedLines, WarningBrush, $"There is no .{parts[0]} script. Add one on the Scripts page, or bring yours in with Menu > Import > Wrayth.");
            return;
        }

        if (_client?.IsConnected != true)
        {
            AppendLines(FeedLines, WarningBrush, $"Not connected, so .{parts[0]} was not started.");
            return;
        }

        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppendLines(FeedLines, WarningBrush, $"Could not read .{parts[0]}: {ex.Message}");
            return;
        }

        // One at a time, as in Wrayth.
        StopTypedScript();
        var variables = TypedScripts.LoadVariables();
        var before = new Dictionary<string, string>(variables, variables.Comparer);
        var runner = new TypedScriptRunner(Path.GetFileNameWithoutExtension(path), text, parts.ElementAtOrDefault(1) ?? string.Empty, variables, this);
        _typedScript = runner;
        AppendLines(FeedLines, ScriptAccentBrush, $"[.{runner.Name} started. Esc stops it, Shift+Esc pauses.]");
        ShowRunning();
        _ = FinishAsync();

        async Task FinishAsync()
        {
            var outcome = "stopped";
            try
            {
                outcome = await runner.RunAsync() ? "finished" : "stopped";
            }
            catch (Exception ex)
            {
                outcome = $"failed: {ex.Message}";
            }

            AppendLines(FeedLines, ScriptAccentBrush, $"[.{runner.Name} {outcome}.]");
            if (ReferenceEquals(_typedScript, runner))
            {
                _typedScript = null;
            }

            if (variables.Count != before.Count || variables.Any(pair => before.GetValueOrDefault(pair.Key) != pair.Value))
            {
                try
                {
                    TypedScripts.SaveVariables(variables);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppendLines(StatusLines, WarningBrush, $"Could not save script variables: {ex.Message}");
                }
            }

            ShowRunning();
        }
    }

    public void StopTypedScript()
    {
        var script = _typedScript;
        _typedScript = null;
        script?.Stop();
        ShowRunning();
    }

    public void PauseTypedScript()
    {
        if (_typedScript is { } script)
        {
            script.TogglePause();
            AppendLines(FeedLines, ScriptAccentBrush, $"[.{script.Name} {(script.IsPaused ? "paused" : "resumed")}.]");
            ShowRunning();
        }
    }

    DateTime IScriptHost.RoundtimeEnds => Game.RoundtimeEnds;

    Task IScriptHost.SendAsync(string command) => RunCommandAsync(command);

    void IScriptHost.Echo(string text) => AppendLines(FeedLines, ScriptAccentBrush, text);

    void IScriptHost.Warn(string text) => AppendLines(FeedLines, WarningBrush, text);

    void IScriptHost.Chain(string command) => Dispatcher.UIThread.Post(() => StartTypedScript(command[1..]));

    void IScriptHost.AddHighlight(HighlightRule rule) => _highlighter.AddTemporary(rule);

    void IScriptHost.RemoveHighlight(string text) => _highlighter.RemoveTemporary(text);

    [GeneratedRegex(@" (active|has exited|paused|unpaused)\.$| was killed\.")]
    private static partial Regex LifecycleLine();
}
