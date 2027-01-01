using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Threading;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>Your other characters on this PC, one Ironmantle window each.</summary>
public sealed partial class MainWindowViewModel
{
    private const HudTopic SharedTopics = HudTopic.Vitals | HudTopic.Mind | HudTopic.Status | HudTopic.Injuries | HudTopic.Room | HudTopic.Timers | HudTopic.Effects | HudTopic.Encumbrance | HudTopic.Hands | HudTopic.Objectives;

    private readonly LocalGroup _group = new();
    private readonly Dictionary<string, GroupMember> _members = [];
    private readonly HashSet<string> _announced = new(StringComparer.OrdinalIgnoreCase);
    private bool _groupQueued;
    private GroupCast? _lastCast;

    public event Action? GroupChanged;

    /// <summary>Everyone else, by name. Not this window's own character.</summary>
    public IReadOnlyList<GroupMember> GroupMembers { get; private set; } = [];

    private void InitializeGroup()
    {
        Game.Changed += topics =>
        {
            if ((topics & SharedTopics) != 0)
            {
                QueueGroupStatus();
            }
        };
        InitializeBounty();
        _group.MemberChanged += member => Dispatcher.UIThread.Post(() => OnMember(member));
        _group.CommandReceived += command => Dispatcher.UIThread.Post(() => OnGroupCommand(command));
        InitializeUnified();
        StartScriptDoor();
        _group.Start();
    }

    internal void OnMember(GroupMember member)
    {
        GroupCast? incoming = null;
        if (member.Gone || member.Name.Length == 0)
        {
            if (_members.Remove(member.Id, out var left))
            {
                _merger.Forget(left.Name);
                AppendLines(StatusLines, DimTextBrush, $"{left.Name}'s Ironmantle is no longer linked.");
            }
        }
        else
        {
            var isNew = !_members.TryGetValue(member.Id, out var before) || before.Name != member.Name;
            _members[member.Id] = member;
            if (!isNew && member.Cast is { } cast && cast.At != before!.Cast?.At)
            {
                incoming = cast;
            }

            if (isNew)
            {
                AppendLines(StatusLines, DimTextBrush, $"{member.Name}'s Ironmantle is linked.");
            }

            // In the story once each: links come and go when the first window closes.
            if (isNew && _announced.Add(member.Name))
            {
                AppendLines(FeedLines, ScriptAccentBrush, $"* {member.Name}'s Ironmantle is linked. The Group panel shows them; !im sends them commands.");
            }
        }

        GroupMembers = _members.Values.OrderBy(other => other.Name, StringComparer.OrdinalIgnoreCase).ToList();
        NameSilentWindows();
        GroupChanged?.Invoke();
        if (incoming is not null) ShowCast(member, incoming);
    }

    // Names in the story refer to characters here. Never choose between duplicate windows.
    private string? BattleMember(string name)
    {
        if (IsMe(name)) return BattleReader.Me;
        if (Game.RoomId.Length == 0) return null;
        string? id = null;
        foreach (var member in GroupMembers)
        {
            if (member.RoomId != Game.RoomId || !IsNamed(member, name)) continue;
            if (id is not null) return null;
            id = member.Id;
        }
        return id;
    }

    /// <summary>Other windows only see the words of a cast, not which spell it was, so tell them.</summary>
    private void ShareCast(BattleAct act)
    {
        if (act is { From: BattleReader.Me, Effect: { } effect })
        {
            _lastCast = new GroupCast(effect, act.To == BattleReader.Me ? string.Empty : act.To, DateTime.UtcNow);
            QueueGroupStatus();
        }
    }

    private void ShowCast(GroupMember member, GroupCast cast)
    {
        if (member.RoomId.Length > 0 && member.RoomId == Game.RoomId)
        {
            var target = cast.Target.Length == 0 ? member.Id : cast.Target == _group.Id ? BattleReader.Me : cast.Target;
            if (target != BattleReader.Me && target != member.Id && !Game.Creatures.Any(foe => foe.Id == target)
                && !Game.CreatureStates.ContainsKey(target) && !GroupMembers.Any(other => other.Id == target && other.RoomId == Game.RoomId))
                return;
            Battle.Show(new BattleAct(member.Id, target, cast.Effect));
        }
    }

    public void SetGroupLayout(GroupLayout layout)
    {
        Hud.GroupLayout = layout;
        QueueHudSave();
        GroupChanged?.Invoke();
    }

    public void SetLook(string look)
    {
        Hud.Look = look;
        QueueHudSave();
        QueueGroupStatus();
        GroupChanged?.Invoke();
    }

