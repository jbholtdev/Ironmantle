using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>Something you carry, and the container it is in. Category is the game's own, such as "Gems", and empty when it names none.</summary>
public sealed record PackItem(string Id, string Name, string BagId, string Category = "")
{
    /// <summary>The same for all in one stack.</summary>
    public string Stack { get; } = $"{BagId}|{ShopKeeper.Kind(new ShopItem(Id, Name))}";
}

/// <summary>What a buyer said, and the price in it. Null when there was none to read.</summary>
public sealed record BuyerOffer(string Words, long? Silver);

/// <summary>What a buyer did not want, and what they said. Junk when no other buyer would want it either.</summary>
public sealed record Unwanted(PackItem Item, string Words, bool Junk);

/// <summary>
/// What is in the containers you carry, and the steps to drop, move, discard and give it. One item at a time goes through
/// your hand, and it is done when the game shows that hand empty again: the words for it differ too much to go by.
/// Used on the UI thread only.
/// </summary>
public sealed partial class PackKeeper(GameState game, Func<HudSettings> settings, Func<string, Task> send, Func<string, Task> sendQuietly, Action save)
{
    private static readonly string[] Bins =
        ["wastebin", "wastebasket", "wastecan", "trashcan", "trashbin", "bin", "barrel", "bucket", "receptacle", "can", "urn", "dumpster"];

    private static readonly string[] Holders =
    [
        "basket", "chest", "box", "crate", "trunk", "coffer", "strongbox", "case", "footlocker", "casket", "coffin", "disk", "backpack", "pack", "rucksack", "knapsack",
        "haversack", "sack", "bag", "satchel", "pouch", "purse", "tote", "kit", "cloak", "bandolier", "cart", "wagon", "wheelbarrow", "log", "cauldron", "vat", "pail", "tub", "jar"
    ];

    private readonly List<PackItem> _items = [];
    private readonly Dictionary<string, string> _categories = [];
    private (Func<string?, bool> Heard, TaskCompletionSource Done)? _waiting;
    private (string RoomId, ShopItem Bin)? _bin;
    private bool _readingBags;
    private bool _hiding;
    private bool _answered;
    private bool _offering;
    private bool _stop;
    private int _roundtime;
    private int _prompts;
    private int _answeredAt;
    private string _refused = string.Empty;
    private string _halt = string.Empty;
    private long _silver;
    private readonly List<Unwanted> _unwanted = [];

    public event Action? Changed;

    /// <summary>This one is dealt with: gone, moved, or put back because it is marked. Not raised for one that went wrong.</summary>
    public event Action<PackItem>? Handled;

    /// <summary>A buyer offers less than it is worth, in these words. True takes the offer. Without anyone to ask, it is turned down.</summary>
    public Func<PackItem, BuyerOffer, Task<bool>>? OfferMade { get; set; }

    /// <summary>How long to wait for the game's answer to one command.</summary>
    public TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(6);

    /// <summary>The game gives them 30 seconds to accept.</summary>
    public TimeSpan OfferPatience { get; set; } = TimeSpan.FromSeconds(40);

    /// <summary>After a sale, with what nobody wanted and the bin that is here. Says which of them to throw away.</summary>
    public Func<IReadOnlyList<Unwanted>, ShopItem, Task<IReadOnlyList<PackItem>>>? BinAsked { get; set; }

    /// <summary>What it is doing now. Empty when it is done.</summary>
    public string Working { get; private set; } = string.Empty;

    /// <summary>What was done last, or what went wrong.</summary>
    public string Notice { get; private set; } = string.Empty;

    /// <summary>Every container you hold or wear, ignored ones too.</summary>
    public List<ShopItem> AllBags { get; } = [];

    public IEnumerable<ShopItem> Bags => AllBags.Where(bag => !IsIgnored(bag));

    public IReadOnlyList<PackItem> Items => _items;

    public ShopItem? Bag(string id) => AllBags.Find(bag => bag.Id == id);

