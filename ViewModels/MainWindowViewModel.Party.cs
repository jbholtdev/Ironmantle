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
/// Who is in your in-game group, and which characters the Group panel shows. The game's GROUP says who
/// is in it; it is asked out of sight whenever something changes the group.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>The Group panel's filter for your in-game group. Anything else is a saved group's name.</summary>
    public const string MyGroup = "*";

    /// <summary>How long somebody without an Ironmantle still shows after the game dropped them from the group.</summary>
    private static readonly TimeSpan GuestWait = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan PartyWait = TimeSpan.FromSeconds(10);

    // The group, and those who fell behind: the game drops them, but they are the ones to look for.
    private readonly HashSet<string> _party = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _leftBehind = new(StringComparer.OrdinalIgnoreCase);
    private FeedLineViewModel? _playersRead;
    private List<RoomPerson> _peopleHere = [];
    private readonly List<Action<List<string>?>> _partyWaiting = [];
    private DateTime? _partyAskedAt;
    private bool _readingParty;
    private bool _hidingParty;
    private bool _partyQueued;
    private bool _joined;
    private HashSet<string> _savedNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Who the Group panel shows: this character first if you want that, the others its filter lets through, and last
    /// those of your group without an Ironmantle here.
    /// </summary>
    public IReadOnlyList<GroupMember> ShownMembers => Hud.ShowMe && OwnName is not null ? [OwnStatus() with { Me = true }, .. OtherMembers] : OtherMembers;

    private IReadOnlyList<GroupMember> OtherMembers => Hud.GroupFilter switch
    {
        "" => [.. GroupMembers, .. Guests()],
        MyGroup => [.. GroupMembers.Where(member => _party.Contains(member.Name)), .. Guests()],
        _ => [.. GroupMembers.Concat(Guests()).Where(member => _savedNames.Contains(member.Name))]
    };

    /// <summary>
    /// Those in your group without an Ironmantle on this PC. The game tells only what the room shows of them,
    /// so there is no health or mana, and no room number for one who is not here.
    /// </summary>
    private List<GroupMember> Guests()
    {
        var now = DateTime.UtcNow;
        return _party
            .Where(name => !IsMe(name) && !GroupMembers.Any(member => member.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            .Where(name => !_leftBehind.TryGetValue(name, out var since) || now - since < GuestWait)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(name => (Name: name, Seen: PeopleHere().Find(person => person.Name.Equals(name, StringComparison.OrdinalIgnoreCase))))
            .Select(guest => new GroupMember
            {
                Id = "guest " + guest.Name,
                Name = guest.Name,
                Guest = true,
                RoomId = guest.Seen is null ? string.Empty : Game.RoomId,
                Indicators = guest.Seen?.States.ToList() ?? []
            })
            .ToList();
    }

    private List<RoomPerson> PeopleHere()
    {
        var players = Game.RoomParts.GetValueOrDefault("players");
        if (!ReferenceEquals(players, _playersRead))
        {
            _playersRead = players;
            _peopleHere = RoomPeople.Read(players);
        }

        return _peopleHere;
    }

    public void SetGroupTargeting(bool enabled)
    {
        Hud.GroupTargeting = enabled;
        QueueHudSave();
    }

    // Only direct clicks are shared. A received command must never fan out again.
    public void TargetFromHud(string id)
    {
        var command = $"target #{id}";
        _ = SendFromHudAsync(command);
        if (!Hud.GroupTargeting) return;

        var others = ShownMembers.Where(member => !member.Me && !member.Guest).Select(member => member.Id).ToList();
        if (others.Count > 0) _group.SendCommand(CharacterName, others, command);
    }

    public void SetGroupFilter(string filter)
    {
        Hud.GroupFilter = filter;
        QueueHudSave();
        ReadSavedNames();
        GroupChanged?.Invoke();
    }

    public void SetShowMe(bool show)
    {
        Hud.ShowMe = show;
        QueueHudSave();
        GroupChanged?.Invoke();
    }

    public List<string> SavedGroupNames()
    {
        try
        {
            return [.. SavedGroups.Load(LichScriptsFolder).Keys];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    private void InitializeParty()
    {
        Game.Changed += topics =>
        {
            if ((topics & HudTopic.Status) == 0 || _joined == Game.Indicators.Contains("JOINED"))
            {
                return;
            }

            _joined = !_joined;
            if (_joined)
            {
                QueuePartyCheck();
            }
        };
        _reader.PromptSeen += () => _readingParty = _hidingParty = false;
        HudLoaded += ReadSavedNames;
    }

    private void ForgetParty()
    {
        _party.Clear();
        _leftBehind.Clear();
        ForgetAssist();
        _disarms.Forget();
        Shop.Forget();
        Packs.Forget();
        _joined = _readingParty = _hidingParty = false;
        AnswerParty(null);
    }

    private void ReadSavedNames()
    {
        _savedNames.Clear();
        if (Hud.GroupFilter is "" or MyGroup)
        {
            return;
        }

        try
        {
            _savedNames = new(SavedGroups.Load(LichScriptsFolder).GetValueOrDefault(Hud.GroupFilter) ?? [], StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Nobody shows, and the panel says so.
        }
    }

    /// <summary>A line about somebody joining, leaving or taking a hand. Other people's groups do not count.</summary>
    private void WatchParty(string text)
    {
        if ((text.Contains("group", StringComparison.Ordinal) || text.Contains(" hand", StringComparison.Ordinal) || text.StartsWith("You join ", StringComparison.Ordinal)) &&
            PartyChange().IsMatch(text) && (AboutYou().IsMatch(text) || _party.Any(name => text.Contains(name, StringComparison.OrdinalIgnoreCase))))
        {
            QueuePartyCheck();
        }
    }

    /// <summary>Several people often join at once, so wait for the last.</summary>
    private void QueuePartyCheck()
    {
        if (_partyQueued)
        {
            return;
        }

        _partyQueued = true;
        DispatcherTimer.RunOnce(
            () =>
            {
                _partyQueued = false;
                if (_client?.IsConnected == true)
                {
                    AskParty(null);
                }
            },
            TimeSpan.FromSeconds(1));
    }

    /// <summary>Asks the game who is in the group. Null means it did not say.</summary>
    private void AskParty(Action<List<string>?>? then)
    {
        if (then is not null)
        {
            _partyWaiting.Add(then);
        }

        if (_partyAskedAt is not null)
        {
            return;
        }

        var asked = DateTime.UtcNow;
        _partyAskedAt = asked;
        _ = SendRawCommandAsync("group", appendLocalEcho: false);
        DispatcherTimer.RunOnce(
            () =>
            {
                if (_partyAskedAt == asked)
                {
                    AnswerParty(null);
                }
            },
            PartyWait);
    }

    private void AnswerParty(List<string>? names)
    {
        _partyAskedAt = null;
        var waiting = _partyWaiting.ToList();
        _partyWaiting.Clear();
        waiting.ForEach(then => then(names));
    }

    /// <summary>True hides the line: it is part of the answer we asked for. A GROUP you type yourself is read but shown.</summary>
    private bool TakePartyLine(string text)
    {
        if (!_readingParty)
        {
            if (PartyList().Match(text) is not { Success: true } list)
            {
                return false;
            }

            _readingParty = true;
            _hidingParty = _partyAskedAt is not null;
            var names = list.Groups[1].Success ? NamesIn(list.Groups[1].Value) : [];
            KeepParty(names);
            AnswerParty(names);
            return _hidingParty;
        }

        var hide = _hidingParty;
        if (text.Contains("GROUP HELP", StringComparison.OrdinalIgnoreCase))
        {
            _readingParty = _hidingParty = false;
        }

        return hide;
    }

    private void KeepParty(List<string> names)
    {
        // Someone still beside you left on purpose; someone elsewhere was left behind.
        _party.RemoveWhere(name => !names.Contains(name, StringComparer.OrdinalIgnoreCase) && IsHere(name));
        foreach (var name in _party.Except(names, StringComparer.OrdinalIgnoreCase))
        {
            if (_leftBehind.TryAdd(name, DateTime.UtcNow))
            {
                DispatcherTimer.RunOnce(() => GroupChanged?.Invoke(), GuestWait + TimeSpan.FromSeconds(1));
            }
        }

        names.ForEach(name => _leftBehind.Remove(name));
        _party.UnionWith(names);
        GroupChanged?.Invoke();
    }

    /// <summary>The people in the room who are not in your group.</summary>
    public List<string> Strangers() =>
        Game.RoomParts.GetValueOrDefault("players")?.Segments
            .OfType<FeedLinkSegmentViewModel>()
            .Select(link => link.Noun is { Length: > 0 } noun ? noun : link.Text)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(name => !_party.Contains(name) && !IsMe(name))
            .ToList() ?? [];

    /// <summary>The room as the story shows it says whether somebody hides there.</summary>
    private void WatchHiding(string text)
    {
        var signs = GameStreamReader.SignsOfHiding(text);
        if ((signs > 0 || text.Contains("You also see", StringComparison.Ordinal)) && signs != Game.HiddenPeople)
        {
            Game.HiddenPeople = signs;
            Game.Touch(HudTopic.Room);
        }
    }

    private bool IsHere(string name) =>
        GroupMembers.Any(member => member.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && member.RoomId == Game.RoomId) ||
        PeopleHere().Exists(person => person.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>"Renowned Lord Someone who is leading, Another and Third" as bare names.</summary>
    private static List<string> NamesIn(string list) =>
        NameBreak().Split(list.Trim().TrimEnd('.'))
            .Select(name => NameNote().Replace(name, string.Empty).Trim().Split(' ')[^1])
            .Where(name => name.Length > 0)
            .ToList();

    [GeneratedRegex(@"^\s*(?:You are (?:leading|grouped with) (.+)|(?:But you|You) are not (?:currently )?(?:in|part of) (?:a|any) group\b.*)$")]
    private static partial Regex PartyList();

    [GeneratedRegex(@",\s*(?:and\s+)?|\s+and\s+")]
    private static partial Regex NameBreak();

    [GeneratedRegex(@"\s+who is \w+|\s*\(\w+\)")]
    private static partial Regex NameNote();

    // The wording Lich follows for the same thing (lib/gemstone/group.rb).
    [GeneratedRegex(@"\b(?:joins?|leaves?|adds?|removes?|disband|designates?)\b.*\bgroup\b|\b(?:grabs?|holds?|hold of|clasps?)\b.*\bhand\b|^You join ")]
    private static partial Regex PartyChange();

    [GeneratedRegex(@"\b[Yy]ou(?:r)?\b")]
    private static partial Regex AboutYou();
}
