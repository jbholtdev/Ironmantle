using System;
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

    // The meter that was taken last, and for whom. The list is also announced when the game sent nothing new.
    private (ObjectiveTask Meter, VolnPace For)? _toldVoln;

    private void WatchRelease(string text)
    {
        if (Hud.Voln.Rank == 0)
        {
            return;
        }

        if (Voln.ReleasedIn(text) is { } undead)
        {
            Hud.Voln.Release(ArtLibrary.UndeadLevel(undead, Game.Creatures), Level, HuntingTogether());
        }
        else if (Voln.VisionIn(text) is { } percent)
        {
            Hud.Voln.See(percent, Level);
        }
        else
        {
            return;
        }

        QueueHudSave();
        Game.Touch(HudTopic.Objectives);
    }

    // You and those in your group, without the ones we know to be in another room.
    private int HuntingTogether() =>
        !Game.Indicators.Contains("JOINED") ? 1
        : 1 + Math.Max(1, _party.Count(name => GroupMembers.FirstOrDefault(member => member.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { RoomId.Length: > 0 } known || known.RoomId == Game.RoomId));

    private void OnObjectives(HudTopic topics)
    {
        if (topics.HasFlag(HudTopic.Objectives) && Game.Objectives.Find(item => item.IsSociety && Voln.RankIn(item.Name) is not null) is { } step &&
            step.Tasks.FirstOrDefault(task => task.Percent && task.Max == 100) is { } meter &&
            !(_toldVoln is { } last && ReferenceEquals(last.Meter, meter) && ReferenceEquals(last.For, Hud.Voln)))
        {
            _toldVoln = (meter, Hud.Voln);
            Hud.Voln.Tell(Voln.RankIn(step.Name)!.Value, meter.Count, Level);
            QueueHudSave();
        }
    }
}
