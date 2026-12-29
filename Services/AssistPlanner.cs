using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Ironmantle.Models;

namespace Ironmantle.Services;

public enum AssistKind
{
    Rally,
    Unstun,
    Unweb,
    Pull,
    Surge,
    Unpoison,
    Undisease
}

/// <summary>A spell that helps, with the name the game shows while it is prepared.</summary>
public sealed record AssistSpell(AssistKind Kind, int Number, string Name, int Mana);

/// <summary>Somebody helping somebody. Rally is for the whole group, so it has no patient.</summary>
public sealed record AssistMove(string Helper, string Patient, AssistKind Kind);

/// <summary>Help that was given: nobody gives the same again before Until.</summary>
public sealed record AssistTry(string Helper, DateTime Until, int Times);

/// <summary>
/// Decides who helps whom. Every window works it out from what they all share, so they agree without
/// asking each other, and each only does its own character's part.
/// </summary>
public static class AssistPlanner
{
    // Numbers, names and mana as Lich has them (data/effect-list.xml).
    public static readonly AssistSpell[] Spells =
    [
        new(AssistKind.Unstun, 108, "Stun Relief", 3),
        new(AssistKind.Undisease, 113, "Undisease", 13),
        new(AssistKind.Unpoison, 114, "Unpoison", 14),
        new(AssistKind.Unweb, 209, "Untrammel", 9),
        new(AssistKind.Rally, 1040, "Troubadour's Rally", 40),
        new(AssistKind.Surge, 1107, "Adrenal Surge", 7)
    ];

    /// <summary>Time to finish one thing before starting another.</summary>
    private static readonly TimeSpan Busy = TimeSpan.FromSeconds(3);

    /// <summary>A pull is done at once. If the game does give roundtime for it, that counts by itself.</summary>
    private static readonly TimeSpan BusyPulling = TimeSpan.FromMilliseconds(300);

    public static AssistSpell? SpellFor(AssistKind kind) => Array.Find(Spells, spell => spell.Kind == kind);

    /// <summary>What this person needs and the settings allow, most urgent first.</summary>
    public static IEnumerable<AssistKind> Needs(AssistSettings settings, GroupMember patient)
    {
        bool Is(string state) => patient.Indicators.Contains(state);
        if (Is("DEAD"))
        {
            yield break;
        }

        if (settings.Unstun && Is("STUNNED"))
        {
            yield return AssistKind.Unstun;
        }

        if (settings.Unweb && Is("WEBBED"))
        {
            yield return AssistKind.Unweb;
        }

        // Somebody stunned or webbed cannot be pulled up.
        if (!Is("STUNNED") && !Is("WEBBED") &&
            ((settings.Pull && (Is("PRONE") || Is(RoomPeople.Asleep))) || (settings.PullSitting && Is("SITTING")) || (settings.PullKneeling && Is("KNEELING"))))
        {
            yield return AssistKind.Pull;
        }

        if (settings.Surge && Is(GroupState.Overexerted))
        {
            yield return AssistKind.Surge;
        }

        if (settings.Unpoison && Is("POISONED"))
        {
            yield return AssistKind.Unpoison;
        }

        if (settings.Undisease && Is("DISEASED"))
        {
            yield return AssistKind.Undisease;
        }
    }

    /// <summary>
    /// Everything that is wrong, whether or not anybody is free to help. How long somebody has been in trouble
    /// counts from here, so it does not start over each time a helper is busy.
    /// </summary>
    public static IEnumerable<(string Patient, AssistKind Kind)> Troubles(
        AssistSettings settings, IEnumerable<GroupMember> patients, IReadOnlyDictionary<(string Patient, AssistKind Kind), AssistTry> tried) =>
        patients.SelectMany(patient => Needs(settings, patient)
            .Concat(StaysDown(settings, patient, tried) ? [AssistKind.Surge] : [])
            .Distinct()
            .Select(kind => (patient.Name, kind)));

    /// <summary>Adrenal Surge also stands people up, for when pulling did not.</summary>
    private static bool StaysDown(AssistSettings settings, GroupMember patient, IReadOnlyDictionary<(string Patient, AssistKind Kind), AssistTry> tried) =>
        settings.Surge && Needs(settings, patient).Contains(AssistKind.Pull) && patient.Indicators.Contains("PRONE") && tried.GetValueOrDefault((patient.Name, AssistKind.Pull)) is { Times: > 1 };

    /// <summary>The trouble this was for has passed, so the next one starts afresh. Rally always takes its rest.</summary>
    public static bool IsOver(GroupMember patient, AssistKind kind) => kind != AssistKind.Rally && !patient.Indicators.Exists(state => kind switch
    {
        AssistKind.Unstun => state == "STUNNED",
        AssistKind.Unweb => state == "WEBBED",
        AssistKind.Pull => state is "PRONE" or "SITTING" or "KNEELING" or RoomPeople.Asleep,
        AssistKind.Surge => state is "PRONE" or GroupState.Overexerted,
        AssistKind.Unpoison => state == "POISONED",
        _ => state == "DISEASED"
    });

