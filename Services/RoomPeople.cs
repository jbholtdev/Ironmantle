using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Ironmantle.ViewModels;

namespace Ironmantle.Services;

/// <summary>Somebody the room shows, with the game's names for their condition: PRONE, STUNNED and so on.</summary>
public sealed record RoomPerson(string Id, string Name, IReadOnlyList<string> States);

/// <summary>Reads who is in the room, and how they are, from the game's "Also here" line.</summary>
public static partial class RoomPeople
{
    public const string Asleep = "SLEEPING";

    public static List<RoomPerson> Read(FeedLineViewModel? players)
    {
        var people = new List<RoomPerson>();
        var segments = players?.Segments ?? [];
        for (var i = 0; i < segments.Count; i++)
        {
            if (segments[i] is not FeedLinkSegmentViewModel { ObjectId.Length: > 0 } link)
            {
                continue;
            }

            // "the body of Lord Ann who is sitting, a stunned Bob (kneeling)": a comma ends each one.
            var before = i > 0 && segments[i - 1] is not FeedLinkSegmentViewModel ? EndRegex().Split(segments[i - 1].Text)[^1] : string.Empty;
            var after = i + 1 < segments.Count && segments[i + 1] is not FeedLinkSegmentViewModel ? EndRegex().Split(segments[i + 1].Text)[0] : string.Empty;
            var name = link.Noun is { Length: > 0 } noun ? noun : link.Text.Split(' ')[^1];
            people.Add(new RoomPerson(link.ObjectId!, name, States(before + "|" + link.Text, after)));
        }

        return people;
    }

    private static List<string> States(string before, string after)
    {
        var states = new List<string>();
        void Add(bool found, params string[] names) => states.AddRange(found ? names.Except(states) : []);
        Add(BodyRegex().IsMatch(before) || Has("dead"), "DEAD");
        Add(StunnedRegex().IsMatch(before) || Has("stunned"), "STUNNED");
        Add(Has("web") || Has("webbed") || Has("webs"), "WEBBED");
        Add(Has("sleeping") || Has("asleep"), Asleep, "PRONE");
        Add(Has("lying") || Has("prone"), "PRONE");
        Add(Has("kneeling"), "KNEELING");
        Add(Has("sitting"), "SITTING");
        return states;

        bool Has(string word) => Regex.IsMatch(after, $@"\b{word}\b", RegexOptions.IgnoreCase);
    }

    [GeneratedRegex(@",|\.|\band\b(?=\s+(?:the body of|an?|[A-Z]|$))")]
    private static partial Regex EndRegex();

    [GeneratedRegex(@"\bthe body of\b", RegexOptions.IgnoreCase)]
    private static partial Regex BodyRegex();

    [GeneratedRegex(@"\ba stunned\b", RegexOptions.IgnoreCase)]
    private static partial Regex StunnedRegex();
}
