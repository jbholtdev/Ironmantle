using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Threading;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>
/// Group Assist: your characters pull each other up and cure stuns, webs, poison and disease. Every window
/// watches the group and sends only its own character's commands. It works with or without Lich.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private static readonly TimeSpan AssistStep = TimeSpan.FromMilliseconds(400);

    // Most people get up by themselves at once, and it lets the windows agree on who goes.
    private static readonly TimeSpan BeforeHelping = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan PrepareWait = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ContentWait = TimeSpan.FromSeconds(60);

    private readonly Dictionary<(string Patient, AssistKind Kind), AssistTry> _tried = new(new NameAndKind());
    private readonly Dictionary<(string Patient, AssistKind Kind), DateTime> _troubleSince = new(new NameAndKind());
    private readonly Dictionary<string, GroupHelp> _heardHelp = new(StringComparer.OrdinalIgnoreCase);
    private AssistSettings _assist = new();
    private GroupHelp? _help;
    private (AssistMove Move, AssistSpell Spell, DateTime Until)? _preparing;
    private int _assistTurn;
    private DateTime _openedGroupAt;

    public AssistSettings Assist => _assist;

    /// <summary>The settings changed, here or in another window.</summary>
    public event Action? AssistChanged;

    /// <summary>The character this window plays, or null before login.</summary>
    public string? OwnName => _client?.IsConnected == true && CharacterName is { Length: > 0 } name ? name : null;

    private void InitializeAssist()
    {
        ReadAssist();
        _fileMarks[AssistSettings.FilePath] = MarkOf(AssistSettings.FilePath);
        Game.Changed += topics =>
        {
            if (topics.HasFlag(HudTopic.Hands))
            {
                CastPrepared();
            }
        };
        DispatcherTimer.Run(
            () =>
            {
                if (!_lifetime.IsCancellationRequested)
                {
                    AssistTick(DateTime.UtcNow);
                }

                return !_lifetime.IsCancellationRequested;
            },
            AssistStep);
    }

    private void ForgetAssist()
    {
        _tried.Clear();
        _troubleSince.Clear();
        _heardHelp.Clear();
        _help = null;
        _preparing = null;
    }

    private void ReadAssist()
    {
        _assist = AssistSettings.Load();
        QueueGroupStatus();
        AssistChanged?.Invoke();
    }

    /// <summary>Changes the settings for every window. Read again first: another window may have changed something else.</summary>
    public void ChangeAssist(Action<AssistSettings> change)
    {
        var settings = AssistSettings.Load();
        change(settings);
        try
        {
            settings.Repair().Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppendLines(FeedLines, WarningBrush, $"Group Assist could not be saved: {ex.Message}");
        }

        _assist = settings;
        _fileMarks[AssistSettings.FilePath] = MarkOf(AssistSettings.FilePath);
        QueueGroupStatus();
        AssistChanged?.Invoke();
    }

    /// <summary>Adds a character to those who never help, or takes one off.</summary>
    public void SetExcluded(string name, bool excluded) => ChangeAssist(settings =>
    {
        settings.Excluded.RemoveAll(other => other.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (excluded)
        {
            settings.Excluded.Add(name.Trim());
        }
    });

    /// <summary>The spells this character knows that help others.</summary>
    private List<int> HelpfulSpells() => AssistPlanner.Spells.Select(spell => spell.Number).Where(Hud.KnownSpells.Contains).ToList();

    /// <summary>Your characters in the group, this one included, and which of the helping spells each knows.</summary>
    public List<GroupMember> AssistTeam() =>
        OwnName is null ? [] : [OwnStatus(), .. GroupMembers.Where(member => _party.Contains(member.Name) && !_leftBehind.ContainsKey(member.Name)).OrderBy(member => member.Name, StringComparer.OrdinalIgnoreCase)];

    private void KeepKnownSpells()
    {
        if (Game.KnownSpells.Count > 0 && _hudCharacter is { Length: > 0 } && !Game.KnownSpells.SetEquals(Hud.KnownSpells))
        {
            Hud.KnownSpells = [.. Game.KnownSpells.Order()];
            QueueHudSave();
            QueueGroupStatus();
        }
    }

    private void AssistTick(DateTime now)
    {
        if (_assistTurn++ % 5 == 0 && HasChanged(AssistSettings.FilePath))
        {
            ReadAssist();
        }

        if (OwnName is not { } me)
        {
            return;
        }

        KeepKnownSpells();
        if (_preparing is { } waiting && waiting.Until < now)
        {
            _preparing = null;
        }

        if (!_assist.On || _party.Count == 0 || Game.RoomId.Length == 0)
        {
            _troubleSince.Clear();
            return;
        }

        var team = AssistTeam();
        HearHelp(team);
        var patients = team.Where(member => member.RoomId == Game.RoomId).Concat(Guests().Where(guest => guest.RoomId.Length > 0 && !_leftBehind.ContainsKey(guest.Name))).ToList();
        foreach (var over in _tried.Keys.Where(key => patients.Find(patient => IsNamed(patient, key.Patient)) is { } patient && AssistPlanner.IsOver(patient, key.Kind)).ToList())
        {
            _tried.Remove(over);
        }

        var moves = AssistPlanner.Plan(_assist, team, patients, _tried, now);
        foreach (var gone in _troubleSince.Keys.Where(key => !moves.Exists(move => IsNamed(move.Patient, key.Patient) && move.Kind == key.Kind)).ToList())
        {
            _troubleSince.Remove(gone);
        }

        foreach (var move in moves)
        {
            _troubleSince.TryAdd((move.Patient, move.Kind), now);
        }

        if (_preparing is null && moves.Find(move => IsNamed(move.Helper, me)) is { } mine && now - _troubleSince[(mine.Patient, mine.Kind)] >= BeforeHelping)
        {
            Help(mine, patients.Exists(patient => patient.Guest && IsNamed(patient, mine.Patient)), now);
        }
    }

    /// <summary>What the others did, so nobody does it again too soon.</summary>
    private void HearHelp(List<GroupMember> team)
    {
        foreach (var member in team)
        {
            if (member.Help is not { } help || IsMe(member.Name) || (_heardHelp.TryGetValue(member.Name, out var known) && known == help) || !Enum.TryParse<AssistKind>(help.Kind, out var kind))
            {
                continue;
            }

            var again = known is not null && known.At == help.At;
            _heardHelp[member.Name] = help;
            var before = _tried.GetValueOrDefault((help.Patient, kind));
            _tried[(help.Patient, kind)] = new AssistTry(member.Name, help.Until, (before?.Times ?? 0) + (again ? 0 : 1));
        }
    }

    private void Help(AssistMove move, bool isGuest, DateTime now)
    {
        var times = (_tried.GetValueOrDefault((move.Patient, move.Kind))?.Times ?? 0) + 1;
        Claim(move, now, now + AssistPlanner.Rest(_assist, move.Kind, times, isGuest), times);
        var spell = AssistPlanner.SpellFor(move.Kind);
        if (spell is null)
        {
            _ = SendRawCommandAsync($"pull {TargetOf(move.Patient)}", appendLocalEcho: true);
        }
        else if (move.Kind == AssistKind.Rally)
        {
            _ = SendRawCommandAsync($"shout {spell.Number}", appendLocalEcho: true);
        }
        else if (IsMe(move.Patient))
        {
            _ = SendRawCommandAsync($"incant {spell.Number}", appendLocalEcho: true);
        }
        else
        {
            // Cast only once the game says this very spell is ready: never somebody's own attack spell.
            _preparing = (move, spell, now + PrepareWait);
            _ = SendRawCommandAsync($"prepare {spell.Number}", appendLocalEcho: true);
        }
    }

    private void CastPrepared()
    {
        if (_preparing is not { } ready || !Game.PreparedSpell.Equals(ready.Spell.Name, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _preparing = null;
        var patient = AssistTeam().Concat(Guests()).FirstOrDefault(member => IsNamed(member, ready.Move.Patient));
        var needed = patient is not null && patient.RoomId == Game.RoomId && !AssistPlanner.IsOver(patient, ready.Move.Kind);
        _ = SendRawCommandAsync(needed ? $"cast {TargetOf(ready.Move.Patient)}" : "release", appendLocalEcho: true);
    }

    private void Claim(AssistMove move, DateTime at, DateTime until, int times)
    {
        _tried[(move.Patient, move.Kind)] = new AssistTry(move.Helper, until, times);
        _help = new GroupHelp(move.Patient, move.Kind.ToString(), at, until);
        SendGroupStatus();
    }

    /// <summary>Someone whose DEMEANOR keeps others from pulling them does not want to be asked every few seconds.</summary>
    private void WatchPull(string text)
    {
        if (_help is { } help && help.Kind == nameof(AssistKind.Pull) && DateTime.UtcNow - help.At < TimeSpan.FromSeconds(5) &&
            text.StartsWith(help.Patient, StringComparison.OrdinalIgnoreCase) && ContentRegex().IsMatch(text) && _tried.TryGetValue((help.Patient, AssistKind.Pull), out var before))
        {
            Claim(new AssistMove(before.Helper, help.Patient, AssistKind.Pull), help.At, DateTime.UtcNow + ContentWait, before.Times);
        }
    }

    /// <summary>One of yours wants in and your group is closed: open it. They have to ask again.</summary>
    private void WatchClosedGroup(string text)
    {
        if (_assist is { On: true, OpenGroup: true } && OwnName is { } me && TurnedAway(text) is { } name && IsInImGroup(me, name) && DateTime.UtcNow - _openedGroupAt > TimeSpan.FromSeconds(3))
        {
            _openedGroupAt = DateTime.UtcNow;
            _ = SendRawCommandAsync("group open", appendLocalEcho: true);
        }
    }

    /// <summary>Who could not join you because your group is closed, or null for any other line.</summary>
    internal static string? TurnedAway(string text) => TurnedAwayRegex().Match(text) is { Success: true } match ? match.Groups[1].Value : null;

    /// <summary>Linked with an Ironmantle here, or in a saved !im group together with this character.</summary>
    internal bool IsInImGroup(string me, string name)
    {
        if (GroupMembers.Any(member => IsNamed(member, name)))
        {
            return true;
        }

        try
        {
            return SavedGroups.Load(LichScriptsFolder).Values.Any(members => members.Contains(me, StringComparer.OrdinalIgnoreCase) && members.Contains(name, StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    private string TargetOf(string name) =>
        PeopleHere().Find(person => person.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } person ? "#" + person.Id : name;

    private static bool IsNamed(GroupMember member, string name) => IsNamed(member.Name, name);

    private static bool IsNamed(string one, string other) => one.Equals(other, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^(\w+) tried to (?:hold your hand|join your group), but your group status is closed\.")]
    private static partial Regex TurnedAwayRegex();

    [GeneratedRegex(@"\blooks content where\b")]
    private static partial Regex ContentRegex();

    private sealed class NameAndKind : IEqualityComparer<(string Patient, AssistKind Kind)>
    {
        public bool Equals((string Patient, AssistKind Kind) x, (string Patient, AssistKind Kind) y) =>
            x.Kind == y.Kind && StringComparer.OrdinalIgnoreCase.Equals(x.Patient, y.Patient);

        public int GetHashCode((string Patient, AssistKind Kind) key) => HashCode.Combine(key.Kind, StringComparer.OrdinalIgnoreCase.GetHashCode(key.Patient));
    }
}
