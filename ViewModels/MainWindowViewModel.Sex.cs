using System;
using System.Text.RegularExpressions;

namespace Ironmantle.ViewModels;

/// <summary>
/// Picks the male or female figure for a character by asking the game's INFO once, out of sight.
/// The answer is remembered, so a figure you choose yourself afterwards stays.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private static readonly TimeSpan InfoWait = TimeSpan.FromSeconds(10);

    private DateTime? _infoAskedAt;
    private bool _readingInfo;

    /// <summary>The figure was set from what the game says.</summary>
    public event Action? FigureFound;

    private void InitializeSex() => _reader.PromptSeen += () =>
    {
        if (_readingInfo)
        {
            ForgetInfo();
        }
    };

    private void ForgetInfo() => (_infoAskedAt, _readingInfo) = (null, false);

    private void AskForSex()
    {
        if (Hud.Sex.Length == 0 && !string.IsNullOrWhiteSpace(_hudCharacter))
        {
            _infoAskedAt = DateTime.UtcNow;
            _ = SendRawCommandAsync("info", appendLocalEcho: false);
        }
    }

    /// <summary>True hides the line: it is part of the answer we asked for. An INFO you type yourself is read but shown.</summary>
    private bool TakeInfoLine(string text)
    {
        if (!_readingInfo)
        {
            if (Hud.Sex.Length > 0 || _hudCharacter is not { Length: > 0 } name || !InfoStart().IsMatch(text) || !text.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            _readingInfo = true;
        }

        if (InfoSex().Match(text) is { Success: true } sex)
        {
            Hud.Sex = Hud.Figure = sex.Groups[1].Value.ToLowerInvariant();
            QueueHudSave();
            FigureFound?.Invoke();
        }

        return _infoAskedAt is { } asked && DateTime.UtcNow - asked < InfoWait;
    }

    [GeneratedRegex(@"^\s*Name:.*\bRace:.*\bProfession:")]
    private static partial Regex InfoStart();

    [GeneratedRegex(@"^\s*Gender:\s+(Male|Female)\b")]
    private static partial Regex InfoSex();
}