    /// <summary>By name: the game gives everything new numbers at each login.</summary>
    public bool IsIgnored(ShopItem bag) => settings().IgnoredBags.Contains(bag.Name);

    // ---- the list -------------------------------------------------------------------------

    public Task RefreshAsync() => DoAsync("Finding your containers", async () =>
    {
        AllBags.Clear();
        _items.Clear();
        _readingBags = true;
        await AskAsync("inventory containers", text => text is null && AllBags.Count > 0, quietly: true);
        _readingBags = false;
        if (AllBags.Count == 0)
        {
            return "INVENTORY CONTAINERS named no containers.";
        }

        var said = await LookInAsync([.. Bags]);
        await PromptAsync();
        await FindBinAsync();
        return said;
    });

    /// <summary>An ignored container is not looked in, and neither it nor what is in it shows anywhere.</summary>
    public async Task IgnoreAsync(ShopItem bag, bool ignore)
    {
        if (Working.Length > 0 || ignore == IsIgnored(bag))
        {
            return;
        }

        var alike = AllBags.FindAll(other => other.Name == bag.Name);
        if (ignore)
        {
            settings().IgnoredBags.Add(bag.Name);
            _items.RemoveAll(item => alike.Exists(other => other.Id == item.BagId));
        }
        else
        {
            settings().IgnoredBags.Remove(bag.Name);
        }

        save();
        Changed?.Invoke();
        if (!ignore)
        {
            await DoAsync("Looking inside", () => LookInAsync(alike));
        }
    }

    private async Task<string> LookInAsync(List<ShopItem> bags)
    {
        List<string> shut = [];
        for (var i = 0; i < bags.Count && !_stop; i++)
        {
            var bag = bags[i];
            Show($"Looking in the {bag.Name} ({i + 1} of {bags.Count})");
            await PromptAsync();
            _categories.Clear();

            // The game empties the list and sends it again, which makes a new one.
            var before = game.Containers.GetValueOrDefault(bag.Id);
            await AskAsync($"look in #{bag.Id}", text => text is null && (_answered || !ReferenceEquals(before, game.Containers.GetValueOrDefault(bag.Id))), quietly: true);
            _items.RemoveAll(item => item.BagId == bag.Id);
            if (game.Containers.GetValueOrDefault(bag.Id) is { } inside && !ReferenceEquals(before, inside))
            {
                // A line such as "Clothing [3]: a gold ring (2), a silver ring" links to only one of each.
                var named = inside.Where(item => _categories.ContainsKey(item.Id)).DistinctBy(item => item.Name).ToDictionary(item => item.Name, item => _categories[item.Id]);
                _items.AddRange(inside.Select(item => new PackItem(item.Id, item.Name, bag.Id, named.GetValueOrDefault(item.Name, string.Empty))));
            }
            else
            {
                shut.Add(bag.Name);
            }
        }

        return shut.Count > 0 ? $"Could not see into: {string.Join(", ", shut)}. Open what is closed, then Refresh." : string.Empty;
    }

    /// <summary>Bins and other containers in the room. The one TRASH names comes first.</summary>
    public List<ShopItem> RoomContainers()
    {
        var here = new[] { "objs", "desc" }
            .SelectMany(part => game.RoomParts.GetValueOrDefault(part)?.Segments.OfType<FeedLinkSegmentViewModel>() ?? [])
            .Where(link => link.ObjectId is { Length: > 0 } && link.Noun is { Length: > 0 } && !link.Strong)
            .Select(link => (Rank: Rank(link.Noun!.ToLowerInvariant()), Item: new ShopItem(link.ObjectId!, link.Text.Trim())))
            .Where(found => found.Rank < 2)
            .OrderBy(found => found.Rank)
            .Select(found => found.Item);
        return (Bin() is { } bin ? here.Prepend(bin) : here).DistinctBy(item => item.Id).ToList();
    }

    private static int Rank(string noun) => Bins.Contains(noun) ? 0 : Holders.Contains(noun) ? 1 : 2;

