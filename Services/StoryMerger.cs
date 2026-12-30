using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ironmantle.Services;

/// <summary>One line of a story. Source is what to draw; only the text counts here.</summary>
public sealed record ToldLine(string Text, object? Source = null);

/// <summary>What the game sent one character up to a prompt: nearly always one thing that happened, and what came of it.</summary>
/// <param name="Who">The character who saw it.</param>
/// <param name="Room">The game's number for the room they were in, or empty.</param>
/// <param name="Stamp">The game's clock in whole seconds, from the prompt. 0 if unknown.</param>
public sealed record StoryBlock(string Who, string Room, long Stamp, IReadOnlyList<ToldLine> Lines);

/// <summary>Something that is shown. Who grows when others turn out to have been told the very same.</summary>
public sealed class MergedBlock(string who, string room, IReadOnlyList<ToldLine> lines, bool saysYou)
{
    /// <summary>Who was told this: who "you" is.</summary>
    public List<string> Who { get; } = [who];

    public string Room { get; } = room;

    public IReadOnlyList<ToldLine> Lines { get; } = lines;

    /// <summary>There is a "you" in it, so it has to say who that is.</summary>
    public bool SaysYou { get; } = saysYou;
}

/// <summary>
/// Makes one story out of the stories of several characters. The game tells each of them the same thing in other words:
/// "You swing" to one, "Ann swings" to the rest. Only the telling of the one it is about is kept, and what the others
/// are told of themselves in it.
/// People act on what they read here, so nothing ever waits for another window: a line is shown or left out the moment it
/// comes. When in doubt it is shown, and now and then something is told twice.
/// It goes by the text. The game's clock counts whole seconds, and windows run behind each other.
/// </summary>
public sealed partial class StoryMerger
{
    /// <summary>What was left to a character's own window is shown after all when nothing has come from there for this long.</summary>
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(1);

    /// <summary>How long after it a telling can still be recognized, and left out.</summary>
    private static readonly TimeSpan Memory = TimeSpan.FromSeconds(4);

    /// <summary>A window this quiet is not counted on.</summary>
    private static readonly TimeSpan Alive = TimeSpan.FromSeconds(30);

    /// <summary>Their own telling can come this much sooner than somebody else's.</summary>
    private static readonly TimeSpan Ahead = TimeSpan.FromSeconds(1);

    /// <summary>How much of the words two tellings share at least.</summary>
    private const double Alike = 0.62;

    /// <summary>The same words to somebody else this much later are news again.</summary>
    private static readonly TimeSpan Together = TimeSpan.FromSeconds(1.5);

    /// <summary>Word for word.</summary>
    private const double Same = 2;

    /// <summary>A room is described once for everyone who walks in within this time.</summary>
    private static readonly TimeSpan RoomMemory = TimeSpan.FromSeconds(15);

    private readonly List<Happening> _recent = [];
    private readonly Dictionary<string, (string Who, DateTime At)> _rooms = [];
    private readonly Dictionary<string, DateTime> _heard = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>More characters were told what is already shown.</summary>
    public event Action<MergedBlock>? MoreTold;

    /// <summary>What was left out because its own character tells it. For tests.</summary>
    internal Action<string, IReadOnlyList<ToldLine>>? LeftOut { get; set; }

    /// <summary>A telling with a "you" that was taken for one already shown. For tests.</summary>
    internal Action<string, IReadOnlyList<ToldLine>, MergedBlock>? Swallowed { get; set; }

    /// <summary>Something is left to a window that has not been heard since. Look again soon with Overdue.</summary>
    public bool Waits => _recent.Exists(happening => happening.LeftTo is not null);

    /// <summary>Somebody's window is gone, so theirs is no longer told there.</summary>
    public void Forget(string name)
    {
        Names.Remove(name);
        _heard.Remove(name);
    }

    /// <summary>Leaves out what rooms look like.</summary>
    public bool HidesRooms { get; set; }

