using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Ironmantle.Models;

namespace Ironmantle.Services;

/// <summary>
/// A character as one short line for scripts: Name:injuries~health~mana~conditions~roundtime~room.
/// Scripts rely on this layout, so only ever add to the end of it.
/// </summary>
public static partial class GroupState
{
    /// <summary>Not an indicator in the game but a debuff. Healers can cure it, so it is passed along with them.</summary>
    public const string Overexerted = "OVEREXERTED";

    // One digit each, in this order.
    private static readonly string[] Areas =
    [
        "head", "neck", "chest", "abdomen", "back", "rightArm", "leftArm", "rightHand", "leftHand", "rightLeg", "leftLeg", "rightEye", "leftEye", "nsys"
    ];

    private static readonly (char Letter, string Indicator)[] Conditions =
    [
        ('D', "DEAD"), ('W', "WEBBED"), ('S', "STUNNED"), ('B', "BLEEDING"), ('P', "PRONE"), ('K', "KNEELING"), ('T', "SITTING"),
        ('O', "POISONED"), ('I', "DISEASED"), ('H', "HIDDEN"), ('V', "INVISIBLE"), ('J', "JOINED"), ('X', Overexerted)
    ];

    public static readonly string[] Help =
    [
        "Khalaya:40005000000004~128/180~50/260~SBP~9~7120",
        "  injuries    a digit for each place, in this order: head neck chest abdomen back,",
        "              right arm, left arm, right hand, left hand, right leg, left leg,",
        "              right eye, left eye, nerves",
        "              0 fine, 1 2 3 a scar of that rank, 4 5 6 a wound of rank 1 2 3",
        "  health      missing/most",
        "  mana        missing/most",
        "  conditions  D dead, W webbed, S stunned, B bleeding, P prone, K kneeling,",
        "              T sitting, O poisoned, I diseased, H hidden, V invisible,",
        "              J in a group, X overexerted; - for none of these",
        "  roundtime   seconds left",
        "  room        the game's own room number, 0 if unknown or a private place",
        "Lich scripts: Script.loadlib('ironmantle'), then Ironmantle['Khalaya'].wounds",
        "Anything else: connect to 127.0.0.1 port 47116 and send \"state\" for these lines once,",
        "or \"watch\" to stay connected and get a line whenever someone changes."
    ];

    public static string Encode(GroupMember member, DateTime now)
    {
        var injuries = string.Concat(Areas.Select(area => Digit(member, area)));
        var conditions = string.Concat(Conditions.Where(item => member.Indicators.Contains(item.Indicator)).Select(item => item.Letter));
        var roundtime = Math.Max(0, Math.Ceiling((member.RoundtimeEnds - now).TotalSeconds));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{member.Name}:{injuries}~{Missing(member.HealthText)}~{Missing(member.ManaText)}~{(conditions.Length == 0 ? "-" : conditions)}~{roundtime:0}~{Room(member.RoomId)}");
    }

    /// <summary>How much health is gone, or 0 if the game has not said.</summary>
    public static int MissingHealth(GroupMember member) =>
        Amount().Match(member.HealthText) is { Success: true } amount ? Gone(amount) : 0;

    private static char Digit(GroupMember member, string area)
    {
        var injury = member.Injuries.Find(injury => injury.Area.Equals(area, StringComparison.OrdinalIgnoreCase));
        return injury is null ? '0' : (char)('0' + Math.Clamp(injury.Rank, 1, 3) + (injury.Scar ? 0 : 3));
    }

    private static string Missing(string text) =>
        Amount().Match(text) is { Success: true } amount ? $"{Gone(amount)}/{amount.Groups[2].Value}" : "?/?";

    // Private places, such as a major sanctuary, have a number below zero. Copies of libironmantle before 0.4
    // take a line with one for something that is not from Ironmantle, and then know nobody at all.
    private static string Room(string id) => id.Length == 0 || id.StartsWith('-') ? "0" : id;

    private static int Gone(Match amount) =>
        int.TryParse(amount.Groups[1].Value, out var now) && int.TryParse(amount.Groups[2].Value, out var most) ? Math.Max(0, most - now) : 0;

    [GeneratedRegex(@"(-?\d+)\s*/\s*(\d+)")]
    private static partial Regex Amount();
}
