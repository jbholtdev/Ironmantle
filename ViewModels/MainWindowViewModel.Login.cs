using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>Quick play characters, and choosing between Lich and a direct connection.</summary>
public partial class MainWindowViewModel
{
    private bool _throughLich;
    private Task _lichStarting = Task.CompletedTask;

    public ObservableCollection<QuickLogin> QuickLogins { get; } = [];

    public bool HasQuickLogins => QuickLogins.Count > 0;

    /// <summary>The login screen's tick box, never on without a Lich. Applies to the character cards; quick logins carry their own.</summary>
    public bool ThroughLich
    {
        get => _throughLich && !NeedsLich;
        set
        {
            if (SetProperty(ref _throughLich, value))
            {
                ChangeLoginSettings(settings => settings.ThroughLich = value);
            }
        }
    }

    /// <summary>True when Lich is not in any of the places we know, so the login screen asks for it.</summary>
    public bool NeedsLich => LichSessionLauncher.FindLich(_startupOptions.LichPath) is null;

    /// <summary>Takes the lich.rbw picked on the login screen.</summary>
    public void UseLich(string file)
    {
        if (!Path.GetFileName(file).Equals("lich.rbw", StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
        {
            StatusLine = "That is not Lich. Pick the file named lich.rbw in your Lich folder.";
            return;
        }

        try
        {
            AppPaths.PickLich(Path.GetDirectoryName(Path.GetFullPath(file))!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusLine = $"Could not save the Lich folder: {ex.Message}";
            return;
        }

        LichMapStore.Forget();
        OnPropertyChanged(nameof(NeedsLich));
        OnPropertyChanged(nameof(ThroughLich));
        LoadScripts();
        StatusLine = "Lich found.";
    }
    public IAsyncRelayCommand<QuickLogin?> PlayQuickLoginCommand { get; private set; } = null!;

    public IRelayCommand<QuickLogin?> RemoveQuickLoginCommand { get; private set; } = null!;

    public IRelayCommand<QuickLogin?> SwitchQuickLoginRouteCommand { get; private set; } = null!;

    private void InitializeLogin()
    {
        InitializeLaunchGroups();
        PlayQuickLoginCommand = new AsyncRelayCommand<QuickLogin?>(PlayQuickLoginAsync);
        RemoveQuickLoginCommand = new RelayCommand<QuickLogin?>(RemoveQuickLogin);
        SwitchQuickLoginRouteCommand = new RelayCommand<QuickLogin?>(SwitchQuickLoginRoute);
        QuickLogins.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasQuickLogins));

        var settings = LoginSettings.Load();
        _throughLich = settings.ThroughLich;
        ShowQuickLogins(settings);
    }

    private void ShowQuickLogins(LoginSettings settings)
    {
        QuickLogins.Clear();
        foreach (var quick in settings.Quick)
        {
            QuickLogins.Add(quick);
        }

        ShowLaunchGroups();
    }

    private void ChangeLoginSettings(Action<LoginSettings> change)
    {
        try
        {
            ShowQuickLogins(LoginSettings.Change(change));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppendLines(StatusLines, WarningBrush, $"Could not save the login settings: {ex.Message}");
            StatusLine = $"Could not save the login settings: {ex.Message}";
        }
    }

    private void SaveCharacterProfile(LoginCharacterInfo? character)
    {
        if (character is null)
        {
            return;
        }

        // One-click login needs the account's password on file.
        var account = AccountName.Trim().ToUpperInvariant();
        if (!SavedAccounts.Any(saved => saved.AccountName.Equals(account, StringComparison.OrdinalIgnoreCase)))
        {
            if (!TryResolvePasswordForAuth(out var password, out _))
            {
                StatusLine = "Sign in again, then save the character.";
                return;
            }

            _accountStore.Save(account, password);
            LoadSavedAccounts();
        }

        ChangeLoginSettings(settings =>
        {
            var groups = settings.Quick.Find(quick => quick.IsFor(account, character.CharacterName, character.GameCode))?.Groups ?? [];
            settings.Quick.RemoveAll(quick => quick.IsFor(account, character.CharacterName, character.GameCode));
            settings.Quick.Add(new QuickLogin
            {
                AccountName = account,
                CharacterName = character.CharacterName,
                GameCode = character.GameCode,
                GameName = character.GameName,
                ThroughLich = ThroughLich,
                Groups = groups
            });
        });
        StatusLine = $"{character.CharacterName} is saved to Quick play.";
    }

    private void RemoveQuickLogin(QuickLogin? quick)
    {
        if (quick is not null)
        {
            ChangeLoginSettings(settings => settings.Quick.RemoveAll(other => other.IsFor(quick.AccountName, quick.CharacterName, quick.GameCode)));
            StatusLine = $"{quick.CharacterName} is no longer in Quick play.";
        }
    }

    private void SwitchQuickLoginRoute(QuickLogin? quick)
    {
        if (quick is null)
        {
            return;
        }

        ChangeLoginSettings(settings =>
        {
            foreach (var match in settings.Quick.Where(other => other.IsFor(quick.AccountName, quick.CharacterName, quick.GameCode)))
            {
                match.ThroughLich = !quick.ThroughLich;
                if (quick.GroupsEdited)
                {
                    match.Groups = quick.Groups;
                }
            }
        });
    }

    private async Task PlayQuickLoginAsync(QuickLogin? quick)
    {
        if (quick is null || IsLoginBusy)
        {
            return;
        }

        ClearPassword();
        LoginCharacters.Clear();
        AccountName = quick.AccountName;
        SelectLoginCharacter(new LoginCharacterInfo { CharacterName = quick.CharacterName, GameCode = quick.GameCode, GameName = quick.GameName });
        await LaunchSessionAsync(quick.ThroughLich);
    }

    /// <summary>Logs a character in and attaches the window to it.</summary>
    private async Task ConnectAsync(string character, string gameCode, string password, bool throughLich)
    {
        LichMapStore.Use(gameCode);
        if (throughLich)
        {
            // Fail before using up a login ticket.
            if (LichSessionLauncher.FindLich(_startupOptions.LichPath) is null)
            {
                throw new InvalidOperationException("could not find Lich. Press Find Lich to show where it is, or untick \"Log in through Lich\" to play without scripts.");
            }

            if (LichSessionLauncher.FindAbandoned(character, gameCode) is int running)
            {
                await AttachLichAsync(character, running);
                return;
            }
        }

        var login = await _simuAuthClient.AuthenticateAsync(AccountName, password, character, gameCode, _lifetime.Token);
        await ResetClientAsync();
        if (throughLich)
        {
            await RunOnUiAsync(() => StatusLine = $"Starting Lich for {login.CharacterName}...");
            await StartLichAsync(login);
            return;
        }

        var client = new SimuGameClient();
        await UseLinkAsync(client, login.CharacterName, login.GameHost, login.GamePort);
        await client.ConnectAsync(login.GameHost, login.GamePort, login.LoginKey, _lifetime.Token);
    }

    private async Task StartLichAsync(SimuLaunchInfo login)
    {
        // Off the UI thread, so closing the window can wait for a half-started Lich to be stopped.
        var token = _lifetime.Token;
        var starting = Task.Run(() => LichSessionLauncher.StartAsync(login, _startupOptions.LichPath, _startupOptions.RubyPath, _startupOptions.TempDataDir, token));
        _lichStarting = starting;
        await AttachLichAsync(login.CharacterName, await starting);
    }

    private async Task AttachLichAsync(string character, int port)
    {
        var client = new LichDetachableClient();
        await UseLinkAsync(client, character, LichSessionLauncher.Host, port);
        await client.ConnectAsync(LichSessionLauncher.Host, port, _lifetime.Token);
        await RunOnUiAsync(() =>
        {
            OnScriptButtonsChanged();
            LichWindows.Watch(LichSessionLauncher.ProcessOn(port) ?? 0);
        });
    }

    internal async Task UseLinkAsync(IGameLink link, string character, string host, int port)
    {
        await ResetClientAsync();
        link.ChunkReceived += OnChunkReceived;
        link.StatusChanged += OnTransportStatusChanged;
        link.Disconnected += OnTransportDisconnected;
        _client = link;
        _connectedHost = host;
        _connectedPort = port;
        _initialLookSent = false;
        await RunOnUiAsync(() =>
        {
            ActivateCharacter(character);
            OnScriptButtonsChanged();
        });
    }
}