    /// <summary>What comes next can be the answer to a command, so it is shown even if it was told before. Goes off once that was needed.</summary>
    public bool Asked { get; set; }

    /// <summary>The characters whose stories come in.</summary>
    public HashSet<string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What to show of this, right now, or null.</summary>
    public MergedBlock? Add(StoryBlock block, DateTime now)
    {
        Names.Add(block.Who);
        _heard[block.Who] = now;
        _recent.RemoveAll(happening => happening.LeftTo is null && now - happening.Since >= Memory);
        var asked = Asked;
        block = WithoutKnownRoom(block, now);
        if (block.Lines.Count == 0)
        {
            return null;
        }

        var telling = new Telling(block, Words(block)) { About = About(block) };
        // What happens to somebody, told by their own window, is always shown: it can be what kills them, and one blow
        // reads much like the next. The others leave it out, so it does not come twice.
        var own = telling.SaysYou && block.Who.Equals(telling.About, StringComparison.OrdinalIgnoreCase);
        // Everybody is told a thing once, so two alike from the same character are two things.
        var same = _recent
            .Where(happening => !happening.Tellings.Exists(other => other.Block.Who.Equals(block.Who, StringComparison.OrdinalIgnoreCase)))
            .Select(happening => (Happening: happening, Score: happening.Tellings.Max(other => Compare(telling, other))))
            .Where(pair => pair.Score >= (own ? Same : Alike))
            .OrderByDescending(pair => Math.Round(pair.Score, 1)).ThenBy(pair => pair.Happening.Since)
            .Select(pair => pair.Happening)
            .FirstOrDefault();
        var about = ToldBetterBy(telling, now);
        if (same is null)
        {
            same = new Happening(now) { LeftTo = about };
            same.Tellings.Add(telling);
            _recent.Add(same);
            if (about is not null)
            {
                LeftOut?.Invoke(block.Who, block.Lines);
                return OnlyForYou(block, now);
            }

            return same.Shown = Show(telling, now);
        }

        same.Tellings.Add(telling);
        if (same.Shown is { } shown)
        {
            // "You feel sick" to each of them: say to whom, instead of telling it again.
            if (own && now - same.Since > Together)
            {
                return Show(telling, now);
            }

            if (asked && about is null)
            {
                Asked = false;
                return Show(telling, now);
            }

            if (shown.SaysYou && telling.SaysYou && same.Tellings[0].Text == telling.Text)
            {
                shown.Who.Add(block.Who);
                MoreTold?.Invoke(shown);
            }
            else if (own)
            {
                Swallowed?.Invoke(block.Who, block.Lines, shown);
            }

            return about is null ? null : OnlyForYou(block, now);
        }

        // So far only others told it.
        if (about is not null)
        {
            return OnlyForYou(block, now);
        }

        same.LeftTo = null;
        return same.Shown = Show(telling, now);
    }

    private MergedBlock Show(Telling telling, DateTime now)
    {
        // Only a room that was shown is known. The first to tell of it can be a bystander, who is left out.
        if (telling.Block.Lines.FirstOrDefault(line => RoomName().IsMatch(line.Text)) is { } room)
        {
            _rooms[room.Text.Trim()] = (telling.Block.Who, now);
        }

        return new MergedBlock(telling.Block.Who, telling.Block.Room, telling.Block.Lines, telling.SaysYou);
    }

