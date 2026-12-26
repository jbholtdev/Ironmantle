using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ironmantle.Services;

public enum BountyState
{
    None,
    Assigned,
    Active,
    Done,
    Failed
}

/// <summary>A bounty in parts. Text is what the game said, for when nothing else fits.</summary>
public sealed record Bounty(BountyState State, string Kind, string Target, int? Left, IReadOnlyList<(string Label, string Value)> Facts, string Text);

/// <summary>Reads the game's bounty text. Wording it does not know comes back whole, as the text alone.</summary>
public static class BountyReader
{
    private const string Place = @"(?:on|in|near) (?:the )?(?<area>[^.]+?)(?: (?:near|between|under) (?<town>[^.]+?))?(?: during the [^.]+)?";

    // The game's sentences, tried in order. A group's name says which line of the panel it fills.
    private static readonly (BountyState State, string Kind, string? Next, Regex Pattern)[] Known =
    [
        Make(BountyState.None, "No bounty", null, "^You are not currently assigned a task"),
        Make(BountyState.Done, "Bounty done", "Collect at the Adventurer's Guild", "^You have succeeded in your task and can return"),
        Make(BountyState.Done, "Bounty done", null, "^You succeeded in your task and should report back to (?<report>.+?)\\.$"),
        Make(BountyState.Done, "Heirloom found", null, "^You have located (?:an? |some )?(?<target>.+?) and should bring (?:it back|your find) to (?<report>.+?)\\.$"),
        Make(BountyState.Active, "Child found", "Bring the child back alive", "^You have made contact with the child you are to rescue and you must get (?:him|her) back alive to (?<report>.+?)\\.$"),
        Make(BountyState.Failed, "Bounty failed", "Report to the Adventurer's Guild", "^(?:You have failed in your task|The child you were tasked to rescue is gone)"),
        Make(BountyState.Active, "Bandits", null, $"^You have been tasked to(?: help (?<help>\\w+))? suppress (?<target>bandit) activity {Place}\\. You need to kill (?<left>\\d+)"),
        Make(BountyState.Active, "Cull", null, $"^You have been tasked to(?: help (?<help>\\w+))?(?: [^.]+? by)? suppress(?:ing)? (?<target>[^.]+?) activity {Place}\\. You need to kill (?<left>\\d+)"),
        Make(BountyState.Active, "Dangerous creature", "You have its attention: kill it", $"^You have been tasked to hunt down and kill a (?:particularly )?dangerous (?<target>[^.]+?) that has established a territory {Place}\\. You have provoked"),
        Make(BountyState.Active, "Dangerous creature", "Kill others of its kind there to draw it out", $"^You have been tasked to hunt down and kill a (?:particularly )?dangerous (?<target>[^.]+?) that has established a territory {Place}\\."),
        Make(BountyState.Active, "Heirloom", null, $"^You have been tasked to recover (?:an? |some )?(?<target>[^.]+?) that an unfortunate citizen lost after being attacked by an? (?<from>[^.]+?) {Place}\\. The heirloom can be identified by the initials (?<initials>\\w+).*?(?<how>LOOT|SEARCH)"),
        Make(BountyState.Active, "Gems", null, @"^The gem dealer in (?:(?<town>[^,]+), (?<buyer>[^,]+), )?has received orders from multiple customers requesting (?:an? |some )?(?<target>[^.]+)\. You have been tasked to retrieve (?<left>\d+)"),
        Make(BountyState.Active, "Herbs", null, @"^The .+?(?: in (?<town>[^,]+))?, (?<buyer>[^,]+), (?:aboard the (?<town>\w+) in .*? )?is working on a concoction that requires (?:an? |some |several )?(?<target>[^.]+?) found [oi]n (?:the )?(?<area>[^.]+?)(?: (?:near|under|between) [^.]+)?\. .*?retrieve (?<left>\d+)"),
        Make(BountyState.Active, "Skins", null, @"^You have been tasked to retrieve (?<left>\d+) (?<target>[^.]+?) of at least (?<quality>[^.]+?) quality for (?<buyer>.+?) in (?<town>[^.]+?)\. You can SKIN them off the corpse of an? (?<from>[^.]+?) or purchase"),
        Make(BountyState.Active, "Rescue", "Clear out creatures there until the child appears", $"^You have been tasked to rescue the young (?<target>(?:runaway|kidnapped) (?:son|daughter)) of a local citizen\\. .*?fleeing from an? (?<from>[^.]+?) {Place}\\."),
        Make(BountyState.Active, "Escort", null, @"special mission for you\. A certain client .*?Go to (?<start>[^.]+?) and WAIT for (?:him|her) to meet you there\. You must guarantee (?:his|her) safety to (?<area>[^.]+?) as soon as"),
        Make(BountyState.Assigned, "Bandits", null, "a bandit problem"),
        Make(BountyState.Assigned, "Creatures", null, "a creature problem"),
        Make(BountyState.Assigned, "Heirloom", null, "lost heirloom"),
        Make(BountyState.Assigned, "Gems", null, "local gem dealer,|the trader "),
        Make(BountyState.Assigned, "Skins", null, "local furrier|flesh merchant"),
        Make(BountyState.Assigned, "Herbs", null, "has asked for our aid"),
        Make(BountyState.Assigned, "Rescue", null, "urgently needs our help")
    ];

