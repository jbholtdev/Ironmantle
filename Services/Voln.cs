using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Ironmantle.Services;

/// <summary>
/// Favor for the next step in the Order of Voln, as worked out by players at https://gswiki.play.net/Favor.
/// The game itself only says how far along the step is, in tenths.
/// </summary>
public static partial class Voln
{
    /// <summary>The game moves the meter this many percent at a time.</summary>
    public const int Tenth = 10;

    /// <summary>The rank you have, from the task's name: "Order of Voln: Rank 25". Null for any other task.</summary>
    public static int? RankIn(string task) =>
        RankRegex().Match(task) is { Success: true } match && int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) is >= 1 and < 26 and var rank ? rank : null;

    /// <summary>What the step after this rank takes. It goes up at once when you gain a level.</summary>
    public static int StepCost(int rank, int level) => (rank * 100) + (level * level * ((rank + 2) / 3 * 5) / 3);

    /// <summary>For releasing an undead all by yourself.</summary>
    public static int Alone(int level, int undead) => Math.Max(1, ((level * undead) + 14) / 15);

    /// <summary>For being there when others release it, without doing any damage. Helping gives something between this and all of it.</summary>
    public static int Watching(int level, int undead) => Math.Max(1, ((level * undead) + 74) / 75);

    /// <summary>The most favor that can be left. The meter rounds down, so it can be up to a tenth of the step less.</summary>
    public static int Left(int cost, int percent) => (int)Math.Ceiling(cost * (100 - Math.Clamp(percent, 0, 100)) / 100.0);

    public static int Kills(int favor, int each) => (favor + each - 1) / each;

    /// <summary>The undead whose spirit this line sets free, or null.</summary>
    public static string? ReleasedIn(string line) =>
        line.Contains("white glow separates itself", StringComparison.Ordinal) && ReleaseRegex().Match(line) is { Success: true } match ? match.Groups[1].Value : null;

    // One for each tenth, 0 to 100%: the usual vision, then the one in the garden in River's Rest.
    private static readonly string[][] Visions =
    [
        ["a flower that has not yet begun to open", "a monastery built of riverstone and timber"],
        ["a baby eagle barely hatched from its egg", "a Grandmaster walking before an assembly of monks"],
        ["a butterfly drying its wings on a leaf", "a column of monks marching over a hill"],
        ["the headwaters of a mighty river", "a company of dust-covered monks sitting around campfires"],
        ["a weaver on a loom", "a single monk standing atop a hill"],
        ["twin bowls of wine", "a company of monks marching, surrounded by dry heat"],
        ["a hiker as he clears the peak of a hill", "a column of monks standing on the side of a road"],
        ["a lute, finely crafted, but missing a third of its strings", "a band of monks silhouetted against the radiant sky"],
        ["a rainbow forming as a thunder storm begins to abate", "a company of monks marching quickly down a road"],
        ["a path as it winds its way through a forest", "a great walled city and a host of undead"],
        ["a pool of clear water", "an undead host charging across a plain"]
    ];

    /// <summary>How far along the step is, from what you see when you pray in a Voln monastery. Null for any other line. See https://gswiki.play.net/Order_of_Voln.</summary>
    public static int? VisionIn(string line)
    {
        const string sees = "vision of ";
        if (!line.StartsWith("After a few moments of prayer and reflection", StringComparison.Ordinal) || line.IndexOf(sees, StringComparison.Ordinal) is not (>= 0 and var at))
        {
            return null;
        }

        var scene = line.AsSpan(at + sees.Length);
        for (var i = 0; i < Visions.Length; i++)
        {
            foreach (var start in Visions[i])
            {
                if (scene.StartsWith(start, StringComparison.Ordinal))
                {
                    return i * Tenth;
                }
            }
        }

        return null;
    }

    [GeneratedRegex(@"^Order of Voln: Rank (\d{1,2})\b")]
    private static partial Regex RankRegex();

    [GeneratedRegex(@"You hear a sound like a (?:weeping child|child weeping) as a white glow separates itself from the (.+?)(?:'s|') body")]
    private static partial Regex ReleaseRegex();
}

/// <summary>
/// Counts releases against the meter, which shows what each is really worth to you, alone or in a group.
/// Counting starts when the meter first moves: before that, nobody knows how far into a tenth you are.
/// </summary>
public sealed class VolnPace
{
    public int Rank { get; set; }

    public int Percent { get; set; }

    /// <summary>What the game's own meter said last. It can be behind what a vision showed.</summary>
    public int? Told { get; set; }

    /// <summary>The meter has moved while we watched, so Since is right.</summary>
    public bool Started { get; set; }

    /// <summary>Releases since the meter last moved.</summary>
    public int Since { get; set; }

    /// <summary>Releases in all the tenths seen from start to end.</summary>
    public int Releases { get; set; }

    public int Tenths { get; set; }

    /// <summary>The level of the last undead released. Null if not known, so an earlier hunt's level does not stay.</summary>
    public int? Undead { get; set; }

    public void Release(int? undead)
    {
        Since++;
        Undead = undead;
    }

    /// <summary>Takes what the game's meter says. The same old number again, or one still behind a vision, changes nothing. True if there is something to save.</summary>
    public bool Tell(int rank, int percent)
    {
        if (rank == Rank && percent == Told)
        {
            return false;
        }

        var catchingUp = rank == Rank && Told is { } before && percent > before && percent < Percent;
        Told = percent;
        if (!catchingUp)
        {
            Meter(rank, percent);
        }

        return true;
    }

    /// <summary>Takes what a vision showed. Nobody knows when that tenth began, so counting starts again at the next one.</summary>
    public bool See(int percent)
    {
        if (percent == Percent)
        {
            return false;
        }

        if (percent < Percent)
        {
            (Releases, Tenths) = (0, 0);
        }

        (Percent, Since, Started) = (percent, 0, false);
        return true;
    }

    /// <summary>Takes what the meter says now. True if that is news.</summary>
    public bool Meter(int rank, int percent)
    {
        if (rank == Rank && percent == Percent)
        {
            return false;
        }

        if (rank != Rank || percent < Percent)
        {
            // Another step, or a new level made this one cost more. What was counted no longer fits.
            (Started, Releases, Tenths) = (false, 0, 0);
        }
        else
        {
            if (Started && Since > 0)
            {
                Releases += Since;
                Tenths += Math.Max(1, (percent - Percent) / Voln.Tenth);
            }

            Started = true;
        }

        (Rank, Percent, Since) = (rank, percent, 0);
        return true;
    }

    /// <summary>Releases still to go at the pace seen so far. Null until a whole tenth has been counted.</summary>
    public int? ToGo()
    {
        if (Tenths == 0)
        {
            return null;
        }

        var each = (double)Releases / Tenths;
        var tenths = (100 - Percent) / (double)Voln.Tenth;
        return (int)Math.Ceiling(Math.Max((tenths * each) - Since, Math.Max(0, tenths - 1) * each));
    }
}
