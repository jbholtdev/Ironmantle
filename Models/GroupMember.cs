using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Ironmantle.Services;

namespace Ironmantle.Models;

/// <summary>What one Ironmantle window tells the others on this PC about its character.</summary>
public sealed record GroupMember
{
    /// <summary>One per window.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Empty while nobody is logged in there.</summary>
    public string Name { get; init; } = string.Empty;

    public double Health { get; init; }

    public string HealthText { get; init; } = string.Empty;

    public double Mana { get; init; }

    public string ManaText { get; init; } = string.Empty;

    // Older windows and guests may not have shared these.
    public GroupGauge? Stamina { get; init; }
    public GroupGauge? Spirit { get; init; }
    public GroupGauge? Mind { get; init; }
    public List<GroupEffect>? Effects { get; init; }

    /// <summary>Their picture in the Battlefield panel, as "class/variant".</summary>
    public string Look { get; init; } = string.Empty;

    public string RoomId { get; init; } = string.Empty;

    /// <summary>The game's own names: PRONE, STUNNED, BLEEDING, POISONED and so on.</summary>
    public List<string> Indicators { get; init; } = [];

    public List<GroupInjury> Injuries { get; init; } = [];

    /// <summary>How weighed down: 0 for not at all, 1 for Light, up to 9.</summary>
    public int Burden { get; init; }

    /// <summary>The game's word for it, such as "Very Heavy".</summary>
    public string BurdenText { get; init; } = string.Empty;

    /// <summary>UTC. Every window is on the same clock.</summary>
    public DateTime RoundtimeEnds { get; init; }

    /// <summary>UTC, like the roundtime.</summary>
    public DateTime CastEnds { get; init; }

    /// <summary>The spells they know that help others, by number.</summary>
    public List<int> Spells { get; init; } = [];

    /// <summary>The spell they have ready, if any.</summary>
    public string Preparing { get; init; } = string.Empty;

    /// <summary>Takes part in Group Assist: it is on, and they are not on the list of those who never help.</summary>
    public bool Assists { get; init; }

    /// <summary>The last help they gave.</summary>
    public GroupHelp? Help { get; init; }

    /// <summary>What was knocked out of their hands and is not back yet, the latest last.</summary>
    public List<GroupDisarm> Disarms { get; init; } = [];

    /// <summary>Their bounty, or null without one.</summary>
    public GroupBounty? Bounty { get; init; }

    /// <summary>In your group without an Ironmantle here, known only from what the game says. Never sent.</summary>
    [JsonIgnore]
    public bool Guest { get; init; }

    /// <summary>This window's own character. Never sent.</summary>
    [JsonIgnore]
    public bool Me { get; init; }

    /// <summary>The last spell they cast. A new time means a new cast.</summary>
    public GroupCast? Cast { get; init; }

    /// <summary>Where this window takes panels and messages from scripts; 0 for nowhere.</summary>
    public int ScriptPort { get; init; }

    /// <summary>The Unified Story panel is open there, so it wants to hear everybody's story.</summary>
    public bool ReadsStories { get; init; }

    /// <summary>It can send its story. Windows before 1.2.13 cannot.</summary>
    public bool TellsStories { get; init; }

    /// <summary>The window closed.</summary>
    public bool Gone { get; init; }
}

/// <summary>A spell's picture, and the creature or window id it went to: empty for the caster.</summary>
public sealed record GroupCast(string Effect, string Target, DateTime At);

public sealed record GroupGauge(double Percent, string Text);

public sealed record GroupEffect(string Name, bool Harmful, DateTime? EndsAt);

/// <summary>Help given to somebody, and when others may try the same. Kind is an AssistKind; for a whole group Patient is empty.</summary>
public sealed record GroupHelp(string Patient, string Kind, DateTime At, DateTime Until);

/// <summary>A bounty and how far along it is. Total is 0 when there is nothing to count.</summary>
public sealed record GroupBounty(BountyState State, string Kind, string Target, int Done, int Total);

/// <summary>Something knocked out of a hand, and the game's number for the room it happened in. No name if the game did not say.</summary>
public sealed record GroupDisarm(string Item, string RoomId, DateTime At);

/// <summary>Something in a hand: the game's id for it, its noun and its name.</summary>
public sealed record HeldItem(string Id, string Noun, string Name);

public sealed record GroupInjury(string Area, int Rank, bool Scar);

/// <summary>A command one window asks others to run. To holds window ids.</summary>
public sealed record GroupCommand(string From, List<string> To, string Text)
{
    // Older windows send no origin. Treat those commands as player input.
    public bool PlayerCommand { get; init; } = true;
}

/// <summary>What the game told a character, for the windows in To. Stamp is the game's clock in seconds, or 0.</summary>
public sealed record GroupStory(string Who, List<string> To, string Room, long Stamp, List<List<GroupWords>> Lines);

/// <summary>Some words of a line that look alike. Color is left out where it is that of plain text.</summary>
public sealed record GroupWords(string Text)
{
    public string? Color { get; init; }

    public string? Back { get; init; }

    public bool Strong { get; init; }

    /// <summary>For a link: what it points at.</summary>
    public string? Id { get; init; }

    public string? Noun { get; init; }

    public string? Command { get; init; }

    public string? Url { get; init; }
}

/// <summary>
/// One line between windows: a status, a command, or from the host, who takes over if it goes: window ids,
/// its own first. An empty one only says the host is alive.
/// </summary>
public sealed record GroupMessage(GroupMember? Status = null, GroupCommand? Command = null, List<string>? Line = null, GroupStory? Story = null);