    private ShopItem? Bin() => _bin is { } bin && bin.RoomId == game.RoomId ? bin.Bin : null;

    // ---- what you can do ------------------------------------------------------------------

    public Task DropAsync(IReadOnlyList<PackItem> items) => EachAsync("Dropping", "Dropped", items, async item =>
        await KeepsAsync(item) ?? await LetGoAsync(item, $"drop #{item.Id}", leaves: true));

    public Task DiscardAsync(IReadOnlyList<PackItem> items, ShopItem into) => EachAsync("Discarding", "Discarded", items, async item =>
        await KeepsAsync(item) ?? await LetGoAsync(item, Bin()?.Id == into.Id ? $"trash #{item.Id}" : $"_drag #{item.Id} #{into.Id}", leaves: true));

    public Task MoveAsync(IReadOnlyList<PackItem> items, ShopItem into)
    {
        foreach (var there in Working.Length > 0 ? [] : items.Where(item => item.BagId == into.Id))
        {
            Handled?.Invoke(there);
        }

        return EachAsync("Moving", "Moved", [.. items.Where(item => item.BagId != into.Id)], item => LetGoAsync(item, $"_drag #{item.Id} #{into.Id}"), into);
    }

    /// <summary>To whoever buys in this room. What they do not want goes back, and the next is tried.</summary>
    public async Task SellAsync(IReadOnlyList<PackItem> items)
    {
        _unwanted.Clear();
        await SellEachAsync(items);
        var stopped = _stop;
        if (_unwanted.Count == 0 || stopped || BinAsked is null)
        {
            return;
        }

        var sold = Notice;
        if (Bin() is null)
        {
            // You may have come here since the list was read.
            await DoAsync("Looking for a bin", async () =>
            {
                await FindBinAsync();
                return sold;
            });
        }

        if (Bin() is { } bin && BinAsked is not null && await BinAsked([.. _unwanted], bin) is { Count: > 0 } junk)
        {
            await DiscardAsync(junk, bin);
            Tell($"{sold} {Notice}");
        }
    }

    private Task FindBinAsync() => AskAsync("trash", text => text is not null && BinLine().IsMatch(text), quietly: true);

    private Task SellEachAsync(IReadOnlyList<PackItem> items) => EachAsync("Selling", "Sold", items, async item =>
    {
        if (await KeepsAsync(item) is { } kept)
        {
            return kept;
        }

        string?[] before = [game.RightItem?.Id, game.LeftItem?.Id];
        var (answer, offer, paid) = await SellOnceAsync(item);

        // Selling it again takes the offer. Later than 30 seconds that only brings a new one, which is asked about again.
        long? agreed = null;
        while (offer is not null && Holds(item))
        {
            Show($"An offer for the {item.Name}");
            if (OfferMade is null || !await OfferMade(item, offer) || _stop)
            {
                return Outcome.Declined;
            }

            agreed = offer.Silver;
            Show($"Selling the {item.Name}");
            (answer, offer, paid) = await SellOnceAsync(item);
        }

        _silver += paid ?? agreed ?? 0;
        await StowNoteAsync(before);
        if (!Holds(item))
        {
            return Outcome.Done;
        }

        if (answer is null)
        {
            return Outcome.Failed;
        }

        // They buy what is in a container, and hand the container back: never something for the bin.
        if (InspectsLine().IsMatch(answer))
        {
            return TakesLine().IsMatch(answer) ? Outcome.Emptied : Outcome.Unwanted;
        }

        _unwanted.Add(new Unwanted(item, answer, JunkLine().IsMatch(answer)));
        return Outcome.Unwanted;
    });

