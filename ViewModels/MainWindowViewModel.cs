using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

public sealed partial class MainWindowViewModel : ViewModelBase, IDisposable
{
    private const int MaxFeedLines = 1500;
    private static readonly IBrush PanelTextBrush = Themes.Find("#D9DFE7")!;
    private static readonly IBrush DimTextBrush = Themes.Find("#95A0AF")!;
    private static readonly IBrush LinkBrush = Brush.Parse("#7DB4FF");
    private static readonly IBrush WarningBrush = Brush.Parse("#F2CF5B");
    private static readonly IBrush PositiveBrush = Brush.Parse("#7FD694");
    private static readonly IBrush ScriptAccentBrush = Brush.Parse("#B5D8FF");
    private static readonly DebugLog GameLog = new("game-stream");

    private readonly StartupOptions _startupOptions;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _attachGate = new(1, 1);
    private readonly SimuAuthClient _simuAuthClient;
    private readonly SecureAccountStore _accountStore;

    private IGameLink? _client;
    private string? _requestedCharacterName;
    private string _requestedHost = "127.0.0.1";
    private int? _requestedPort;
    private string _characterName;
    private string _windowTitle;
    private string _profileLine;
    private string _statusLine;
    private string _commandText = string.Empty;
    private string _accountName = string.Empty;
    private string _accountPassword = string.Empty;
    private SavedAccountInfo? _selectedSavedAccount;
    private LoginCharacterInfo? _selectedLoginCharacter;
    private bool _isLoginOverlayVisible = true;
    private string? _connectedHost;
    private int? _connectedPort;
    private DateTime _nextWaitingStatusUtc = DateTime.MinValue;
    private DateTime _nextAttachFailureStatusUtc = DateTime.MinValue;
    private DateTime _nextAvailabilityStatusUtc = DateTime.MinValue;
    private bool _initialLookSent;
    private bool _disposed;

    public MainWindowViewModel()
        : this(null)
    {
    }

    public MainWindowViewModel(IReadOnlyList<string>? args)
    {
        args ??= Array.Empty<string>();
        _startupOptions = ParseStartupOptions(args);
        _requestedCharacterName = _startupOptions.CharacterName;
        _requestedHost = _startupOptions.Host;
        _requestedPort = _startupOptions.Port;
        _simuAuthClient = new SimuAuthClient();
        _accountStore = new SecureAccountStore();
        _characterName = _requestedCharacterName ?? "Ironmantle";
        _windowTitle = _characterName == "Ironmantle" ? _characterName : $"{_characterName} | Ironmantle";
        _profileLine = "Not connected.";
        _statusLine = "Pick an account to begin.";

        FeedLines = new ObservableCollection<FeedLineViewModel>();
        SavedAccounts = new ObservableCollection<SavedAccountInfo>();
        LoginCharacters = new ObservableCollection<LoginCharacterInfo>();
        StatusLines = new ObservableCollection<FeedLineViewModel>();
        SavedAccounts.CollectionChanged += OnLoginCollectionChanged;
        LoginCharacters.CollectionChanged += OnLoginCollectionChanged;

        FetchCharactersCommand = new AsyncRelayCommand(FetchCharactersAsync);
        LaunchSessionCommand = new AsyncRelayCommand(() => LaunchSessionAsync(ThroughLich));
        LoginCharacterCommand = new AsyncRelayCommand<LoginCharacterInfo?>(LoginCharacterAsync);
        SendCommandCommand = new AsyncRelayCommand(SendCommandAsync);
        RefreshSessionCommand = new AsyncRelayCommand(RefreshSessionAsync);
        LoadSavedAccountCommand = new RelayCommand(LoadSelectedSavedAccount);
        SaveAccountCommand = new RelayCommand(SaveCurrentAccount);
        ForgetAccountCommand = new RelayCommand(ForgetSelectedSavedAccount);
        RemoveLoginCharacterCommand = new RelayCommand<LoginCharacterInfo?>(RemoveLoginCharacter);
        UseSavedAccountCommand = new RelayCommand<SavedAccountInfo?>(UseSavedAccount);
        ForgetSavedAccountCommand = new RelayCommand<SavedAccountInfo?>(ForgetSavedAccount);
        SaveCharacterProfileCommand = new RelayCommand<LoginCharacterInfo?>(SaveCharacterProfile);
        OpenAccountCommand = new AsyncRelayCommand<SavedAccountInfo?>(OpenAccountAsync);
        InitializeProfileShell();
        InitializeHud();
        InitializeGroup();
        InitializeAssist();
        InitializeCSharp();
        InitializeLogin();
        InitializeAlerts();
        LoadSavedAccounts();

        if (_startupOptions.AutoLaunch)
        {
            _ = LaunchSessionAsync(ThroughLich);
        }
        else
        {
            PlayRequestedQuickLogin(args);
        }
    }

