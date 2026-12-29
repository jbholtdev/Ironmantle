using System;
using System.Collections.Generic;
using System.Linq;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>What was knocked out of your characters' hands, for the Group panel.</summary>
public sealed partial class MainWindowViewModel
{
    private readonly DisarmWatch _disarms = new();
    private readonly HashSet<(string Name, DateTime At)> _clearedDisarms = [];

    /// <summary>What this character has yet to get back, less what was cleared by hand in this window.</summary>
    public List<GroupDisarm> DisarmsOf(GroupMember member) => member.Disarms.Where(disarm => !_clearedDisarms.Contains((member.Name, disarm.At))).ToList();

    /// <summary>For a weapon given up, or got back in some way that never put it in a hand.</summary>
    public void ClearDisarms(GroupMember member)
    {
        _clearedDisarms.UnionWith(member.Disarms.Select(disarm => (member.Name, disarm.At)));
        GroupChanged?.Invoke();
    }

    private List<HeldItem> InHands() => new[] { Game.LeftItem, Game.RightItem }.OfType<HeldItem>().ToList();

    private void WatchDisarm(FeedLineViewModel line, DateTime now)
    {
        var links = line.Segments.OfType<FeedLinkSegmentViewModel>().Where(link => link.ObjectId is not null)
            .Select(link => new HeldItem(link.ObjectId!, link.Noun ?? string.Empty, link.Text.Trim())).ToList();
        if (_disarms.Read(string.Concat(line.Segments.Select(segment => segment.Text)), links, InHands(), Game.RoomId, now))
        {
            QueueGroupStatus();
        }
    }

    private void CheckHands(DateTime now)
    {
        if (_disarms.Look(InHands(), now))
        {
            QueueGroupStatus();
        }
    }
}