    // Large sums come as a note, which would keep the hand from taking the next one.
    private async Task StowNoteAsync(string?[] before)
    {

        if (new[] { game.RightItem, game.LeftItem }.FirstOrDefault(held => held is not null && !before.Contains(held.Id)) is { } note)
        {
            await PromptAsync();
            if (!await AskAsync($"stow #{note.Id}", text => text is null && game.RightItem?.Id != note.Id && game.LeftItem?.Id != note.Id))
            {
                _halt = $"The {note.Name} you were paid with is still in your hand. {Refusal(string.Empty)}".Trim();
            }
        }
    }

    /// <summary>The answer is null when nobody buys here.</summary>
    private async Task<(string? Answer, BuyerOffer? Offer, long? Paid)> SellOnceAsync(PackItem item)
    {
        var asked = false;
        var last = string.Empty;
        var answer = string.Empty;
        BuyerOffer? offer = null;
        long? paid = null;
        await PromptAsync();
        await AskAsync($"sell #{item.Id}", text =>
        {
            if (text is null)
            {
                return asked || !Holds(item);
            }

            if (SellLine().IsMatch(text))
            {
                asked = true;
            }
            else if (asked && ResellLine().IsMatch(text))
            {
                offer = new BuyerOffer(last, SilverIn(OfferedLine().Match(last)));
            }
            else if (asked && answer.Length == 0)
            {
                answer = text.Trim();
            }

            paid ??= SilverIn(PaidLine().Match(text));
            last = text.Trim();
            return false;
        });
        return (asked ? answer : null, offer, paid);
    }

    private static long? SilverIn(Match match) =>
        match.Success && long.TryParse(match.Groups[1].Value, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var silver) ? silver : null;

    /// <summary>Offers one item, and the next once that is accepted.</summary>
    public Task GiveAsync(IReadOnlyList<PackItem> items, string typed)
    {
        var name = typed.Trim();
        if (!CharacterName().IsMatch(name))
        {
            Tell("Type the name of who to give it to.");
            return Task.CompletedTask;
        }

        name = char.ToUpperInvariant(name[0]) + name[1..].ToLowerInvariant();
        return EachAsync("Giving", $"Gave {name}", items, item => OfferAsync(item, name));
    }

    /// <summary>After the item it is busy with. An offer still open is taken back.</summary>
    public void Stop()
    {
        if (Working.Length == 0 || _stop)
        {
            return;
        }

        _stop = true;
        Show("Stopping");
        if (_offering)
        {
            _ = send("cancel");
        }
    }

    private enum Outcome
    {
        Done,
        Kept,
        Unwanted,
        Declined,
        Emptied,
        Failed
    }

    /// <summary>Takes each in hand and does the step with it. What the step leaves in hand goes back where it was.</summary>
    private Task EachAsync(string doing, string done, IReadOnlyList<PackItem> items, Func<PackItem, Task<Outcome>> step, ShopItem? into = null) => DoAsync(doing, async () =>
    {
        var count = 0;
        var kept = 0;
        var unwanted = 0;
        var declined = 0;
        var emptied = 0;
        var wrong = string.Empty;
        for (var i = 0; i < items.Count && !_stop && _halt.Length == 0; i++)
        {
            var item = items[i];
            Show($"{doing} the {item.Name} ({i + 1} of {items.Count})");
            if (game.RightHand.Length > 0 && game.LeftHand.Length > 0)
            {
                wrong = "Both your hands are full. Empty one first.";
                break;
            }

            await PromptAsync();
            if (!await AskAsync($"get #{item.Id}", text => text is null && Holds(item)))
            {
                wrong = $"The {item.Name} did not get into your hand. {Refusal("Refresh the list if it has moved.")}";
                break;
            }

            await PromptAsync();
            var outcome = await step(item);
            if (outcome == Outcome.Done)
            {
                count++;
                Handled?.Invoke(item);
                var at = _items.FindIndex(other => other.Id == item.Id);
                if (at >= 0 && into is not null && !IsIgnored(into))
                {
                    _items[at] = item with { BagId = into.Id };
                }
                else if (at >= 0)
                {
                    _items.RemoveAt(at);
                }

                continue;
            }

            if (outcome == Outcome.Failed && !_stop)
            {
                wrong = $"Stopped at the {item.Name}. {Refusal("The story shows what the game said.")}";
            }

            // It may have left your hand late.
            if (Holds(item))
            {
                await PromptAsync();
                await AskAsync($"_drag #{item.Id} #{item.BagId}", text => text is null && !Holds(item));
                if (Holds(item))
                {
                    wrong = $"{wrong} You still hold the {item.Name}: it did not go back.".Trim();
                    break;
                }
            }

            if (outcome == Outcome.Failed)
            {
                break;
            }

            kept += outcome == Outcome.Kept ? 1 : 0;
            unwanted += outcome == Outcome.Unwanted ? 1 : 0;
            declined += outcome == Outcome.Declined ? 1 : 0;
            emptied += outcome == Outcome.Emptied ? 1 : 0;
            Handled?.Invoke(item);
        }

        var said = $"{done} {count} of {items.Count}{(_silver > 0 ? $" for {_silver:N0} silver" : string.Empty)}.";
        if (emptied > 0)
        {
            said += $" Sold things from inside {emptied}.";
        }

        if (unwanted > 0)
        {
            said += $" Put {unwanted} back: not wanted here.";
        }

        if (declined > 0)
        {
            said += $" Put {declined} back: offer turned down.";
        }

        if (kept > 0)
        {
            said += $" Put {kept} back: marked as unsellable.";
        }

        return $"{said} {wrong}{_halt}".Trim();
    });

