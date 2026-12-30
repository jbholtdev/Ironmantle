using System.Linq;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>This character's bounty, for the Quests panel and for the Group panel in every window.</summary>
public sealed partial class MainWindowViewModel
{
    private readonly BountyTally _bounty = new();

    public BountyProgress ReadBounty() => _bounty.Read(
        string.Join(' ', StreamLines("bounty").Select(line => string.Concat(line.Segments.Select(segment => segment.Text)))),
        Game.Objectives.Find(item => item.IsBounty && item.Active));

    private void InitializeBounty() => StreamLines("bounty").CollectionChanged += (_, _) => QueueGroupStatus();

    private GroupBounty? OwnBounty()
    {
        var (bounty, done, total, _) = ReadBounty();
        return bounty.State == BountyState.None ? null : new GroupBounty(bounty.State, bounty.Kind, bounty.Target, done, total);
    }

    public void SetHideBounties(bool hide)
    {
        Hud.HideBounties = hide;
        QueueHudSave();
        GroupChanged?.Invoke();
    }
}
