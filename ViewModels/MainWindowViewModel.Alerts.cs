using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>Getting back in after a dropped connection, and calling for attention from behind other windows.</summary>
public sealed partial class MainWindowViewModel
{
    private AlertSettings _alerts = new();
    private QuickLogin? _lastPlayed;
    private bool _canReconnect;
    private bool _wasLow;
    private bool _wasStunned;
    private bool _wasDead;

    /// <summary>Something happened that you would want to see: the reason, in a few words.</summary>
    public event Action<string>? AlertRaised;

    public IAsyncRelayCommand ReconnectCommand { get; private set; } = null!;

    /// <summary>The connection ended, and we know who was playing.</summary>
    public bool CanReconnect
    {
        get => _canReconnect;
        private set => SetProperty(ref _canReconnect, value);
    }

    public string ReconnectName => _lastPlayed?.CharacterName ?? string.Empty;

    public string ReconnectDetail => _lastPlayed?.Detail ?? string.Empty;

    public bool AlertLowHealth
    {
        get => _alerts.LowHealth;
        set => ChangeAlerts(settings => settings.LowHealth = value);
    }

    public string AlertHealthUnder
    {
        get => _alerts.HealthUnder.ToString();
        set
        {
            if (int.TryParse(value, out var percent) && percent is > 0 and < 100)
            {
                ChangeAlerts(settings => settings.HealthUnder = percent);
            }
        }
    }

    public bool AlertStunned
    {
        get => _alerts.Stunned;
        set => ChangeAlerts(settings => settings.Stunned = value);
    }

    public bool AlertDead
    {
        get => _alerts.Dead;
        set => ChangeAlerts(settings => settings.Dead = value);
    }

    public bool AlertWhisper
    {
        get => _alerts.Whisper;
        set => ChangeAlerts(settings => settings.Whisper = value);
    }

    public bool AlertDisconnected
    {
        get => _alerts.Disconnected;
        set => ChangeAlerts(settings => settings.Disconnected = value);
    }

    private void InitializeAlerts()
    {
        ReconnectCommand = new AsyncRelayCommand(() => PlayQuickLoginAsync(_lastPlayed));
        _alerts = AlertSettings.Load();
        Game.Changed += WatchHealth;
    }

    private void ChangeAlerts(Action<AlertSettings> change)
    {
        try
        {
            // Another window may have changed the rest.
            var settings = AlertSettings.Load();
            change(settings);
            settings.Save();
            _alerts = settings;
            GameSettingsNote = "Saved.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            GameSettingsNote = $"Could not save: {ex.Message}";
        }

        ShowAlerts();
    }

    private void ShowAlerts()
    {
        OnPropertyChanged(nameof(AlertLowHealth));
        OnPropertyChanged(nameof(AlertHealthUnder));
        OnPropertyChanged(nameof(AlertStunned));
        OnPropertyChanged(nameof(AlertDead));
        OnPropertyChanged(nameof(AlertWhisper));
        OnPropertyChanged(nameof(AlertDisconnected));
    }

    /// <summary>Calls out once when it starts, not again until it has passed.</summary>
    private void WatchHealth(HudTopic topics)
    {
        if ((topics & (HudTopic.Vitals | HudTopic.Status)) == 0)
        {
            return;
        }

        var dead = Game.Indicators.Contains("DEAD");
        var stunned = Game.Indicators.Contains("STUNNED");
        var low = Game.Vitals.TryGetValue("health", out var health) && health.Percent < _alerts.HealthUnder;
        var reason = dead && !_wasDead && _alerts.Dead ? "You are dead"
            : low && !_wasLow && !dead && _alerts.LowHealth ? "Your health is low"
            : stunned && !_wasStunned && !dead && _alerts.Stunned ? "You are stunned"
            : null;
        (_wasDead, _wasStunned, _wasLow) = (dead, stunned, low);
        if (reason is not null)
        {
            AlertRaised?.Invoke(reason);
        }
    }

    private void WatchWhispers(FeedLineViewModel line)
    {
        if (_alerts.Whisper && WhisperRegex().IsMatch(string.Concat(line.Segments.Select(segment => segment.Text))))
        {
            AlertRaised?.Invoke("Someone whispered to you");
        }
    }

    private void RememberSession(string character, string gameCode, string gameName, bool throughLich)
    {
        _lastPlayed = new QuickLogin { AccountName = AccountName, CharacterName = character, GameCode = gameCode, GameName = gameName, ThroughLich = throughLich };
        CanReconnect = false;
        OnPropertyChanged(nameof(ReconnectName));
        OnPropertyChanged(nameof(ReconnectDetail));
    }

    private void OfferReconnect()
    {
        CanReconnect = _lastPlayed is not null;
        if (_alerts.Disconnected)
        {
            AlertRaised?.Invoke("Disconnected from the game");
        }
    }

    // Your own say "You whisper"; anyone else's have a name in front.
    [GeneratedRegex("""^\s*(?:\(OOC\) )?(?!You )[A-Z][^",]{0,60}? whispers\b[^",]{0,60}, ?["']""")]
    private static partial Regex WhisperRegex();
}