    /// <summary>The game keeps marked items out of bins, but lets you drop them. Null when it is not marked.</summary>
    private async Task<Outcome?> KeepsAsync(PackItem item)
    {
        bool? marked = null;
        await AskAsync($"mark #{item.Id} status", text =>
        {
            marked = text is null || !MarkLine().IsMatch(text) ? marked : text.Contains("has been marked", StringComparison.Ordinal);
            return marked is not null;
        }, quietly: true);
        await PromptAsync();
        return marked switch { true => Outcome.Kept, false => null, null => Outcome.Failed };
    }

    /// <summary>With the flag SaferDrop on, the game wants the command again for what leaves your inventory. The window has asked already.</summary>
    private async Task<Outcome> LetGoAsync(PackItem item, string command, bool leaves = false)
    {
        var again = false;
        bool Gone(string? text)
        {
            again |= text is not null && AgainLine().IsMatch(text);
            return text is null && (again || !Holds(item));
        }

        await AskAsync(command, Gone);
        if (again && leaves && Holds(item) && !_stop)
        {
            again = false;
            await AskAsync(command, Gone);
        }

        return Holds(item) ? Outcome.Failed : Outcome.Done;
    }

    private async Task<Outcome> OfferAsync(PackItem item, string name)
    {
        if (_stop)
        {
            return Outcome.Failed;
        }

        var accepted = false;
        var said = string.Empty;
        bool Heard(string? text)
        {
            accepted |= text is not null && AcceptedLine().IsMatch(text);
            said = text is not null && EndedLine().IsMatch(text) ? text.Trim() : said;
            return said.Length > 0 || (accepted && text is null && !Holds(item));
        }

        _offering = true;
        try
        {
            var offered = false;
            if (!await AskAsync($"give #{item.Id} to {name}", text => (offered |= text?.StartsWith("You offer ", StringComparison.Ordinal) == true) | Heard(text)) || !offered)
            {
                _refused = said.Length > 0 ? said : _refused;
                return Outcome.Failed;
            }

            Show($"Waiting for {name} to accept the {item.Name}");

            // Some say yes at once, in the same breath as the offer.
            if (!Heard(null))
            {
                await AskAsync(null, text => Heard(text) || (_stop && text is null), patience: OfferPatience);
            }
        }
        finally
        {
            _offering = false;
        }

        if (accepted && !Holds(item))
        {
            return Outcome.Done;
        }

        _refused = said.Length > 0 ? said : $"{name} did not accept it.";
        return Outcome.Failed;
    }

