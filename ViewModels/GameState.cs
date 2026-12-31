using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

[Flags]
public enum HudTopic
{
    None = 0,
    Vitals = 1,
    Mind = 2,
    Stance = 4,
    Encumbrance = 8,
    Status = 16,
    Hands = 32,
    Injuries = 64,
    Effects = 128,
    Foes = 256,
    Exits = 512,
    Room = 1024,
    Experience = 2048,
    Timers = 4096,
    Container = 8192,
    CreatureStates = 16384,
    Objectives = 32768,
    All = 0xFFFF
}

public sealed record Gauge(double Percent, string Text)
{
    public static readonly Gauge Empty = new(0, "--");
}

public sealed record ActiveEffect(string Id, string Name, bool Harmful, bool Cooldown, double Percent, double StartSeconds, DateTime? EndsAt)
{
    public double Remaining(DateTime now) =>
        EndsAt is { } end ? Math.Max(0, (end - now).TotalSeconds) : double.PositiveInfinity;

    /// <summary>The server sends a percentage once, so scale it down as the timer runs.</summary>
    public double Fill(DateTime now) =>
        EndsAt is null || StartSeconds <= 0 ? 100 : Math.Clamp(Percent * Remaining(now) / StartSeconds, 0, 100);
}

public sealed record Foe(string Id, string Name, string Status, bool IsTarget, bool IsCurrent);

/// <summary>A creature's health and conditions as the game last gave them. Max is 0 when it does not say.</summary>
public sealed record CreatureVitals(int Health, int Max, IReadOnlyList<string> Flags)
{
    public static readonly CreatureVitals Unknown = new(0, 0, []);
}

/// <summary>The game's own description of a room's surroundings.</summary>
public sealed record RoomSetting(int Terrain, int Climate, bool Inside);

/// <summary>What the server has told us about the character. Read and written on the UI thread only.</summary>
public sealed class GameState
{
    public const string SpellGroup = "Active Spells";
    public const string BuffGroup = "Buffs";
    public const string DebuffGroup = "Debuffs";
    public const string CooldownGroup = "Cooldowns";

    private HudTopic _pending;
    private double? _serverOffset;

    public event Action<HudTopic>? Changed;