    private static readonly (string Group, string Label)[] Lines =
    [
        ("start", "Meet at"),
        ("area", "Where"),
        ("town", "Near"),
        ("from", "Creature"),
        ("how", "Find it"),
        ("initials", "Initials"),
        ("quality", "Quality"),
        ("buyer", "For"),
        ("help", "Helping"),
        ("report", "Report to")
    ];

    public static Bounty Read(string text)
    {
        text = Regex.Replace(text, @"\s+", " ").Trim();
        if (text.Length == 0)
        {
            return new Bounty(BountyState.None, "No bounty", string.Empty, null, [], string.Empty);
        }

        foreach (var (state, kind, next, pattern) in Known)
        {
            if (pattern.Match(text) is not { Success: true } match)
            {
                continue;
            }

            var facts = Lines
                .Where(line => match.Groups[line.Group].Success)
                .Select(line => (Label(line.Label, kind, match), Value(line.Group, match.Groups[line.Group].Value)))
                .ToList();
            if (next is not null)
            {
                facts.Add(("Next", next));
            }

            var target = match.Groups["target"].Value;
            return new Bounty(state, kind, target == "bandit" ? "bandits" : target, match.Groups["left"].Success ? int.Parse(match.Groups["left"].Value) : null, facts, text);
        }

        return new Bounty(BountyState.Assigned, "Bounty", string.Empty, null, [], text);
    }

    /// <summary>
    /// The game does not repeat its sentence for every kill, mostly not when you help with somebody else's bounty,
    /// but its list always follows. So the list wins where it is further along.
    /// </summary>
    public static Bounty CatchUp(Bounty said, Objective? listed)
    {
        if (listed is null || (said.State != BountyState.Active && said.Text.Length > 0))
        {
            return said;
        }

        if (listed.Complete)
        {
            var next = listed.Tasks.Find(step => step.Text.Length > 0)?.Text;
            return new Bounty(BountyState.Done, "Bounty done", said.Target.Length > 0 ? said.Target : listed.Name, null, next is null ? [] : [("Next", next)], next ?? said.Text);
        }

        // Listed, but not described yet.
        if (said.Text.Length == 0)
        {
            return new Bounty(BountyState.Active, "Bounty", listed.Name, null, [], string.Empty);
        }

        return said.Left is { } left && listed.Tasks.Find(step => step.Max > 0) is { } goal && left <= goal.Max && goal.Max - goal.Count < left
            ? said with { Left = goal.Max - goal.Count }
            : said;
    }

    // With no area, the town is simply where to go; for an escort the area is the end of the trip.
    private static string Label(string label, string kind, Match match) => label switch
    {
        "Near" when !match.Groups["area"].Success || match.Groups["buyer"].Success => "Town",
        "Where" when kind == "Escort" => "Take to",
        _ => label
    };

    private static string Value(string group, string value) => group switch
    {
        "how" => value == "LOOT" ? "LOOT the creature's corpse" : "SEARCH the creature's corpse",
        _ => value
    };

    private static (BountyState, string, string?, Regex) Make(BountyState state, string kind, string? next, string pattern) =>
        (state, kind, next, new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));
}