    private bool Holds(PackItem item) => game.RightItem?.Id == item.Id || game.LeftItem?.Id == item.Id;

    private string Refusal(string otherwise) => _refused.Length > 0 ? $"The game said: {_refused}" : otherwise;

    // ---- what the game says ---------------------------------------------------------------

    /// <summary>Hears each line before the story shows it. True hides it: it answers something nobody typed.</summary>
    public bool TakeLine(IReadOnlyList<FeedSegmentViewModel> segments)
    {
        if (Working.Length == 0)
        {
            return false;
        }

        var text = string.Concat(segments.Select(segment => segment.Text)).Trim();
        var links = segments.OfType<FeedLinkSegmentViewModel>().Where(link => link.ObjectId is { Length: > 0 });
        var ours = false;
        if (_readingBags && BagsLine().IsMatch(text))
        {
            AllBags.AddRange(links.Where(link => link.ObjectId![0] != '-' && !AllBags.Exists(bag => bag.Id == link.ObjectId))
                .Select(link => new ShopItem(link.ObjectId!, Article().Replace(link.Text.Trim(), string.Empty))));
            ours = true;
        }
        else if (BinLine().IsMatch(text))
        {
            _bin = links.FirstOrDefault() is { } bin ? (game.RoomId, new ShopItem(bin.ObjectId!, Article().Replace(bin.Text.Trim(), string.Empty))) : null;
            ours = true;
        }
        else if (InsideLine().IsMatch(text) || MarkLine().IsMatch(text))
        {
            ours = true;
            if (CategoryLine().Match(text) is { Success: true } category)
            {
                foreach (var link in links)
                {
                    _categories[link.ObjectId!] = category.Groups[1].Value;
                }
            }
        }

        var hide = ours && _hiding;
        _answered |= hide;
        if (RoundtimeLine().Match(text) is { Success: true } wait)
        {
            _roundtime = int.Parse(wait.Groups[1].Value, CultureInfo.InvariantCulture);
        }
        else if (RefusalLine().IsMatch(text))
        {
            _refused = text;
        }

        Hear(text);
        return hide;
    }

    public void OnPrompt()
    {
        _prompts++;
        Hear(null);
    }

    /// <summary>Another character, or the connection is gone.</summary>
    public void Forget()
    {
        _stop = true;
        AllBags.Clear();
        _items.Clear();
        _bin = null;
        Notice = string.Empty;
        _waiting?.Done.TrySetResult();
        Changed?.Invoke();
    }

    // ---- asking ---------------------------------------------------------------------------

    /// <summary>Waits for the end of the answer: nothing more is sent while the game still speaks.</summary>
    private Task PromptAsync() => _prompts > _answeredAt ? Task.CompletedTask : AskAsync(null, text => text is null);

    /// <summary>Sends one command, again after any roundtime. False when nothing that was heard, null for a prompt, was the answer.</summary>
    private async Task<bool> AskAsync(string? command, Func<string?, bool> heard, bool quietly = false, TimeSpan? patience = null)
    {
        for (var tries = 0; ; tries++)
        {
            var good = false;
            var done = new TaskCompletionSource();
            (_answered, _roundtime) = (false, 0);
            if (command is not null)
            {
                _refused = string.Empty;
            }

            _hiding = quietly;
            _waiting = (text => (good = heard(text)) || (command is not null && (_roundtime > 0 || _refused.Length > 0)), done);
            if (command is not null)
            {
                await (quietly ? sendQuietly : send)(command);
            }

            await Task.WhenAny(done.Task, Task.Delay(patience ?? Patience));
            _waiting = null;
            if (good || _roundtime == 0 || tries == 4 || _stop)
            {
                return good;
            }

            await Task.Delay(TimeSpan.FromSeconds(Math.Min(_roundtime, 30)));
        }
    }