    public void SetHideFriendlies(bool hide)
    {
        Hud.HideFriendlies = hide;
        QueueHudSave();
        GroupChanged?.Invoke();
    }

    public void SetHideSpirits(bool hide)
    {
        Hud.HideSpirits = hide;
        QueueHudSave();
        GroupChanged?.Invoke();
    }

    public void SetHideDead(bool hide)
    {
        Hud.HideDead = hide;
        QueueHudSave();
        GroupChanged?.Invoke();
    }

    public void SetShowBattleCompass(bool show)
    {
        Hud.ShowBattleCompass = show;
        _savePending = true;
        SaveHud();
        GroupChanged?.Invoke();
    }

    /// <summary>A burst of game text becomes one message.</summary>
    private void QueueGroupStatus()
    {
        if (_groupQueued)
        {
            return;
        }

        _groupQueued = true;
        DispatcherTimer.RunOnce(SendGroupStatus, TimeSpan.FromMilliseconds(100));
    }

    /// <summary>The steps in which the game describes a load, by percentage: https://gswiki.play.net/Encumbrance</summary>
    public static int BurdenLevel(Gauge load) => load == Gauge.Empty || load.Text is "" or "None" ? 0 : load.Percent switch
    {
        <= 10 => 1,
        <= 20 => 2,
        <= 30 => 3,
        <= 40 => 4,
        <= 50 => 5,
        <= 65 => 6,
        <= 80 => 7,
        <= 100 => 8,
        _ => 9
    };

    private bool IsOverexerted() =>
        Game.EffectsIn(GameState.DebuffGroup).Any(effect => effect.Name.Equals(GroupState.Overexerted, StringComparison.OrdinalIgnoreCase) && effect.Remaining(DateTime.UtcNow) > 0);

    private void SendGroupStatus()
    {
        _groupQueued = false;
        if (Hud.ShowMe)
        {
            GroupChanged?.Invoke();
        }

        if (_client?.IsConnected != true)
        {
            _group.Publish(new GroupMember { ReadsStories = _readsUnified, TellsStories = true });
            return;
        }

        _group.Publish(OwnStatus());
    }

    /// <summary>This window's character as the others see it.</summary>
    internal GroupMember OwnStatus()
    {
        static GroupGauge? Share(Gauge gauge) => gauge == Gauge.Empty ? null : new(gauge.Percent, gauge.Text);
        var health = Game.Vitals.GetValueOrDefault("health", Gauge.Empty);
        var mana = Game.Vitals.GetValueOrDefault("mana", Gauge.Empty);
        var now = DateTime.UtcNow;
        return new GroupMember
        {
            Id = _group.Id,
            Name = CharacterName,
            Health = health.Percent,
            HealthText = health.Text,
            Mana = mana.Percent,
            ManaText = mana.Text,
            Stamina = Share(Game.Vitals.GetValueOrDefault("stamina", Gauge.Empty)),
            Spirit = Share(Game.Vitals.GetValueOrDefault("spirit", Gauge.Empty)),
            Mind = Game.Mind == Gauge.Empty ? null : new GroupGauge(Game.Mind.Percent, $"{Game.MindState} {Game.Mind.Text}".Trim()),
            Effects = Game.Combined(now).Where(e => e.Remaining(now) > 0)
                .Select(e => new GroupEffect(e.Name, e.Harmful, e.EndsAt)).ToList(),
            Look = Hud.Look,
            RoomId = Game.RoomId,
            Indicators = Game.Indicators.Concat(IsOverexerted() ? [GroupState.Overexerted] : []).Order().ToList(),
            Injuries = Game.Injuries.OrderBy(injury => injury.Key).Select(injury => new GroupInjury(injury.Key, injury.Value.Rank, injury.Value.Scar)).ToList(),
            Burden = BurdenLevel(Game.Encumbrance),
            BurdenText = Game.Encumbrance == Gauge.Empty ? string.Empty : Game.Encumbrance.Text,
            RoundtimeEnds = Game.RoundtimeEnds,
            Cast = _lastCast,
            ScriptPort = _scriptDoor.Port,
            CastEnds = Game.CastEnds,
            Spells = HelpfulSpells(),
            Preparing = Game.PreparedSpell,
            Assists = _assist.On && !_assist.Excludes(CharacterName),
            Help = _help,
            Disarms = _disarms.Missing,
            Bounty = OwnBounty(),
            ReadsStories = _readsUnified,
            TellsStories = true
        };
    }
}