    public string CharacterName
    {
        get => _characterName;
        private set
        {
            if (SetProperty(ref _characterName, value))
            {
                WindowTitle = value == "Ironmantle" ? value : $"{value} | Ironmantle";
            }
        }
    }

    public string WindowTitle
    {
        get => _windowTitle;
        private set => SetProperty(ref _windowTitle, value);
    }

    public string ProfileLine
    {
        get => _profileLine;
        private set => SetProperty(ref _profileLine, value);
    }

    public string StatusLine
    {
        get => _statusLine;
        private set => SetProperty(ref _statusLine, value);
    }

    public string CommandText
    {
        get => _commandText;
        set => SetProperty(ref _commandText, value);
    }

    public string AccountName
    {
        get => _accountName;
        set => SetProperty(ref _accountName, value);
    }

    public string AccountPassword
    {
        get => _accountPassword;
        set => SetProperty(ref _accountPassword, value);
    }

    public SavedAccountInfo? SelectedSavedAccount
    {
        get => _selectedSavedAccount;
        set
        {
            if (SetProperty(ref _selectedSavedAccount, value))
            {
                OnPropertyChanged(nameof(HasSelectedSavedAccount));
            }
        }
    }

    public LoginCharacterInfo? SelectedLoginCharacter
    {
        get => _selectedLoginCharacter;
        set
        {
            if (SetProperty(ref _selectedLoginCharacter, value))
            {
                OnPropertyChanged(nameof(HasSelectedLoginCharacter));
            }
        }
    }

    public bool IsLoginOverlayVisible
    {
        get => _isLoginOverlayVisible;
        private set
        {
            if (SetProperty(ref _isLoginOverlayVisible, value) && !value)
            {
                CanLeaveLogin = true;
                OnPropertyChanged(nameof(CanLeaveLogin));
            }
        }
    }

    /// <summary>There is a game behind the login screen to go back to, or to read after a lost connection.</summary>
    public bool CanLeaveLogin { get; private set; }

    public bool HasSavedAccounts => SavedAccounts.Count > 0;

    public bool HasNoSavedAccounts => !HasSavedAccounts;

    public bool HasSelectedSavedAccount => SelectedSavedAccount is not null;

    public bool HasLoginCharacters => LoginCharacters.Count > 0;

    public bool HasNoLoginCharacters => !HasLoginCharacters;

    public bool HasSelectedLoginCharacter => SelectedLoginCharacter is not null;

    public ObservableCollection<FeedLineViewModel> FeedLines { get; }

    public ObservableCollection<SavedAccountInfo> SavedAccounts { get; }

    public ObservableCollection<LoginCharacterInfo> LoginCharacters { get; }

    public ObservableCollection<FeedLineViewModel> StatusLines { get; }

    public IAsyncRelayCommand FetchCharactersCommand { get; }

    public IAsyncRelayCommand LaunchSessionCommand { get; }

    public IAsyncRelayCommand<LoginCharacterInfo?> LoginCharacterCommand { get; }

    public IAsyncRelayCommand SendCommandCommand { get; }

    public IAsyncRelayCommand RefreshSessionCommand { get; }

    public IRelayCommand LoadSavedAccountCommand { get; }

    public IRelayCommand SaveAccountCommand { get; }

    public IRelayCommand ForgetAccountCommand { get; }