    private void Hear(string? text)
    {
        // Answered once is enough: more can come in before the next step gets its turn.
        if (_waiting is { } waiting && waiting.Heard(text))
        {
            _waiting = null;

            // A prompt is the end of an answer. After a line, one is still to come.
            _answeredAt = text is null ? _prompts - 1 : _prompts;
            waiting.Done.TrySetResult();
        }
    }

    private async Task DoAsync(string what, Func<Task<string>> steps)
    {
        if (Working.Length > 0)
        {
            return;
        }

        (_stop, _refused, _halt, _silver, Notice) = (false, string.Empty, string.Empty, 0, string.Empty);
        Show(what);
        var said = string.Empty;
        try
        {
            said = await steps();
            await PromptAsync();
        }
        finally
        {
            Working = string.Empty;
            _readingBags = _hiding = false;
            Tell(said);
        }
    }

    private void Show(string working)
    {
        Working = working;
        Changed?.Invoke();
    }

    private void Tell(string notice)
    {
        Notice = notice;
        Changed?.Invoke();
    }

    [GeneratedRegex(@"^You are (?:holding|wearing|carrying) ")]
    private static partial Regex BagsLine();

    [GeneratedRegex(@"^(?:You could discard items in |You do not notice a trash receptacle)")]
    private static partial Regex BinLine();

    // "In the wooden coffer you see ...", or sorted: "In the satchel:", "Weapons [1]: a discus", "Total items: 1".
    [GeneratedRegex(@"^(?:In the .+(?::$| you see )|There is nothing in |That is closed\.|[A-Z][A-Za-z' /-]* \[\d+\]: |Total items: \d)")]
    private static partial Regex InsideLine();

    [GeneratedRegex(@"^([A-Z][A-Za-z' /-]*) \[\d+\]: ")]
    private static partial Regex CategoryLine();

    [GeneratedRegex(@"(?:has been|is not) marked as unsellable")]
    private static partial Regex MarkLine();

    [GeneratedRegex(@"^You (?:offer to sell your .+ to |ask .+ would like to buy )")]
    private static partial Regex SellLine();

    [GeneratedRegex(@"^\[To accept the offered price, attempt to resell it again")]
    private static partial Regex ResellLine();

    // From the logs of many sales, and from eloot. Not "Not my line", "not quite my field" or "I have no use for that": another buyer may.
    [GeneratedRegex(@"not a junkshop|\bworthless\b|don't buy trash")]
    private static partial Regex JunkLine();

    [GeneratedRegex(@"\binspects the contents carefully\b")]
    private static partial Regex InspectsLine();

    [GeneratedRegex(@"\bremoves the \w+ s?he is interested in\b")]
    private static partial Regex TakesLine();

    [GeneratedRegex(@"\boffer you ([\d,]+) silver")]
    private static partial Regex OfferedLine();

    [GeneratedRegex(@"\b(?:hands you|along with|note for)(?: an? [^\d""]+ for)? ([\d,]+) silver")]
    private static partial Regex PaidLine();

    [GeneratedRegex(@"repeat the command in the next \d+ seconds")]
    private static partial Regex AgainLine();

    [GeneratedRegex(@"^\.\.\.wait (\d{1,3}) seconds?\.")]
    private static partial Regex RoundtimeLine();

    [GeneratedRegex(@"^(?:Get what\?|I could not find what you were referring to|What were you referring to|You need a free hand |That is closed\.|You can't |You cannot |You are unable to )|\bwon't fit in |does not appear to be a suitable container|and stop yourself")]
    private static partial Regex RefusalLine();

    [GeneratedRegex(@"^[A-Z][a-z]+ has accepted your offer")]
    private static partial Regex AcceptedLine();

    [GeneratedRegex(@"^[A-Z][a-z]+ has declined (?:the|your) offer|^Your offer to .+ has expired")]
    private static partial Regex EndedLine();

    [GeneratedRegex(@"^(?:an?|some|the)\s+")]
    private static partial Regex Article();

    [GeneratedRegex(@"^[A-Za-z]{2,}$")]
    private static partial Regex CharacterName();
}
