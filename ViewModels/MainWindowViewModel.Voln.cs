using System.Globalization;
using System.Linq;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>Keeps count of released undead for the Voln step in the Quests panel.</summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>Your level, from the experience the game sends. Null before that.</summary>
    public int? Level =>
        Game.Experience.Find(row => row.Id == "yourLvl").Text is { } text && int.TryParse(text.Split(' ')[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var level) && level > 0 ? level : null;

    private void WatchRelease(string text)
    {
        if (Voln.ReleasedIn(text) is { } undead && Hud.Voln.Rank > 0)
        {
            Hud.Voln.Release(ArtLibrary.UndeadLevel(undead, Game.Creatures));
            QueueHudSave();
            Game.Touch(HudTopic.Objectives);
        }
        else if (Voln.VisionIn(text) is { } percent && Hud.Voln.Rank > 0 && Hud.Voln.See(percent))
        {
            QueueHudSave();
            Game.Touch(HudTopic.Objectives);
        }
    }

    private void OnObjectives(HudTopic topics)
    {
        if (topics.HasFlag(HudTopic.Objectives) && Game.Objectives.Find(item => item.IsSociety && Voln.RankIn(item.Name) is not null) is { } step &&
            step.Tasks.FirstOrDefault(task => task.Percent && task.Max == 100) is { } meter && Hud.Voln.Tell(Voln.RankIn(step.Name)!.Value, meter.Count))
        {
            QueueHudSave();
        }
    }
}
