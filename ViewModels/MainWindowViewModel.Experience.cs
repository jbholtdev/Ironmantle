using System;
using System.Linq;
using System.Text.RegularExpressions;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>
/// How much experience goes to Ascension. The game only says so in the answer to ASCENSION EXP, so it is
/// remembered per character, and forgotten when the totals show it no longer holds.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private (long Regular, long Ascension)? _experience;

    public ExperienceRate ExperienceRate { get; } = new();

    private void WatchAscension(string text)
    {
        if (text.Contains("Absorption Rate:") && AbsorptionRegex().Match(text) is { Success: true } match)
        {
            SetAscensionRate(int.Parse(match.Groups[1].Value));
        }
    }

    private void OnExperience(HudTopic topics)
    {
        if ((topics & HudTopic.Experience) == 0)
        {
            return;
        }

        if (!long.TryParse(Total("exp"), out var regular) || !long.TryParse(Total("ascension_exp"), out var ascension))
        {
            _experience = null;
            ExperienceRate.Clear();
            return;
        }

        var before = _experience;
        _experience = (regular, ascension);
        ExperienceRate.Note(regular + ascension, DateTime.UtcNow);
        if (before is { } last && ((Hud.AscensionRate == 0 && ascension > last.Ascension) || (Hud.AscensionRate == 100 && regular > last.Regular)))
        {
            SetAscensionRate(null);
        }

        string? Total(string id) => Game.Experience.Find(row => row.Id == id).Text;
    }

    private void SetAscensionRate(int? rate)
    {
        if (Hud.AscensionRate != rate)
        {
            Hud.AscensionRate = rate;
            QueueHudSave();
            Game.Touch(HudTopic.Experience);
        }
    }

    [GeneratedRegex(@"^\s*Absorption Rate:\s*(\d{1,3})%")]
    private static partial Regex AbsorptionRegex();
}
