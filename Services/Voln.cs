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

    /// <summary>The favor that is left.</summary>
    public static int Left(int cost, double percent) => (int)Math.Ceiling(Math.Round(cost * (100 - Math.Clamp(percent, 0, 100)) / 100, 6));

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
/// Keeps the favor for the next step up to date between the times the game tells it. The game only does that when you
/// log in, so from the last number known for sure this adds what each release is worth, and the next one puts it right.
/// </summary>
public sealed class VolnPace
{
    // The least a release gives when you only watch.
    private const double WatchedShare = 0.2;

    public int Rank { get; set; }

    /// <summary>The last number known for sure, from the game or a vision. It rounds down to a tenth.</summary>
    public int Percent { get; set; }

    /// <summary>What the game's own meter said last. It can be behind what a vision showed.</summary>
    public int? Told { get; set; }

    /// <summary>Where counting started, which can be further into the tenth than Percent. Null in settings from before this was kept.</summary>
    public double? Start { get; set; }

    /// <summary>Start is right to the point: we saw the step begin.</summary>
    public bool Exact { get; set; }

    /// <summary>What the step cost when counting started, or null if your level was not known yet.</summary>
    public int? Cost { get; set; }

    /// <summary>Favor from releases since the start, all of it yours.</summary>
    public double Solo { get; set; }

    /// <summary>What releases in a group would have given if they had been all yours.</summary>
    public double Shared { get; set; }

    /// <summary>The part of those that was yours, as we think it is.</summary>
    public double SharedMine { get; set; }

    /// <summary>Your usual part in a group, learned when the game's number turned out higher or lower than ours.</summary>
    public double? Share { get; set; }

    /// <summary>Releases since the start.</summary>
    public int Since { get; set; }

    /// <summary>The level of the last undead released. Null if not known, so an earlier hunt's level does not stay.</summary>
    public int? Undead { get; set; }

    private double From => Start ?? Percent;

    private double Earned => Solo + SharedMine;

    /// <summary>Counts one release. People is how many hunt together, you included.</summary>
    public void Release(int? undead, int? level, int people)
    {
        Undead = undead;
        if (level is not { } own || Percent >= 100)
        {
            return;
        }

        if (Start is null)
        {
            Begin(Rank, Percent, Percent, exact: false, level);
        }

        Since++;
        Cost ??= Voln.StepCost(Rank, own);
        var all = Voln.Alone(own, undead ?? own);
        if (people <= 1)
        {
            Solo += all;
        }
        else
        {
            Shared += all;
            SharedMine += all * (Share ?? Math.Max(WatchedShare, 1.0 / people));
        }
    }

    /// <summary>How far along the step is by now. Never 100 before the game or a vision says so.</summary>
    public double Now(int? level)
    {
        if (Percent >= 100 || Cost is not { } cost)
        {
            return Percent >= 100 ? 100 : From;
        }

        var favor = (From * cost / 100) + Earned;
        return Math.Min(99, favor * 100 / (level is { } own ? Voln.StepCost(Rank, own) : cost));
    }

    /// <summary>Releases still to go if they are like those so far. Null until there are a few.</summary>
    public int? ToGo(int left) => Since >= 5 && Earned > 0 ? (int)Math.Ceiling(left * Since / Earned) : null;

    /// <summary>Takes a number the game just sent. One that is still behind a vision changes nothing.</summary>
    public void Tell(int rank, int percent, int? level)
    {
        var behind = rank == Rank && Told is { } before && percent >= before && percent < Percent;
        Told = percent;
        if (!behind)
        {
            Know(rank, percent, level);
        }
    }

    /// <summary>Takes what a vision showed.</summary>
    public void See(int percent, int? level) => Know(Rank, percent, level);

    // From here on this number is certain, up to the tenth it is rounded to.
    private void Know(int rank, int percent, int? level)
    {
        if (rank != Rank)
        {
            // Seen from the step before, a new one at 0 really is 0.
            Begin(rank, percent, percent, exact: percent == 0 && Rank > 0 && rank == Rank + 1, level);
            return;
        }

        var ours = Now(level);
        if (percent < 100 && Percent < 100 && ours >= percent && ours < percent + Voln.Tenth)
        {
            // It agrees, and ours says more.
            Percent = percent;
            return;
        }

        if (percent >= Percent)
        {
            Learn(percent, level);
        }

        Begin(rank, percent, percent >= 100 || ours < percent ? percent : percent + Voln.Tenth - 0.1, exact: false, level);
    }

    // What was really earned lies between two numbers. If ours is outside, our part in the group is not what we thought.
    private void Learn(int percent, int? level)
    {
        if (Shared <= 0 || Cost is not { } cost)
        {
            return;
        }

        double now = level is { } own ? Voln.StepCost(Rank, own) : cost;
        var least = (((percent * now) - ((From + (Exact ? 0 : Voln.Tenth)) * cost)) / 100) - Solo;
        var most = percent >= 100 ? double.MaxValue : ((((percent + Voln.Tenth) * now) - (From * cost)) / 100) - Solo;
        if (SharedMine < least || SharedMine > most)
        {
            Share = Math.Clamp((SharedMine < least ? least : most) / Shared, WatchedShare, 1);
        }
    }

    private void Begin(int rank, int percent, double start, bool exact, int? level)
    {
        (Rank, Percent, Start, Exact) = (rank, percent, start, exact);
        (Solo, Shared, SharedMine, Since) = (0, 0, 0, 0);
        Cost = level is { } own ? Voln.StepCost(rank, own) : null;
    }
}