    /// <summary>
    /// What nobody else is told, out of a telling that is left to another window: "Ann swings", and in the same breath
    /// "You are no longer stunned". With each comes what is set in below it, such as the damage.
    /// </summary>
    private MergedBlock? OnlyForYou(StoryBlock block, DateTime now)
    {
        var yours = new List<ToldLine>();
        var (inRoom, below) = (false, false);
        var roomEnds = block.Lines.ToList().FindLastIndex(line => line.Text.StartsWith("Obvious ", StringComparison.Ordinal));
        for (var i = 0; i < block.Lines.Count; i++)
        {
            var line = block.Lines[i];
            // In the dark a room has no exits, so nothing says where its description ends.
            inRoom = i <= roomEnds && (inRoom || RoomName().IsMatch(line.Text));
            if (inRoom)
            {
                inRoom = !line.Text.StartsWith("Obvious ", StringComparison.Ordinal);
                below = false;
                continue;
            }

            if (You().Match(line.Text) is { Success: true } you)
            {
                // "Ann pulls you to your feet": hers says so too.
                below = !line.Text.EndsWith(" followed.", StringComparison.Ordinal) &&
                    !Names.Any(name => !name.Equals(block.Who, StringComparison.OrdinalIgnoreCase) && FirstNamed(line.Text, name) < you.Index);
            }
            else
            {
                below &= line.Text.StartsWith("  ", StringComparison.Ordinal);
            }

            if (below)
            {
                yours.Add(line);
            }
        }

        return yours.Count == 0 ? null : Add(block with { Lines = yours }, now);
    }

    /// <summary>What was left to a window that has gone silent, told by somebody else after all.</summary>
    public List<MergedBlock> Overdue(DateTime now)
    {
        var late = new List<MergedBlock>();
        foreach (var happening in _recent.Where(happening => happening.LeftTo is not null && now - happening.Since >= Silence))
        {
            if (_heard.GetValueOrDefault(happening.LeftTo!) < happening.Since - Ahead)
            {
                var telling = happening.Tellings[0];
                late.Add(happening.Shown = new MergedBlock(telling.Block.Who, telling.Block.Room, telling.Block.Lines, telling.SaysYou));
            }

            happening.LeftTo = null;
        }

        return late;
    }