    /// <summary>
    /// Who does what right now. Helpers are the group's characters with an Ironmantle, patients everybody of
    /// the group in the room. Tried holds the help given lately, by patient and kind.
    /// </summary>
    public static List<AssistMove> Plan(
        AssistSettings settings,
        IReadOnlyList<GroupMember> helpers,
        IReadOnlyList<GroupMember> patients,
        IReadOnlyDictionary<(string Patient, AssistKind Kind), AssistTry> tried,
        DateTime now)
    {
        var moves = new List<AssistMove>();
        if (!settings.On)
        {
            return moves;
        }

        var free = helpers.Where(helper => IsFree(helper, now)).ToList();
        var sorted = patients.OrderBy(patient => patient.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var rallied = settings.Rally && Rally();
        foreach (var kind in Enum.GetValues<AssistKind>())
        {
            foreach (var patient in sorted.Where(patient => Needs(settings, patient).Contains(kind) || (kind == AssistKind.Surge && StaysDown(settings, patient, tried))))
            {
                if ((rallied && kind is AssistKind.Unstun or AssistKind.Unweb) || OnHold(patient.Name, kind))
                {
                    continue;
                }

                // Whoever did not manage it last time goes to the back of the line.
                var last = tried.GetValueOrDefault((patient.Name, kind))?.Helper;
                var able = free.Where(helper => Can(helper, kind, patient))
                    .OrderBy(helper => helper.Name.Equals(last, StringComparison.OrdinalIgnoreCase))
                    .ThenBy(helper => kind == AssistKind.Pull ? helper.Spells.Count : -Amount(helper.ManaText).Now)
                    .ThenBy(helper => helper.Name, StringComparer.OrdinalIgnoreCase);
                if (able.FirstOrDefault() is { } chosen)
                {
                    Give(chosen, patient.Name, kind);
                }
            }
        }

        return moves;

        // Forty mana for the whole group: for two or more in trouble, or when nobody has the small spell for it.
        bool Rally()
        {
            var stuck = sorted.Where(patient => !patient.Indicators.Contains("DEAD") && (patient.Indicators.Contains("STUNNED") || patient.Indicators.Contains("WEBBED"))).ToList();
            if (OnHold(string.Empty, AssistKind.Rally) || (stuck.Count < 2 && !stuck.Exists(patient => Needs(settings, patient).All(kind => kind is not (AssistKind.Unstun or AssistKind.Unweb) || !Known(kind)))))
            {
                return false;
            }

            if (free.Where(helper => stuck.Exists(patient => Can(helper, AssistKind.Rally, patient))).MaxBy(helper => Amount(helper.ManaText).Now) is not { } bard)
            {
                return false;
            }

            Give(bard, string.Empty, AssistKind.Rally);
            return true;
        }

        bool Known(AssistKind kind) => helpers.Any(helper => helper.Assists && helper.Spells.Contains(SpellFor(kind)!.Number));

        bool OnHold(string patient, AssistKind kind) => tried.TryGetValue((patient, kind), out var before) && before.Until > now;

        void Give(GroupMember helper, string patient, AssistKind kind)
        {
            moves.Add(new AssistMove(helper.Name, patient, kind));
            free.Remove(helper);
        }
    }

    private static bool IsFree(GroupMember helper, DateTime now) =>
        helper is { Assists: true, RoomId.Length: > 0 } && helper.RoundtimeEnds <= now && helper.CastEnds <= now &&
        (helper.Help is not { } help || help.At + (help.Kind == nameof(AssistKind.Pull) ? BusyPulling : Busy) <= now) &&
        !helper.Indicators.Exists(state => state is "DEAD" or "STUNNED" or "HIDDEN" or "INVISIBLE");

    private static bool Can(GroupMember helper, AssistKind kind, GroupMember patient)
    {
        var self = helper.Name.Equals(patient.Name, StringComparison.OrdinalIgnoreCase);
        if (helper.RoomId != patient.RoomId || (helper.Indicators.Contains("WEBBED") && !(self && kind == AssistKind.Unweb)))
        {
            return false;
        }

        if (kind == AssistKind.Pull)
        {
            return !self && !helper.Indicators.Exists(state => state is "PRONE" or "SITTING" or "KNEELING");
        }

        var spell = SpellFor(kind)!;
        return helper.Spells.Contains(spell.Number) && helper.Preparing.Length == 0 && Amount(helper.ManaText).Now >= spell.Mana &&
            (!self || kind != AssistKind.Unstun);
    }

    /// <summary>"123/150" as numbers, zeros if the game has not said.</summary>
    internal static (int Now, int Most) Amount(string text)
    {
        var parts = text.Split('/');
        return parts.Length == 2 && int.TryParse(parts[0], CultureInfo.InvariantCulture, out var now) && int.TryParse(parts[1], CultureInfo.InvariantCulture, out var most) ? (now, most) : (0, 0);
    }

    private static bool IsCure(AssistKind kind) => kind is AssistKind.Unstun or AssistKind.Unweb or AssistKind.Unpoison or AssistKind.Undisease;

    /// <summary>
    /// How long somebody is in trouble before help comes. Most people get up by themselves at once. Nobody shakes off
    /// a stun or poison like that, so cures wait only until every window has heard of it.
    /// </summary>
    public static TimeSpan Delay(AssistKind kind) => TimeSpan.FromMilliseconds(IsCure(kind) ? 250 : 1000);

    /// <summary>How long to leave it before trying the same again.</summary>
    public static TimeSpan Rest(AssistSettings settings, AssistKind kind, int times, bool isGuest) => kind switch
    {
        AssistKind.Rally => TimeSpan.FromSeconds(Math.Max(30, settings.Wait)),
        // The spell itself does nothing for ten seconds.
        AssistKind.Surge => TimeSpan.FromSeconds(Math.Max(11, settings.Wait)),
        // One cast takes away one poison or disease, and a cast can fail. Three quick ones, just over the
        // three seconds a cast takes, and then no more mana than the setting allows.
        _ when IsCure(kind) && !isGuest && times <= 3 => TimeSpan.FromSeconds(Math.Min(4, settings.Wait)),
        // Only the room's text tells how a guest is, and that may be old. Ease off when it does not change.
        _ => TimeSpan.FromSeconds(isGuest ? Math.Min(300, settings.Wait * Math.Pow(2, Math.Min(times, 8))) : settings.Wait)
    };
}
