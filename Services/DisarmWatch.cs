using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Ironmantle.Models;

namespace Ironmantle.Services;

/// <summary>
/// Remembers what was knocked out of this character's hands and where, until it is in a hand again. A bonded
/// weapon comes back without the game saying so, which only the hands show.
/// </summary>
public sealed partial class DisarmWatch
{
    /// <summary>The game may tell of the disarm before it empties the hand. Still there after this, it never left or is back.</summary>
    private static readonly TimeSpan Leaving = TimeSpan.FromSeconds(3);

    /// <summary>The reminder about RECOVER ITEM comes right after the disarm it is about.</summary>
    private static readonly TimeSpan SameDisarm = TimeSpan.FromSeconds(2);

    private readonly List<Loss> _lost = [];
    private List<HeldItem> _before = [];

    /// <summary>What is still missing, the latest last.</summary>
    public List<GroupDisarm> Missing => _lost.Select(loss => new GroupDisarm(loss.Name, loss.RoomId, loss.At)).ToList();

    public void Forget()
    {
        _lost.Clear();
        _before = [];
    }

    /// <summary>Reads a line of the game. Links are the things it names. True if anything changed.</summary>
    public bool Read(string text, IReadOnlyList<HeldItem> links, IReadOnlyList<HeldItem> hands, string roomId, DateTime now)
    {
        // Somebody may say these words too.
        if (text.Contains('"'))
        {
            return false;
        }

        if (Back().Match(text) is { Success: true } back)
        {
            var found = Named(back.Groups[1].Value, links);
            return _lost.FindLastIndex(loss => loss.IsLike(found)) is >= 0 and var index && RemoveAt(index);
        }

        if (Knocked().Match(text) is { Success: true } knocked)
        {
            // The itchy curse empties both hands in one line: "You drop your mace and shield into the shadows!"
            var name = knocked.Groups[1].Value;
            var both = links.Where(link => link.Name.Length > 0 && name.Contains(link.Name, StringComparison.Ordinal)).DistinctBy(link => link.Id).ToList();
            foreach (var item in both.Count > 0 ? both : [Named(name, links)])
            {
                _lost.Add(new Loss(item, hands, roomId, now));
            }

            return true;
        }

        if (text.Contains("Use the RECOVER ITEM command", StringComparison.Ordinal) && !_lost.Exists(loss => now - loss.At < SameDisarm))
        {
            // A disarm in words not known here. Whatever left a hand just now is what was lost.
            var item = _before.Find(held => !hands.Any(hand => hand.Id == held.Id));
            _lost.Add(new Loss(item ?? new HeldItem(string.Empty, string.Empty, string.Empty), hands, roomId, now));
            return true;
        }

        return false;
    }

    /// <summary>Looks whether something lost is in a hand again. For now and then, not for each hand that changes. True if anything changed.</summary>
    public bool Look(IReadOnlyList<HeldItem> hands, DateTime now)
    {
        var changed = false;
        foreach (var loss in _lost.ToList())
        {
            changed |= loss.Follow(hands);
            if (loss.IsIn(hands, now) is { } back)
            {
                _lost.Remove(loss);

                // One thing in a hand makes up for one loss.
                _lost.ForEach(other => other.Kept.Add(back));
                changed = true;
            }
        }

        _before = [.. hands];
        return changed;
    }

    private bool RemoveAt(int index)
    {
        _lost.RemoveAt(index);
        return true;
    }

    private static HeldItem Named(string name, IReadOnlyList<HeldItem> links) =>
        links.FirstOrDefault(link => link.Name.Length > 0 && name.Contains(link.Name, StringComparison.Ordinal)) ?? new HeldItem(string.Empty, name.Split(' ')[^1], name);

    private sealed class Loss(HeldItem item, IReadOnlyList<HeldItem> hands, string roomId, DateTime at)
    {
        private HeldItem _item = item;

        public string Name => _item.Name;

        public string RoomId => roomId;

        public DateTime At => at;

        /// <summary>In a hand ever since, such as the other of two swords: not the lost one come back.</summary>
        public List<HeldItem> Kept { get; } = [.. hands];

        public bool IsLike(HeldItem other) => _item.Noun.Length == 0 || other.Noun.Equals(_item.Noun, StringComparison.OrdinalIgnoreCase);

        /// <summary>True if this told what was lost.</summary>
        public bool Follow(IReadOnlyList<HeldItem> now)
        {
            var left = Kept.Find(kept => !now.Any(hand => hand.Id == kept.Id));
            Kept.RemoveAll(kept => !now.Any(hand => hand.Id == kept.Id));
            if (_item.Noun.Length > 0 || left is null)
            {
                return false;
            }

            _item = left;
            return true;
        }

        /// <summary>It often comes back under a new id, so then it goes by its noun.</summary>
        public HeldItem? IsIn(IReadOnlyList<HeldItem> now, DateTime time) =>
            now.FirstOrDefault(hand => Kept.Exists(kept => kept.Id == hand.Id)
                ? hand.Id == _item.Id && time - at >= Leaving
                : _item.Noun.Length > 0 && (hand.Id == _item.Id || IsLike(hand)));
    }

    // The wording that ecleanse.lic and disarmwatch.lic go by.
    [GeneratedRegex(@"\b[Yy]ou(?:r| drop your) (?<item>[^.!]+?) (?:is knocked (?:from your grasp|to the ground)|tears free from your hands and floats|into the shadows!|strikes one of the bony protrusions on .+ wrenched out of your grasp|at .+\.\s+The weapon (?:rebounds off|strikes one of the bony protrusions).+ wrenched (?:from your hand|out of your grasp))|^The webbing entangles your (?<item>.+?), rendering it useless", RegexOptions.ExplicitCapture)]
    private static partial Regex Knocked();

    [GeneratedRegex(@"^You spy (?<item>.+) and recover it|^(?<item>.+) rises out of the shadows and flies back to your waiting hand", RegexOptions.ExplicitCapture)]
    private static partial Regex Back();
}