    /// <summary>The first of your characters in it, "you" being the one who was told. Null if it is about none of them.</summary>
    private string? About(StoryBlock block)
    {
        foreach (var line in block.Lines)
        {
            var you = You().Match(line.Text) is { Success: true } match ? match.Index : int.MaxValue;
            var (name, at) = Names.Select(name => (Name: name, At: Math.Min(FirstNamed(line.Text, name), name.Equals(block.Who, StringComparison.OrdinalIgnoreCase) ? you : int.MaxValue))).MinBy(pair => pair.At);
            if (at < int.MaxValue)
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>Another of your characters this is about, whose own window tells it better.</summary>
    private string? ToldBetterBy(Telling telling, DateTime now)
    {
        foreach (var line in telling.Block.Lines.Take(2))
        {
            var you = You().Match(line.Text) is { Success: true } match ? match.Index : int.MaxValue;
            var (name, at) = Names.Where(name => !name.Equals(telling.Block.Who, StringComparison.OrdinalIgnoreCase) && now - _heard.GetValueOrDefault(name) < Alive)
                .Select(name => (Name: name, At: FirstNamed(line.Text, name))).DefaultIfEmpty((Name: string.Empty, At: int.MaxValue)).MinBy(pair => pair.At);
            if (at < you)
            {
                return name;
            }

            if (you < int.MaxValue)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>Without the description of a room that another character has just walked into.</summary>
    private StoryBlock WithoutKnownRoom(StoryBlock block, DateTime now)
    {
        var from = block.Lines.ToList().FindIndex(line => RoomName().IsMatch(line.Text));
        if (from < 0)
        {
            return block;
        }

        var name = block.Lines[from].Text.Trim();
        var last = _rooms.GetValueOrDefault(name, (Who: block.Who, At: DateTime.MinValue));
        var walkedIn = last.Who != block.Who && now - last.At < RoomMemory;
        if (walkedIn)
        {
            _rooms[name] = (last.Who, now);
        }

        var known = walkedIn || HidesRooms;
        if (known && Asked)
        {
            (known, Asked) = (false, false);
        }

        foreach (var old in _rooms.Where(room => now - room.Value.At >= RoomMemory).Select(room => room.Key).ToList())
        {
            _rooms.Remove(old);
        }

        var to = block.Lines.ToList().FindIndex(from, line => line.Text.StartsWith("Obvious ", StringComparison.Ordinal));
        return !known || to < 0 ? block : block with { Lines = [.. block.Lines.Take(from), .. block.Lines.Skip(to + 1).Where(line => !line.Text.EndsWith(" followed.", StringComparison.Ordinal))] };
    }

    private static int FirstNamed(string text, string name) =>
        Regex.Match(text, $@"\b{Regex.Escape(name)}\b") is { Success: true } match ? match.Index : int.MaxValue;

    private static double Compare(Telling one, Telling other)
    {
        if (one.Block.Stamp > 0 && other.Block.Stamp > 0 && Math.Abs(one.Block.Stamp - other.Block.Stamp) > 1)
        {
            return 0;
        }

        if (one.Text == other.Text)
        {
            return Same;
        }

        // A creature going for one of them and then for another is two things, however much alike they read.
        if (one.About != other.About)
        {
            return 0;
        }

        // Only what the whole game is told reads the same in two rooms.
        if (one.Block.Room != other.Block.Room && one.Block.Room.Length > 0 && other.Block.Room.Length > 0)
        {
            return 0;
        }

        var shared = 0;
        foreach (var (word, count) in one.Words)
        {
            shared += Math.Min(count, other.Words.GetValueOrDefault(word));
        }

        return one.Count + other.Count == 0 ? 0 : 2.0 * shared / (one.Count + other.Count);
    }

    /// <summary>The words that are the same whoever tells it: "you" becomes the name, and "swings" is "swing".</summary>
    private static Dictionary<string, int> Words(StoryBlock block)
    {
        var words = new Dictionary<string, int>();
        foreach (var line in block.Lines)
        {
            foreach (Match match in Word().Matches(line.Text))
            {
                var word = match.Value.ToLowerInvariant();
                if (word is "you" or "your" or "yours" or "yourself")
                {
                    word = block.Who.ToLowerInvariant();
                }
                else if (word is "he" or "she" or "it" or "they" or "his" or "her" or "hers" or "its" or "their" or "him" or "them" or "himself" or "herself" or "itself" or "a" or "an" or "the" or "is" or "are")
                {
                    continue;
                }
                else if (word.Length > 3 && word.EndsWith('s'))
                {
                    word = word.EndsWith("es", StringComparison.Ordinal) ? word[..^2] : word[..^1];
                }

                word = word.Length > 3 && word.EndsWith('e') ? word[..^1] : word;
                words[word] = words.GetValueOrDefault(word) + 1;
            }
        }

        return words;
    }

    [GeneratedRegex(@"[A-Za-z]+|\d+")]
    private static partial Regex Word();

    [GeneratedRegex(@"\b[Yy]ou(?:r|rs|rself)?\b")]
    private static partial Regex You();

    // "[Icemule Trace, East Road - 2426] (u4042301)", the numbers being an option in the game.
    // Not "[You have 13 kills remaining.]", which is a sentence.
    [GeneratedRegex(@"^\[[^\]:]{2,}[^\]:.!?]\](?: \(\w+\))?$")]
    private static partial Regex RoomName();

    private sealed class Telling(StoryBlock block, Dictionary<string, int> words)
    {
        public StoryBlock Block { get; } = block;

        public Dictionary<string, int> Words { get; } = words;

        public int Count { get; } = words.Values.Sum();

        public string Text { get; } = string.Join('\n', block.Lines.Select(line => line.Text));

        /// <summary>Which of your characters it is about first.</summary>
        public string? About { get; init; }

        public bool SaysYou => You().IsMatch(Text);
    }

    private sealed class Happening(DateTime since)
    {
        public DateTime Since { get; } = since;

        public List<Telling> Tellings { get; } = [];

        /// <summary>As it was shown, or null if it was left out.</summary>
        public MergedBlock? Shown { get; set; }

        /// <summary>Whose own telling is still to come.</summary>
        public string? LeftTo { get; set; }
    }
}