    public IRelayCommand<SavedAccountInfo?> UseSavedAccountCommand { get; }

    public IRelayCommand<SavedAccountInfo?> ForgetSavedAccountCommand { get; }

    public IRelayCommand<LoginCharacterInfo?> SaveCharacterProfileCommand { get; }

    public IRelayCommand<LoginCharacterInfo?> RemoveLoginCharacterCommand { get; }

    /// <summary>Loads a saved account and fetches its characters in one step.</summary>
    public IAsyncRelayCommand<SavedAccountInfo?> OpenAccountCommand { get; }

    private void LoadSavedAccounts()
    {
        SavedAccounts.Clear();
        foreach (var account in _accountStore.ListAccounts())
        {
            SavedAccounts.Add(account);
        }

        SelectedSavedAccount = SavedAccounts.FirstOrDefault(saved =>
            saved.AccountName.Equals(AccountName, StringComparison.OrdinalIgnoreCase))
            ?? SavedAccounts.FirstOrDefault();
    }

    private void OnLoginCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (ReferenceEquals(sender, SavedAccounts))
        {
            OnPropertyChanged(nameof(HasSavedAccounts));
            OnPropertyChanged(nameof(HasNoSavedAccounts));
            return;
        }

        if (ReferenceEquals(sender, LoginCharacters))
        {
            OnPropertyChanged(nameof(HasLoginCharacters));
            OnPropertyChanged(nameof(HasNoLoginCharacters));
        }
    }

    private void LoadSelectedSavedAccount()
    {
        UseSavedAccount(SelectedSavedAccount);
    }

    private void SaveCurrentAccount()
    {
        if (string.IsNullOrWhiteSpace(AccountName) || string.IsNullOrWhiteSpace(AccountPassword))
        {
            AppendLines(StatusLines, WarningBrush, "Enter account and password before saving.");
            StatusLine = "Account and password are required to save credentials.";
            return;
        }

        _accountStore.Save(AccountName, AccountPassword);
        LoadSavedAccounts();
        SelectedSavedAccount = SavedAccounts.FirstOrDefault(saved =>
            saved.AccountName.Equals(AccountName.Trim(), StringComparison.OrdinalIgnoreCase));
        AppendLines(StatusLines, PositiveBrush, $"Saved credentials for {AccountName.Trim().ToUpperInvariant()} using local machine-bound encryption.");
        StatusLine = $"Saved credentials for {AccountName.Trim().ToUpperInvariant()}.";
    }

    private void ForgetSelectedSavedAccount()
    {
        ForgetSavedAccount(SelectedSavedAccount);
    }

    private void UseSavedAccount(SavedAccountInfo? savedAccount)
    {
        if (savedAccount is null)
        {
            AppendLines(StatusLines, WarningBrush, "Select a saved account first.");
            StatusLine = "Select a saved account first.";
            return;
        }

        if (!TryLoadSavedPassword(savedAccount, out var password))
        {
            return;
        }

        SelectedSavedAccount = savedAccount;
        AccountName = savedAccount.AccountName;
        AccountPassword = password;
        AppendLines(StatusLines, PositiveBrush, $"Loaded saved credentials for {savedAccount.AccountName}.");
        StatusLine = $"Loaded saved credentials for {savedAccount.AccountName}.";
    }

    private void ForgetSavedAccount(SavedAccountInfo? savedAccount)
    {
        if (savedAccount is null)
        {
            AppendLines(StatusLines, WarningBrush, "Select a saved account to remove.");
            StatusLine = "Select a saved account to remove.";
            return;
        }

        var accountName = savedAccount.AccountName;
        if (_accountStore.Remove(accountName))
        {
            LoadSavedAccounts();
            ChangeLoginSettings(settings => settings.Quick.RemoveAll(quick => quick.AccountName.Equals(accountName, StringComparison.OrdinalIgnoreCase)));
            if (AccountName.Equals(accountName, StringComparison.OrdinalIgnoreCase))
            {
                ClearPassword();
            }

            AppendLines(StatusLines, PositiveBrush, $"Removed saved credentials for {accountName}.");
            StatusLine = $"Removed saved credentials for {accountName}.";
            return;
        }

        AppendLines(StatusLines, WarningBrush, $"No saved credentials found for {accountName}.");
        StatusLine = $"No saved credentials found for {accountName}.";
    }

    private bool TryLoadSavedPassword(SavedAccountInfo savedAccount, out string password)
    {
        if (_accountStore.TryLoadPassword(savedAccount.AccountName, out password))
        {
            return true;
        }

        AppendLines(StatusLines, WarningBrush, $"Could not decrypt saved credentials for {savedAccount.AccountName}.");
        StatusLine = "Saved credentials could not be decrypted for this local machine/user context.";
        return false;
    }

    // The last login the server accepted. Kept in memory only, so picking a character
    // after signing in does not ask for the password a second time.
    private (string Account, string Password)? _acceptedLogin;

    private bool TryResolvePasswordForAuth(out string password, out bool usingSavedProfile)
    {
        if (!string.IsNullOrWhiteSpace(AccountPassword))
        {
            password = AccountPassword;
            usingSavedProfile = false;
            return true;
        }

        var normalizedAccount = AccountName.Trim();
        if (string.IsNullOrWhiteSpace(normalizedAccount))
        {
            password = string.Empty;
            usingSavedProfile = false;
            return false;
        }

        if (_acceptedLogin is { } accepted && accepted.Account.Equals(normalizedAccount, StringComparison.OrdinalIgnoreCase))
        {
            password = accepted.Password;
            usingSavedProfile = false;
            return true;
        }

        var savedAccount =
            SelectedSavedAccount is not null &&
            SelectedSavedAccount.AccountName.Equals(normalizedAccount, StringComparison.OrdinalIgnoreCase)
                ? SelectedSavedAccount
                : SavedAccounts.FirstOrDefault(saved =>
                    saved.AccountName.Equals(normalizedAccount, StringComparison.OrdinalIgnoreCase));

        if (savedAccount is not null && TryLoadSavedPassword(savedAccount, out password))
        {
            usingSavedProfile = true;
            return true;
        }

        password = string.Empty;
        usingSavedProfile = false;
        return false;
    }

    private async Task FetchCharactersAsync()
    {
        if (string.IsNullOrWhiteSpace(AccountName))
        {
            AppendLines(StatusLines, WarningBrush, "Enter an account name or choose a saved profile first.");
            StatusLine = "Account name is required.";
            return;
        }

        if (!TryResolvePasswordForAuth(out var authPassword, out var usingSavedProfile))
        {
            AppendLines(StatusLines, WarningBrush, "Enter a password or choose a saved profile first.");
            StatusLine = "Password or saved profile is required.";
            return;
        }

        try
        {
            IsLoginBusy = true;
            StatusLine = $"Signing in to {AccountName.Trim().ToUpperInvariant()}...";
            var characters = await _simuAuthClient.ListCharactersAsync(AccountName, authPassword, _lifetime.Token);

            await RunOnUiAsync(() =>
            {
                _acceptedLogin = (AccountName.Trim(), authPassword);
                LoginCharacters.Clear();
                foreach (var character in characters)
                {
                    LoginCharacters.Add(character);
                }

                SelectedLoginCharacter = LoginCharacters.FirstOrDefault(character =>
                    string.Equals(character.CharacterName, _requestedCharacterName, StringComparison.OrdinalIgnoreCase));

                if (SelectedLoginCharacter is not null)
                {
                    _requestedCharacterName = SelectedLoginCharacter.CharacterName;
                    CharacterName = SelectedLoginCharacter.CharacterName;
                }

                if (RememberAccount && !usingSavedProfile)
                {
                    AccountPassword = authPassword;
                    SaveCurrentAccount();
                    usingSavedProfile = true;
                    RememberAccount = false;
                }

                var message = LoginCharacters.Count switch
                {
                    0 => $"{AccountName.Trim().ToUpperInvariant()} has no characters.",
                    _ => "Pick a character to play."
                };
                AppendLines(StatusLines, PositiveBrush, message);
                StatusLine = message;
            });
        }
        catch (Exception ex)
        {
            await RunOnUiAsync(() =>
            {
                _acceptedLogin = null;
                var message = $"Character lookup failed: {ex.Message}";
                AppendLines(StatusLines, WarningBrush, message);
                StatusLine = message;
            });
        }
        finally
        {
            await RunOnUiAsync(() =>
            {
                IsLoginBusy = false;
                ClearPassword();
            });
        }
    }

    private async Task LoginCharacterAsync(LoginCharacterInfo? character)
    {
        if (character is null)
        {
            AppendLines(StatusLines, WarningBrush, "Choose a character before launching.");
            StatusLine = "Choose a character before launching.";
            return;
        }

        SelectLoginCharacter(character);
        await LaunchSessionAsync(ThroughLich);
    }

    private void RemoveLoginCharacter(LoginCharacterInfo? character)
    {
        if (character is null)
        {
            return;
        }

        var removed = LoginCharacters.Remove(character);
        if (!removed)
        {
            return;
        }

        if (ReferenceEquals(SelectedLoginCharacter, character))
        {
            SelectedLoginCharacter = null;
        }

        AppendLines(StatusLines, DimTextBrush, $"Removed {character.CharacterName} from the current character list.");
        StatusLine = $"Removed {character.CharacterName} from the current character list.";
    }

    private void SelectLoginCharacter(LoginCharacterInfo character)
    {
        SelectedLoginCharacter = character;
        _requestedCharacterName = character.CharacterName;
        CharacterName = character.CharacterName;
    }

    private async Task LaunchSessionAsync(bool throughLich)
    {
        if (_disposed)
        {
            return;
        }

        var selectedCharacter = SelectedLoginCharacter;
        if (selectedCharacter is not null)
        {
            _requestedCharacterName = selectedCharacter.CharacterName;
            CharacterName = selectedCharacter.CharacterName;
        }

        var targetCharacter = selectedCharacter?.CharacterName ??
                              (string.IsNullOrWhiteSpace(_requestedCharacterName) ? CharacterName : _requestedCharacterName);

        if (LoginCharacters.Count > 0 && selectedCharacter is null)
        {
            await RunOnUiAsync(() =>
            {
                AppendLines(StatusLines, WarningBrush, "Select the character to launch. Ironmantle will not guess from the account list.");
                StatusLine = "Choose a character before launching.";
            });
            return;
        }

        if (string.IsNullOrWhiteSpace(targetCharacter) ||
            targetCharacter.Equals("Ironmantle", StringComparison.OrdinalIgnoreCase))
        {
            await RunOnUiAsync(() =>
            {
                AppendLines(StatusLines, WarningBrush, "Choose a character before launching.");
                StatusLine = "Cannot launch without a character name.";
            });
            return;
        }

        if (string.IsNullOrWhiteSpace(AccountName))
        {
            await RunOnUiAsync(() =>
            {
                AppendLines(StatusLines, WarningBrush, "Enter an account name first.");
                StatusLine = "Enter account credentials before launching.";
            });
            return;
        }

        if (!TryResolvePasswordForAuth(out var authPassword, out _))
        {
            await RunOnUiAsync(() =>
            {
                AppendLines(StatusLines, WarningBrush, "Enter a password or choose a saved account first.");
                StatusLine = "Enter a password or choose a saved profile before launching.";
            });
            return;
        }

        var targetGameCode = selectedCharacter?.GameCode ?? "GS4";

        try
        {
            await RunOnUiAsync(() =>
            {
                CharacterName = targetCharacter;
                _requestedCharacterName = targetCharacter;
                IsLoginBusy = true;
                StatusLine = $"Signing in {targetCharacter}...";
            });

            await ConnectAsync(targetCharacter, targetGameCode, authPassword, throughLich);

            await RunOnUiAsync(() =>
            {
                CharacterName = targetCharacter;
                _requestedCharacterName = targetCharacter;
                RememberSession(targetCharacter, targetGameCode, selectedCharacter?.GameName ?? "GemStone IV", throughLich);
                IsLoginOverlayVisible = false;
                UpdateProfileLine();

                var message = throughLich
                    ? $"{targetCharacter} is connected through Lich."
                    : $"{targetCharacter} is connected directly. Lich scripts are off.";
                AppendLines(StatusLines, PositiveBrush, message);
                StatusLine = message;
            });
        }
        catch (Exception ex)
        {
            await ResetClientAsync();
            _connectedHost = null;
            _connectedPort = null;

            await RunOnUiAsync(() =>
            {
                UpdateProfileLine();
                var message = $"Could not log in {targetCharacter}: {ex.Message}";
                AppendLines(StatusLines, WarningBrush, message);
                StatusLine = message;
            });
        }
        finally
        {
            await RunOnUiAsync(() =>
            {
                IsLoginBusy = false;
                ClearPassword();
            });
        }
    }

    private async Task RefreshSessionAsync()
    {
        if (_client?.IsConnected == true)
        {
            await SendRawCommandAsync("look", appendLocalEcho: false);
            StatusLine = "Requested fresh room state from the game server.";
            return;
        }

        AppendLines(StatusLines, WarningBrush, "You are not connected to the game.");
        StatusLine = "You are not connected to the game.";
    }

    private void ClearPassword()
    {
        AccountPassword = string.Empty;
    }

    private async Task ResetClientAsync()
    {
        if (_client is null)
        {
            return;
        }

        var client = _client;
        _client = null;
        client.ChunkReceived -= OnChunkReceived;
        client.StatusChanged -= OnTransportStatusChanged;
        client.Disconnected -= OnTransportDisconnected;
        await client.DisposeAsync().ConfigureAwait(false);
    }

    private void OnTransportStatusChanged(string status)
    {
        Dispatcher.UIThread.Post(() =>
        {
            AppendLines(StatusLines, DimTextBrush, status);
            StatusLine = status;
        });
    }

    private void OnTransportDisconnected()
    {
        Dispatcher.UIThread.Post(() =>
        {
            _connectedHost = null;
            _connectedPort = null;
            _initialLookSent = false;
            IsLoginOverlayVisible = true;
            StopTypedScript();
            StopCSharpScripts();
            OnScriptButtonsChanged();
            QueueGroupStatus();
            UpdateProfileLine();
            AppendLines(FeedLines, WarningBrush, "* Disconnected from the game.");
            AppendLines(StatusLines, WarningBrush, "Disconnected from the game.");
            StatusLine = "Disconnected from the game.";
            OfferReconnect();
        });
    }

    private static Task RunOnUiAsync(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }

        return Dispatcher.UIThread.InvokeAsync(action).GetTask();
    }

    private async Task SendCommandAsync()
    {
        var command = CommandText.Trim();
        if (string.IsNullOrWhiteSpace(command))
        {
            return;
        }

        CommandText = string.Empty;
        _historyAt = 0;
        if (_history.Count == 0 || _history[^1] != command)
        {
            _history.Add(command);
            if (_history.Count > MaxHistory)
            {
                _history.RemoveAt(0);
            }
        }

        await SubmitAsync(command);
    }

    private const int MaxHistory = 200;
    private readonly List<string> _history = [];

    // How many commands back you are; 0 is the line you were typing.
    private int _historyAt;
    private string _draft = string.Empty;

    /// <summary>
    /// Puts an earlier (-1) or later (1) typed command back in the command box. Going later than the line you were
    /// typing clears the box.
    /// </summary>
    public void RecallCommand(int direction)
    {
        if (_historyAt == 0 && direction > 0)
        {
            CommandText = string.Empty;
            return;
        }

        if (_historyAt == 0)
        {
            _draft = CommandText;
        }

        _historyAt = Math.Clamp(_historyAt - direction, 0, _history.Count);
        CommandText = _historyAt == 0 ? _draft : _history[^_historyAt];
    }

    private async Task RepeatCommandAsync(int back)
    {
        if (_history.Count >= back)
        {
            await SubmitAsync(_history[^back]);
        }
    }

    private async Task SendRawCommandAsync(string command, bool appendLocalEcho)
    {
        if (_client?.IsConnected != true)
        {
            AppendLines(StatusLines, WarningBrush, $"Cannot send '{command}'. You are not connected to the game.");
            StatusLine = "Cannot send command until the game connection is active.";
            return;
        }

        if (appendLocalEcho)
        {
            Echo(command);
        }

        try
        {
            await _client.SendCommandAsync(command, _lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            // Closing.
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            // The connection broke just now. Reading from it notices too, and ends the session as usual.
            AppendLines(FeedLines, WarningBrush, $"'{command}' was not sent: the connection to the game is gone.");
            StatusLine = "The connection to the game is gone.";
        }
    }

    /// <summary>Tells the player about an error that would otherwise have closed the program.</summary>
    public void NoteError(string file) =>
        AppendLines(FeedLines, WarningBrush, $"Something went wrong in Ironmantle, and it kept going. The details are in {file}");

    private void UpdateProfileLine()
    {
        if (_connectedPort is not int port)
        {
            ProfileLine = "Not connected.";
            return;
        }

        ProfileLine = $"Connected to {_connectedHost}:{port}";
    }

    /// <summary>Shows a command in the story as it is sent.</summary>
    private void Echo(string command)
    {
        FeedLines.Add(new FeedLineViewModel(string.Empty, $"> {command}", LinkBrush) { IsCommand = true });
        while (FeedLines.Count > MaxFeedLines)
        {
            FeedLines.RemoveAt(0);
        }
    }

    private static void AppendLines(ObservableCollection<FeedLineViewModel> target, IBrush brush, string text)
    {
        foreach (var rawLine in DecodeEntities(text).Split('\n'))
        {
            var line = rawLine.TrimEnd();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            target.Add(new FeedLineViewModel(string.Empty, line, brush));
            while (target.Count > MaxFeedLines)
            {
                target.RemoveAt(0);
            }
        }
    }

    private static string GetAttr(LichTag tag, string key, string defaultValue = "")
    {
        return tag.Attrs.TryGetValue(key, out var value) ? value : defaultValue;
    }

    private static double ParseDoubleAttr(LichTag tag, string key, double defaultValue)
    {
        return double.TryParse(GetAttr(tag, key), NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : defaultValue;
    }

    private static string DecodeEntities(string text)
    {
        return text
            .Replace("&gt;", ">", StringComparison.Ordinal)
            .Replace("&lt;", "<", StringComparison.Ordinal)
            .Replace("&quot;", "\"", StringComparison.Ordinal)
            .Replace("&apos;", "'", StringComparison.Ordinal)
            .Replace("&amp;", "&", StringComparison.Ordinal);
    }

    private void WriteGameChunkLog(string chunk)
    {
        if (!_logs.Troubleshooting)
        {
            return;
        }

        var escaped = chunk
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
        GameLog.Write($"len={chunk.Length} {escaped}");
    }

    private static StartupOptions ParseStartupOptions(IReadOnlyList<string> args)
    {
        string? characterName = null;
        string host = "127.0.0.1";
        int? port = null;
        var autoLaunch = false;
        string? lichPath = null;
        string? rubyPath = null;
        string? tempDataDir = null;

        for (var index = 0; index < args.Count; index++)
        {
            var arg = args[index];

            if (arg.Equals("--launch", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("--launch-if-missing", StringComparison.OrdinalIgnoreCase))
            {
                autoLaunch = true;
                continue;
            }

            if (arg.Equals("--character", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Count)
            {
                characterName = args[++index];
                continue;
            }

            if (arg.StartsWith("--character=", StringComparison.OrdinalIgnoreCase))
            {
                characterName = arg.Split('=', 2)[1];
                continue;
            }

            if (arg.Equals("--port", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Count)
            {
                if (int.TryParse(args[++index], out var parsedPort))
                {
                    port = parsedPort;
                }

                continue;
            }

            if (arg.StartsWith("--port=", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(arg.Split('=', 2)[1], out var inlinePort))
            {
                port = inlinePort;
                continue;
            }

            if (arg.Equals("--host", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Count)
            {
                host = args[++index];
                continue;
            }

            if (arg.StartsWith("--host=", StringComparison.OrdinalIgnoreCase))
            {
                host = arg.Split('=', 2)[1];
                continue;
            }

            if (arg.Equals("--lich-path", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Count)
            {
                lichPath = args[++index];
                continue;
            }

            if (arg.StartsWith("--lich-path=", StringComparison.OrdinalIgnoreCase))
            {
                lichPath = arg.Split('=', 2)[1];
                continue;
            }

            if (arg.Equals("--ruby-path", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Count)
            {
                rubyPath = args[++index];
                continue;
            }

            if (arg.StartsWith("--ruby-path=", StringComparison.OrdinalIgnoreCase))
            {
                rubyPath = arg.Split('=', 2)[1];
                continue;
            }

            if (arg.Equals("--temp-data-dir", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Count)
            {
                tempDataDir = args[++index];
                continue;
            }

            if (arg.StartsWith("--temp-data-dir=", StringComparison.OrdinalIgnoreCase))
            {
                tempDataDir = arg.Split('=', 2)[1];
                continue;
            }

            if (!arg.StartsWith('-') && string.IsNullOrWhiteSpace(characterName))
            {
                characterName = arg;
            }
        }

        return new StartupOptions(characterName, host, port, autoLaunch, lichPath, rubyPath, tempDataDir);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SaveHud();
        StopTypedScript();
        StopCSharpScripts();
        _backupTimer?.Stop();
        _lifetime.Cancel();
        _ = _group.DisposeAsync();
        _ = _scriptDoor.DisposeAsync();
        LichWindows.Dispose();
        _storyLog.Dispose();

        // Give Lich time to take the "quit" before this process ends and drops the socket.
        Task.WaitAny([Task.WhenAll(Task.Run(ResetClientAsync), _lichStarting)], TimeSpan.FromSeconds(6));
        _lifetime.Dispose();
        _attachGate.Dispose();
    }

    private sealed record StartupOptions(
        string? CharacterName,
        string Host,
        int? Port,
        bool AutoLaunch,
        string? LichPath,
        string? RubyPath,
        string? TempDataDir);

}

public sealed class FeedLineViewModel
{
    public FeedLineViewModel(string prefix, string text, IBrush foreground)
        : this(prefix, new[] { new FeedTextSegmentViewModel(text, foreground) }, foreground)
    {
    }

    public FeedLineViewModel(string prefix, IReadOnlyList<FeedSegmentViewModel> segments, IBrush foreground)
    {
        Prefix = prefix;
        Segments = segments;
        Foreground = foreground;
    }

    public string Prefix { get; }

    /// <summary>Drawn in a fixed-width font so columns line up.</summary>
    public bool Mono { get; init; }

    /// <summary>A command you sent, not something the game said.</summary>
    public bool IsCommand { get; init; }

    public bool HasPrefix => !string.IsNullOrWhiteSpace(Prefix);

    public IReadOnlyList<FeedSegmentViewModel> Segments { get; }

    public IBrush Foreground { get; }
}

public abstract class FeedSegmentViewModel
{
    protected FeedSegmentViewModel(string text, IBrush foreground)
    {
        Text = text;
        Foreground = foreground;
    }

    public string Text { get; }

    public IBrush Foreground { get; }

    /// <summary>Drawn semibold.</summary>
    public bool Strong { get; init; }

    /// <summary>Painted behind the text by a highlight.</summary>
    public IBrush? Background { get; init; }
}

public sealed class FeedTextSegmentViewModel : FeedSegmentViewModel
{
    public FeedTextSegmentViewModel(string text, IBrush foreground)
        : base(text, foreground)
    {
    }
}

public sealed class FeedLinkSegmentViewModel : FeedSegmentViewModel
{
    public FeedLinkSegmentViewModel(string text, IBrush foreground, string? objectId, string? noun, string? command)
        : base(text, foreground)
    {
        ObjectId = objectId;
        Noun = noun;
        Command = command;
    }

    public string? ObjectId { get; }

    public string? Noun { get; }

    public string? Command { get; }

    /// <summary>A web page, for links that leave the game.</summary>
    public string? Url { get; init; }
}