    public Dictionary<string, Gauge> Vitals { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Gauge Mind { get; set; } = Gauge.Empty;

    public string MindState { get; set; } = string.Empty;

    public Gauge Stance { get; set; } = Gauge.Empty;

    public Gauge Encumbrance { get; set; } = Gauge.Empty;

    public HashSet<string> Indicators { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string LeftHand { get; set; } = string.Empty;

    public string RightHand { get; set; } = string.Empty;

    /// <summary>The same with its id, or null for an empty hand.</summary>
    public HeldItem? LeftItem { get; set; }

    public HeldItem? RightItem { get; set; }

    public string PreparedSpell { get; set; } = string.Empty;

    /// <summary>What is in each RESERVE slot, empty text for a free one. As many as the subscription gives.</summary>
    public List<string> Reserve { get; } = [];

    /// <summary>Body area id to (rank, isScar).</summary>
    public Dictionary<string, (int Rank, bool Scar)> Injuries { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, List<ActiveEffect>> Effects { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<Foe> Creatures { get; } = [];

    /// <summary>Clouds, voids, webs and the like in the room, which somebody made.</summary>
    public List<Foe> Hazards { get; } = [];

    /// <summary>How often the room shows "obvious signs of someone hiding". The game does not say who, or how many each stands for.</summary>
    public int HiddenPeople { get; set; }

    /// <summary>The spells this character knows, by number. The game lists them at login.</summary>
    public HashSet<int> KnownSpells { get; } = [];

    public Dictionary<string, CreatureVitals> CreatureStates { get; } = [];

    public HashSet<string> TargetIds { get; } = [];

    public string? CurrentTargetId { get; set; }

    // Kept from room to room, unlike the conditions: a familiar walks along with you.
    private readonly HashSet<string> _friends = [];

    /// <summary>The game describes this creature and has not marked it hostile.</summary>
    public bool IsFriendly(string id) => _friends.Contains(id) && !TargetIds.Contains(id);

    public void NoteSide(string id, IReadOnlyCollection<string> flags)
    {
        if (flags.Contains("hostile"))
        {
            _friends.Remove(id);
        }
        else if (!flags.Contains("dead"))
        {
            _friends.Add(id);
        }
    }

    public HashSet<string> Exits { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string RoomTitle { get; set; } = string.Empty;

    public string RoomId { get; set; } = string.Empty;

    /// <summary>What the ground here is like, as the game numbers it. Null until it says.</summary>
    public RoomSetting? Setting { get; set; }

    /// <summary>Your bounty, society task and quests, in the game's order.</summary>
    public List<Objective> Objectives { get; } = [];

    /// <summary>Room text by part: "desc", "objs", "players", "exits".</summary>
    public Dictionary<string, FeedLineViewModel> RoomParts { get; } = [];

    /// <summary>Experience labels in the order the server first sent them.</summary>
    public List<(string Id, string Text)> Experience { get; } = [];

    /// <summary>How far through the current level you are.</summary>
    public double LevelPercent { get; set; }

    public ObservableCollection<FeedLineViewModel> ContainerLines { get; } = [];

    /// <summary>What the game last listed in each container, by its number. A new list each time it is sent.</summary>
    public Dictionary<string, List<ShopItem>> Containers { get; } = [];

    public DateTime RoundtimeEnds { get; private set; }

    public DateTime CastEnds { get; private set; }

    public void Touch(HudTopic topic) => _pending |= topic;

    /// <summary>Raises one change event for everything touched since the last call.</summary>
    public void Publish()
    {
        if (_pending == HudTopic.None)
        {
            return;
        }

        var topics = _pending;
        _pending = HudTopic.None;
        Changed?.Invoke(topics);
    }

    public void Reset()
    {
        Vitals.Clear();
        Mind = Stance = Encumbrance = Gauge.Empty;
        MindState = string.Empty;
        Indicators.Clear();
        LeftHand = RightHand = PreparedSpell = string.Empty;
        LeftItem = RightItem = null;
        Reserve.Clear();
        Injuries.Clear();
        Effects.Clear();
        Creatures.Clear();
        Hazards.Clear();
        HiddenPeople = 0;
        KnownSpells.Clear();
        CreatureStates.Clear();
        _friends.Clear();
        TargetIds.Clear();
        CurrentTargetId = null;
        Exits.Clear();
        RoomTitle = RoomId = string.Empty;
        Setting = null;
        Objectives.Clear();
        RoomParts.Clear();
        Experience.Clear();
        LevelPercent = 0;
        ContainerLines.Clear();
        Containers.Clear();
        RoundtimeEnds = CastEnds = default;
        _serverOffset = null;
        Touch(HudTopic.All);
    }

    // Prompt times are whole seconds, rounded down, so the largest offset seen is the closest.
    public void SyncClock(long serverSeconds)
    {
        var offset = serverSeconds - UnixNow();
        _serverOffset = _serverOffset is { } known && Math.Abs(known - offset) < 5 ? Math.Max(known, offset) : offset;
    }

    public void SetRoundtime(long serverEnd)
    {
        RoundtimeEnds = ToLocal(serverEnd);
        Touch(HudTopic.Timers);
    }

    public void SetCastTime(long serverEnd)
    {
        CastEnds = ToLocal(serverEnd);
        Touch(HudTopic.Timers);
    }

    public static int SecondsLeft(DateTime end, DateTime now) =>
        end <= now ? 0 : (int)Math.Ceiling((end - now).TotalSeconds - 0.05);

    public IEnumerable<ActiveEffect> EffectsIn(params string[] groups) =>
        groups.SelectMany(group => Effects.TryGetValue(group, out var list) ? list : []);

    /// <summary>Everything on you, soonest to expire first. A buff the server lists twice shows once.</summary>
    public List<ActiveEffect> Combined(DateTime now) =>
        EffectsIn(SpellGroup, BuffGroup, DebuffGroup)
            .GroupBy(effect => (effect.Harmful, effect.Name))
            .Select(group => group.MaxBy(effect => effect.Remaining(now))!)
            .OrderBy(effect => effect.Remaining(now))
            .ToList();

    /// <summary>The same with cooldowns, for the Effects panel.</summary>
    public List<ActiveEffect> CombinedWithCooldowns(DateTime now) =>
        [.. Combined(now).Concat(EffectsIn(CooldownGroup)).OrderBy(effect => effect.Remaining(now))];

    public void RefreshTargets()
    {
        for (var i = 0; i < Creatures.Count; i++)
        {
            var foe = Creatures[i];
            Creatures[i] = foe with { IsTarget = TargetIds.Contains(foe.Id), IsCurrent = foe.Id == CurrentTargetId };
        }

        Touch(HudTopic.Foes);
    }

    // A day either way is plenty, and a nonsense time must not be an error.
    private DateTime ToLocal(long serverSeconds) =>
        DateTime.UtcNow.AddSeconds(Math.Clamp(serverSeconds - (UnixNow() + (_serverOffset ?? 0)), -86400, 86400));

    private static double UnixNow() => (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
}
