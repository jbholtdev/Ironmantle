using System;

namespace Ironmantle.Services;

/// <summary>How far along a bounty is. Total is 0 when there is nothing to count. Listed says the total is the game's own.</summary>
public sealed record BountyProgress(Bounty Bounty, int Done, int Total, bool Listed);

/// <summary>
/// Counts what is done of a bounty. The game's words only say how many are left. Its list has the total;
/// until that comes, the most seen for the same task stands in.
/// </summary>
public sealed class BountyTally
{
    private string _task = string.Empty;
    private int _most;

    public BountyProgress Read(string text, Objective? listed)
    {
        var bounty = BountyReader.CatchUp(BountyReader.Read(text), listed);
        var task = bounty.Left is null ? string.Empty : $"{bounty.Kind}|{bounty.Target}|{string.Join('|', bounty.Facts)}";
        _most = task == _task ? Math.Max(_most, bounty.Left ?? 0) : bounty.Left ?? 0;
        _task = task;
        if (bounty.State == BountyState.Active && listed?.Tasks.Find(step => step.Max > 0) is { } goal && (bounty.Left ?? 0) <= goal.Max)
        {
            return new BountyProgress(bounty, Math.Max(goal.Count, goal.Max - (bounty.Left ?? goal.Max)), goal.Max, true);
        }

        return bounty.Left is { } left ? new BountyProgress(bounty, _most - left, _most, false) : new BountyProgress(bounty, 0, 0, false);
    }
}
