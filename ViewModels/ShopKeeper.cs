using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>Something in a container.</summary>
public sealed record ShopItem(string Id, string Name);

/// <summary>A piece of furniture in a shop. Word is what the game calls it for short: "counter".</summary>
public sealed record ShopSpot(string Id, string Name, string Word, string RoomId)
{
    /// <summary>Two rooms can have the same counter.</summary>
    public string Key => $"{RoomId}|{Name}";
}

/// <summary>Alike items picked out to be put up for sale.</summary>
public sealed class ShopLot(string name, IReadOnlyList<string> ids)
{
    public string Name { get; } = name;

    public List<string> Ids { get; } = [.. ids];

    /// <summary>How many of them to list.</summary>
    public int Count { get; set; } = ids.Count;

    /// <summary>For each one, as typed.</summary>
    public string Price { get; set; } = string.Empty;

    /// <summary>The container of yours it is in.</summary>
    public string? BagId { get; set; }

    /// <summary>The key of the furniture to put it in or on.</summary>
    public string Spot { get; set; } = string.Empty;
}

/// <summary>
/// Your shop: what SHOP INFO, the sign and the furniture say, and the steps to put things up for sale, reprice them and
/// pull them. Commands go out one at a time, and each waits for the game's answer. Used on the UI thread only.
/// </summary>
public sealed partial class ShopKeeper
{
    /// <summary>Of each sale, up to TaxCap: https://gswiki.play.net/Player_run_shop.</summary>
    private const long TaxCap = 1_000_000;

    private static readonly string[] Holders =
    [
        "counter", "footlocker", "table", "shelf", "shelves", "case", "chest", "rack", "crate", "barrel", "trunk", "wardrobe", "armoire", "cabinet",
        "bin", "basket", "stand", "desk", "display", "cupboard", "bookcase", "bookshelf", "dresser", "pedestal", "tray", "box", "bench", "cart", "hutch", "sideboard"
    ];

    // Things stand on these, and in all others.
    private static readonly string[] Tops =
        ["counter", "table", "shelf", "shelves", "rack", "stand", "desk", "display", "bookcase", "bookshelf", "pedestal", "tray", "bench", "cart", "sideboard"];

    /// <summary>The game's words for directions, the way back, and what we call the room there.</summary>
    private static readonly Dictionary<string, (string Back, string Name)> Ways = new()
    {
        ["n"] = ("s", "North"), ["s"] = ("n", "South"), ["e"] = ("w", "East"), ["w"] = ("e", "West"), ["ne"] = ("sw", "Northeast"),
        ["sw"] = ("ne", "Southwest"), ["nw"] = ("se", "Northwest"), ["se"] = ("nw", "Southeast"), ["up"] = ("down", "Up"), ["down"] = ("up", "Down")
    };

    /// <summary>The most rooms a shop can have.</summary>
    private const int MostRooms = 3;

    private static readonly string[] Scenery = ["floor", "wall", "walls", "ceiling", "roof", "door", "window"];

    private readonly GameState _game;
    private readonly Func<HudSettings> _settings;
    private readonly Func<string, Task> _send;
    private readonly Action _save;
    private readonly Dictionary<string, long> _prices = [];
    private readonly Dictionary<string, long> _pricesByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _stacked = [];
    private readonly Dictionary<string, List<ShopSpot>> _furniture = [];
    private readonly List<string> _signRead = [];
    private (Func<string?, bool> Heard, TaskCompletionSource Done)? _waiting;
    private List<string>? _section;
    private bool _ownersSign;
    private bool _readingSign;
    private bool _readingPrices;
    private bool _readingBags;
    private string? _pulledId;
    private readonly Dictionary<string, Dictionary<string, string>> _told = [];
    private List<string>? _about;
    private bool _aboutHidden;
    private int _pricesRead;
    private int _signsRead;
    private int _prompts;
    private int _answeredAt;

    public ShopKeeper(GameState game, Func<HudSettings> settings, Func<string, Task> send, Action save)
    {
        (_game, _settings, _send, _save) = (game, settings, send, save);
    }

    public event Action? Changed;

    /// <summary>Sends a command that is not shown in the story.</summary>
    public Func<string, Task>? SendQuietly { get; init; }

    /// <summary>How long to wait for the game's answer to one command.</summary>
    public TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(6);

    public string Entry { get; private set; } = string.Empty;

    public string Owner { get; private set; } = string.Empty;

    public List<string> Partners { get; } = [];

    public List<string> Banned { get; } = [];

    /// <summary>Null until SHOP INFO has said.</summary>
    public long? Silver { get; private set; }

    public string Rent { get; private set; } = string.Empty;

    public string Sign { get; private set; } = string.Empty;

    /// <summary>What went wrong last, or what was done.</summary>
    public string Notice { get; private set; } = string.Empty;

    /// <summary>What it is doing now. Empty when it is done.</summary>
    public string Working { get; private set; } = string.Empty;

    public List<ShopLot> Lots { get; } = [];

    /// <summary>The containers you hold or wear. Null until asked for.</summary>
    public List<ShopItem>? Bags { get; private set; }

    // ---- the room -------------------------------------------------------------------------

    public ShopRoom? Room => _settings().ShopRooms.Find(room => room.Id == _game.RoomId);

    public bool CanLock => _game.RoomId is { Length: > 0 } and not "0";

    /// <summary>Marks the room you are in as part of your shop. Nothing is sold or pulled anywhere else.</summary>
    public void Lock()
    {
        if (!CanLock || Room is not null)
        {
            return;
        }

        AddRoom();
        _save();
        Tell(string.Empty);
    }

    private ShopRoom AddRoom()
    {
        var room = new ShopRoom
        {
            Id = _game.RoomId,
            Title = RoomNote().Replace(_game.RoomTitle, string.Empty).Trim('[', ']', ' '),
            Spots = Furniture().Where(spot => Holders.Contains(spot.Word)).Select(spot => spot.Name).ToList(),
            Main = _game.Exits.Contains("out")
        };
        _settings().ShopRooms.Add(room);
        return room;
    }

    /// <summary>The locked rooms: the one you are in, and those there is a known way to from here.</summary>
    public List<ShopRoom> Rooms() => Room is { } here ? [here, .. _settings().ShopRooms.Where(room => room != here && Path(here.Id, room.Id) is not null)] : [];

    /// <summary>"Main", or its direction from there.</summary>
    public string Label(ShopRoom room)
    {
        if (room.Main)
        {
            return "Main";
        }

        var way = _settings().ShopRooms.Where(other => other.Main).SelectMany(main => main.Exits).FirstOrDefault(exit => exit.Value == room.Id).Key;
        return way is not null ? Ways.GetValueOrDefault(way, (string.Empty, way)).Item2 : room.Title.Length > 0 ? room.Title : "Shop room";
    }

    public void Unlock(ShopRoom room)
    {
        _settings().ShopRooms.Remove(room);
        _save();
        Tell(string.Empty);
    }

    public void SetSpot(ShopSpot spot, bool sells)
    {
        if (_settings().ShopRooms.Find(room => room.Id == spot.RoomId) is not { } room)
        {
            return;
        }

        room.Spots.Remove(spot.Name);
        if (sells)
        {
            room.Spots.Add(spot.Name);
        }

        _save();
        Tell(string.Empty);
    }

    /// <summary>What the room's description mentions, but for its floor and walls.</summary>
    public List<ShopSpot> Furniture()
    {
        var here = ReadFurniture();
        if (here.Count > 0)
        {
            _furniture[_game.RoomId] = here;
        }

        return here;
    }

    /// <summary>What was in that room when you were last there.</summary>
    public List<ShopSpot> Furniture(ShopRoom room) => room.Id == _game.RoomId ? Furniture() : _furniture.GetValueOrDefault(room.Id) ?? [];

    private List<ShopSpot> ReadFurniture() =>
        _game.RoomParts.GetValueOrDefault("desc")?.Segments
            .OfType<FeedLinkSegmentViewModel>()
            .Where(link => link.ObjectId is { Length: > 1 } id && id[0] == '-' && link.Noun is { Length: > 0 } noun && !Scenery.Contains(noun))
            .Select(link => new ShopSpot(link.ObjectId!, link.Text.Trim(), link.Noun!.ToLowerInvariant(), _game.RoomId))
            .DistinctBy(spot => spot.Id)
            .ToList() ?? [];

    /// <summary>The furniture here that you sell from.</summary>
    public List<ShopSpot> Spots() => Room is { } room ? Spots(room) : [];

    /// <summary>The furniture you sell from in that room. Without an id when you have not been there yet.</summary>
    public List<ShopSpot> Spots(ShopRoom room) => Furniture(room) is { Count: > 0 } known
        ? known.Where(spot => room.Spots.Contains(spot.Name)).ToList()
        : room.Id == _game.RoomId ? [] : room.Spots.Select(name => new ShopSpot(string.Empty, name, name.Split(' ')[^1].ToLowerInvariant(), room.Id)).ToList();

    public List<ShopSpot> AllSpots() => Rooms().SelectMany(Spots).ToList();

    // ---- what is where --------------------------------------------------------------------

    /// <summary>What the game last listed in it. Null when it has not been looked in.</summary>
    public IReadOnlyList<ShopItem>? In(string containerId) => _game.Containers.GetValueOrDefault(containerId);

    public long? PriceOf(ShopItem item) =>
        _prices.TryGetValue(item.Id, out var price) || _pricesByName.TryGetValue(item.Name, out price) ? price : null;

    /// <summary>How many alike items are for sale. The shop puts them in one stack, and SHOP INVENTORY says how many that is.</summary>
    public int CountOf(IReadOnlyList<ShopItem> alike) => Math.Max(alike.Count, alike.Sum(item => _stacked.GetValueOrDefault(item.Id)));

    /// <summary>Alike items at the same price, as one.</summary>
    public List<List<ShopItem>> Alike(IEnumerable<ShopItem> items) => items.GroupBy(item => (Kind(item), PriceOf(item))).Select(group => group.ToList()).ToList();

    /// <summary>Everything for sale in the rooms read so far. Unpriced ones are in the count, but not in the value.</summary>
    public (int Count, long Value, long AfterTax, int Unpriced) Listed()
    {
        (int Count, long Value, long AfterTax, int Unpriced) sum = default;
        foreach (var alike in AllSpots().SelectMany(spot => Alike(In(spot.Id) ?? [])))
        {
            var count = CountOf(alike);
            sum.Count += count;
            if (PriceOf(alike[0]) is { } price)
            {
                sum.Value += count * price;
                sum.AfterTax += count * AfterTax(price);
            }
            else
            {
                sum.Unpriced += count;
            }
        }

        return sum;
    }

    /// <summary>True if the name has every word typed, in any order: "gold ring" finds "ring of gold".</summary>
    public static bool Matches(string name, string? typed) =>
        (typed ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>The same nouns as Lich's list of scrolls.</summary>
    public static bool IsScroll(string name) => ScrollName().IsMatch(name);

    /// <summary>What makes items alike. Scrolls never are: the same name can hold other spells.</summary>
    public static string Kind(ShopItem item) => IsScroll(item.Name) ? item.Id : item.Name.ToLowerInvariant();

    /// <summary>A lot for each different name, in the order they lie there. Every scroll is its own.</summary>
    public static List<ShopLot> Unique(IEnumerable<ShopItem> items) =>
        items.GroupBy(Kind).Select(alike => new ShopLot(alike.First().Name, [.. alike.Select(item => item.Id)])).ToList();

    public static long AfterTax(long price) => price - Math.Min(TaxCap, price * 3 / 100);

    /// <summary>"125,000,000", "125m", "1.5m" or "250k" in silvers. Null for anything else.</summary>
    public static long? ReadPrice(string? text)
    {
        if (PriceText().Match((text ?? string.Empty).Replace(",", string.Empty).Trim()) is not { Success: true } match ||
            !decimal.TryParse(match.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
        {
            return null;
        }

        number *= match.Groups[2].Value.ToLowerInvariant() switch { "k" => 1_000, "m" => 1_000_000, _ => 1 };
        return number is >= 1 and <= 100_000_000_000 && number == decimal.Truncate(number) ? (long)number : null;
    }

    public void AddLots(IEnumerable<ShopLot> lots)
    {
        Lots.AddRange(lots);
        Changed?.Invoke();
    }

    public void LeaveOut(ShopLot lot)
    {
        Lots.Remove(lot);
        Changed?.Invoke();
    }

    // ---- what you can do ------------------------------------------------------------------

    /// <summary>Walks each way but out, locks the rooms there and keeps the directions.</summary>
    public Task FindRoomsAsync() => DoAsync("Looking for your other rooms", async () =>
    {
        // Side rooms never have a way out of the shop, so every other way leads to one of its rooms.
        var said = await ExploreAsync(Room!, []);
        _save();
        return said ?? $"Your shop has {Rooms().Count} {(Rooms().Count == 1 ? "room" : "rooms")}: {string.Join(", ", Rooms().Select(Label))}.";
    });

    /// <summary>Null when all went well.</summary>
    private async Task<string?> ExploreAsync(ShopRoom room, HashSet<string> seen)
    {
        seen.Add(room.Id);
        room.Main = _game.Exits.Contains("out");
        var ways = _game.Exits.Where(way => Ways.ContainsKey(way)).ToList();
        foreach (var gone in room.Exits.Keys.Except(ways).ToList())
        {
            room.Exits.Remove(gone);
        }

        // The way we came is known already.
        foreach (var way in ways.Where(way => !(room.Exits.TryGetValue(way, out var there) && seen.Contains(there))))
        {
            if (seen.Count >= MostRooms)
            {
                break;
            }

            if (!await StepAsync(way))
            {
                return $"Could not walk {Ways[way].Name.ToLowerInvariant()}.";
            }

            var next = Room ?? AddRoom();
            room.Exits[way] = next.Id;
            next.Exits[Ways[way].Back] = room.Id;
            if (!seen.Contains(next.Id) && await ExploreAsync(next, seen) is { } said)
            {
                return said;
            }

            if (!await StepAsync(Ways[way].Back) || _game.RoomId != room.Id)
            {
                return $"The way back from the {Ways[way].Name.ToLowerInvariant()} room is not {Ways[Ways[way].Back].Name.ToLowerInvariant()}.";
            }
        }

        return null;
    }

    /// <summary>Asks the game about the shop and its sign, then what is for sale in each room, and the prices.</summary>
    public Task RefreshAsync() => DoAsync("Reading the shop", async () =>
    {
        if (!await AskAsync("shop info", text => text?.StartsWith("Time since last SHOP checkin", StringComparison.OrdinalIgnoreCase) == true))
        {
            return "The game did not show SHOP INFO. Are you in your shop?";
        }

        await PromptAsync();
        if (SignHere() is { } sign)
        {
            await ReadSignAsync(sign);
        }
        else
        {
            Sign = string.Empty;
        }

        _stacked.Clear();
        var said = string.Empty;
        foreach (var room in Rooms())
        {
            if (!await GoAsync(room.Id))
            {
                return NoWay(room);
            }

            foreach (var spot in Spots())
            {
                await LookAsync(spot.Id, Tops.Contains(spot.Word));
            }

            if (Spots().All(spot => In(spot.Id) is not { Count: > 0 }))
            {
                continue;
            }

            // It only tells about the room you are in.
            _readingPrices = true;
            _pricesRead = 0;
            if (!await AskAsync("shop inventory", text => text is null && _pricesRead > 0))
            {
                said = "The prices in SHOP INVENTORY could not be read. INSPECT an item to see its price here.";
            }

            _readingPrices = false;
        }

        return said;
    });

    /// <summary>Asks which of your things are containers.</summary>
    public Task FindBagsAsync() => DoAsync("Finding your containers", async () =>
    {
        (Bags, _readingBags) = ([], true);
        await AskAsync("inventory containers", text => text is null && Bags.Count > 0);
        _readingBags = false;
        return Bags.Count > 0 ? string.Empty : "INVENTORY CONTAINERS named no containers.";
    }, anywhere: true);

    /// <summary>Looks into something you carry.</summary>
    public Task OpenAsync(string containerId) => DoAsync("Looking inside", async () =>
        await LookAsync(containerId, false) ? string.Empty : "The game did not list what is in there. It may be closed.", anywhere: true);

    /// <summary>Puts every lot up for sale. Stops at the first thing that does not go as it should.</summary>
    public Task ListAsync() => DoAsync("Listing", async () =>
    {
        foreach (var lot in Lots)
        {
            if (ReadPrice(lot.Price) is null)
            {
                return $"Set a price for the {lot.Name}.";
            }

            if (!AllSpots().Exists(spot => spot.Key == lot.Spot))
            {
                return $"Pick where the {lot.Name} goes.";
            }
        }

        var listed = 0;
        var unsure = new HashSet<string>();

        // One room after the other, this one first.
        var rooms = Rooms();
        foreach (var (lot, room) in Lots.Select(lot => (lot, room: rooms.Find(room => lot.Spot.StartsWith(room.Id + "|", StringComparison.Ordinal))!)).OrderBy(both => rooms.IndexOf(both.room)).ToList())
        {
            if (!await GoAsync(room.Id))
            {
                return NoWay(room);
            }

            var price = ReadPrice(lot.Price)!.Value;
            var priced = false;
            while (lot.Count > 0 && lot.Ids.Count > 0)
            {
                if (Spots().Find(there => there.Key == lot.Spot) is not { } spot)
                {
                    return "You are not in that room of your shop any more.";
                }

                // SHOP SELL takes whatever the right hand holds.
                if (_game.RightHand.Length > 0)
                {
                    return "Empty your right hand first.";
                }

                var id = lot.Ids[0];
                if (!await AskAsync($"get #{id}", text => text is null && _game.RightHand.Length > 0) || !lot.Name.Contains(_game.RightHand, StringComparison.OrdinalIgnoreCase))
                {
                    return $"The {lot.Name} did not get into your right hand.";
                }

                var word = Spots().Count(other => other.Word == spot.Word) > 1 ? spot.Name : spot.Word;
                long? sold = null;
                var joined = false;
                await AskAsync($"shop sell {price} {(Tops.Contains(spot.Word) ? "on" : "in")} {word}", text =>
                    text is not null && ((sold = PriceIn(ListedLine().Match(text))) is not null || (joined = JoinedLine().IsMatch(text))));
                if (joined)
                {
                    // No price is said then: it goes by the stack's. Ours, if we began it just now.
                    lot.Ids.RemoveAt(0);
                    lot.Count--;
                    listed++;
                    if (!priced)
                    {
                        unsure.Add(lot.Name);
                    }

                    continue;
                }

                if (sold is null)
                {
                    return $"The game did not say the {lot.Name} is for sale. It is still in your hand.";
                }

                if (sold != price)
                {
                    return $"The {lot.Name} went up for {sold:N0} instead of {price:N0}. Check it.";
                }

                priced = true;
                lot.Ids.RemoveAt(0);
                lot.Count--;
                listed++;
            }

            Lots.Remove(lot);
        }

        return listed == 0 ? "Pick something to sell first."
            : unsure.Count == 0 ? $"Listed {listed}."
            : $"Listed {listed}. These went with others already there, and the game did not say at what price: {string.Join(", ", unsure)}. Read the shop to check.";
    });

    /// <summary>Gives alike items the same new price.</summary>
    public Task PriceAsync(IReadOnlyList<ShopItem> items, string typed) => DoAsync("Pricing", async () =>
    {
        var item = items[0];
        if (ReadPrice(typed) is not { } price)
        {
            return "Type a price such as 125,000, 250k or 1.5m.";
        }

        if (HasIt(item) is { } room && !await GoAsync(room.Id))
        {
            return NoWay(room);
        }

        foreach (var each in items)
        {
            await PromptAsync();
            long? now = null;
            await AskAsync($"shop price #{each.Id} {price}", text => (now = text is null ? null : PriceIn(RepricedLine().Match(text))) is not null);
            if (now != price)
            {
                return now is null ? $"The game did not change the price of the {item.Name}." : $"The {item.Name} now sells for {now:N0} instead of {price:N0}. Check it.";
            }
        }

        return $"The {item.Name} now sells for {price:N0}{(items.Count > 1 ? $" each, all {items.Count}" : string.Empty)}.";
    });

    /// <summary>Takes alike items out of the shop, and puts them in a container of yours if you name one. Without one, only the first. Count can be more than the items named, for a stack.</summary>
    public Task PullAsync(IReadOnlyList<ShopItem> items, string? intoId, int count = 0) => DoAsync("Pulling", async () =>
    {
        var item = items[0];
        if (_game.RightHand.Length > 0 && _game.LeftHand.Length > 0)
        {
            return "Empty a hand first.";
        }

        if (HasIt(item) is { } room && !await GoAsync(room.Id))
        {
            return NoWay(room);
        }

        var spot = Spots().Find(there => In(there.Id)?.Any(lying => lying.Id == item.Id) == true);
        count = Math.Max(count, items.Count);
        for (var pulled = 0; pulled < count; pulled++)
        {
            await PromptAsync();
            var each = items.ElementAtOrDefault(pulled);
            if (each is null && spot is not null)
            {
                // A stack shows as one item, and only once that is gone does the next one show.
                await LookAsync(spot.Id, Tops.Contains(spot.Word));
                each = In(spot.Id)?.FirstOrDefault(lying => Kind(lying) == Kind(item));
            }

            if (each is null)
            {
                return $"Pulled {pulled} of the {item.Name}. No more were there.";
            }

            _pulledId = null;
            if (!await AskAsync($"pull #{each.Id}", text => text?.StartsWith("You pull ", StringComparison.Ordinal) == true))
            {
                return $"The game did not say you pulled the {item.Name}.";
            }

            _stacked.Remove(each.Id);
            if (intoId is null)
            {
                return $"You hold the {item.Name}.{(count > 1 ? " Pick a container to pull more than one." : string.Empty)}";
            }

            await PromptAsync();
            var held = _pulledId ?? each.Id;
            if (!await AskAsync($"_drag #{held} #{intoId}", text => text is null && !Holds(held)))
            {
                return $"Pulled the {item.Name}, but it is still in your hand.";
            }
        }

        return count > 1 ? $"Pulled {count} of the {item.Name}." : $"Pulled the {item.Name}.";
    });

    public Task MoveSilverAsync(string typed, bool deposit) => DoAsync(deposit ? "Depositing" : "Withdrawing", async () =>
    {
        if (ReadPrice(typed) is not { } amount)
        {
            return "Type an amount such as 125,000, 250k or 1.5m.";
        }

        if (!deposit && amount > Silver)
        {
            return $"The shop has {Silver:N0}.";
        }

        var before = Silver;
        await AskAsync($"shop {(deposit ? "deposit" : "withdraw")} {amount}", text => text is null);
        await AskInfoAsync();
        return Silver == before ? "The shop's silver did not change. See what the game said." : $"The shop now has {Silver:N0}.";
    });

    /// <summary>Lines in the text become the game's "]]". Empty text takes the sign away.</summary>
    public Task SetSignAsync(string text) => DoAsync("Changing the sign", async () =>
    {
        var words = string.Join("]]", text.ReplaceLineEndings("\n").Trim().Split('\n').Select(line => line.TrimEnd()));
        await AskAsync($"shop sign {(words.Length == 0 ? "clear" : words)}", heard => heard is null);
        Sign = string.Empty;
        if (words.Length > 0 && SignHere() is { } sign)
        {
            await ReadSignAsync(sign);
        }

        return string.Empty;
    });

    public Task SetPartnerAsync(string name, bool partner) => DoAsync("Changing partners", async () =>
    {
        if (!CharacterName().IsMatch(name))
        {
            return "Type the character's name.";
        }

        await AskAsync($"shop partner {name}{(partner ? string.Empty : " clear")}", text => text is null);
        await AskInfoAsync();
        return partner && !Partners.Contains(name, StringComparer.OrdinalIgnoreCase) ? $"{name} is not listed yet: they may have to accept." : string.Empty;
    });

    // ---- about an item --------------------------------------------------------------------

    /// <summary>All the game has said about it when asked. Null when it was never asked.</summary>
    public string? Told(ShopItem item) => _told.TryGetValue(item.Id, out var told) ? string.Join("\n\n", told.Values) : null;

    /// <summary>RECALL, INSPECT, ANALYZE or READ, picked from the menu: the answer shows in the story too. Something the game wants held is taken out of its container for it, and put back.</summary>
    public Task AskAboutAsync(ShopItem item, string verb, string? bagId) => DoAsync($"{verb} {item.Name}", async () =>
    {
        if (HasIt(item) is { } room && !await GoAsync(room.Id))
        {
            return NoWay(room);
        }

        var said = await AboutAsync(item, verb, hidden: false);
        if (said.Length == 0)
        {
            return $"The game did not answer {verb}.";
        }

        if (bagId is null || !OutOfReach().IsMatch(said))
        {
            return string.Empty;
        }

        if (_game.RightHand.Length > 0 && _game.LeftHand.Length > 0)
        {
            return $"{verb} needs it in your hand. Empty one first.";
        }

        await PromptAsync();
        if (!await AskAsync($"get #{item.Id}", text => text is null && Holds(item.Id)))
        {
            return $"The {item.Name} did not get into your hand.";
        }

        await AboutAsync(item, verb, hidden: false);
        await PromptAsync();
        return await AskAsync($"_drag #{item.Id} #{bagId}", text => text is null && !Holds(item.Id))
            ? string.Empty
            : $"The {item.Name} did not go back: it is still in your hand.";
    }, anywhere: true);

    // The words for putting something away differ: "You put", "You slip a ring beneath your robe". The hand does not lie.
    private bool Holds(string id) => _game.RightItem?.Id == id || _game.LeftItem?.Id == id;

    /// <summary>For the tip that shows over an item: asked once, out of sight. Null when busy with something else.</summary>
    public async Task<string?> PeekAsync(ShopItem item, string verb)
    {
        if (Told(item) is null && Working.Length == 0 && (HasIt(item) is not { } room || room.Id == _game.RoomId))
        {
            Working = verb;
            try
            {
                await AboutAsync(item, verb, hidden: true);
            }
            finally
            {
                Working = string.Empty;
            }
        }

        return Told(item);
    }

    private async Task<string> AboutAsync(ShopItem item, string verb, bool hidden)
    {
        List<string> lines = [];
        (_about, _aboutHidden) = (lines, hidden);
        await AskAsync($"{verb.ToLowerInvariant()} #{item.Id}", text => text is null && lines.Count > 0, hidden);
        _about = null;

        // Others may have said something before the answer began.
        var start = lines.FindIndex(line => AnswerStart().IsMatch(line));
        var said = string.Join('\n', lines.Skip(Math.Max(0, start)));
        if (said.Length > 0 && !OutOfReach().IsMatch(said))
        {
            if (!_told.TryGetValue(item.Id, out var told))
            {
                _told[item.Id] = told = [];
            }

            told[verb] = said;
        }

        return said;
    }

    /// <summary>Hears each line before the story shows it. True hides it: it belongs to an answer nobody typed for.</summary>
    public bool TakeLine(string text)
    {
        if (_about is null || text.Trim() is not { Length: > 0 } line || PromptText().IsMatch(line))
        {
            return false;
        }

        _about.Add(line);
        return _aboutHidden && _about.Exists(said => AnswerStart().IsMatch(said));
    }

    // ---- what the game says ---------------------------------------------------------------

    /// <summary>Each line of the story, whether we asked or you typed it yourself.</summary>
    public void OnLine(FeedLineViewModel line)
    {
        var text = string.Concat(line.Segments.Select(segment => segment.Text));
        var item = line.Segments.OfType<FeedLinkSegmentViewModel>().FirstOrDefault(link => link.ObjectId is { Length: > 0 } id && id[0] != '-');
        if (item is not null && text.StartsWith("You pull ", StringComparison.Ordinal))
        {
            _pulledId = item.ObjectId;
        }

        if (_readingBags && BagsLine().IsMatch(text))
        {
            // "You are wearing a leather pack, a silk pouch, and ...": one line for what you hold, one for what you wear.
            Bags!.AddRange(line.Segments.OfType<FeedLinkSegmentViewModel>()
                .Where(link => link.ObjectId is { Length: > 0 } id && id[0] != '-' && !Bags.Exists(bag => bag.Id == id))
                .Select(link => new ShopItem(link.ObjectId!, Bare(link.Text))));
        }
        else if (_readingSign)
        {
            _signRead.Add(text.TrimEnd());
        }
        else if (_ownersSign && SignStart().IsMatch(text))
        {
            _readingSign = true;
        }
        else if (text.Contains("message was posted by the shop owner", StringComparison.Ordinal))
        {
            _ownersSign = true;
        }
        else if (InfoLine().Match(text) is { Success: true } info)
        {
            ReadInfo(info.Groups[1].Value, info.Groups[2].Value.Trim());
        }
        else if (NewPartner().Match(text) is { Success: true } partner)
        {
            // They may take a while to accept.
            if (!Partners.Contains(partner.Groups[1].Value, StringComparer.OrdinalIgnoreCase))
            {
                Partners.Add(partner.Groups[1].Value);
            }

            Tell($"{partner.Groups[1].Value} is now your partner.");
        }
        else if (_section is not null && text.Trim() is { Length: > 0 } names)
        {
            AddNames(names);
        }
        else if (item is not null && (PriceIn(ListedLine().Match(text)) ?? PriceIn(RepricedLine().Match(text)) ?? PriceIn(CostLine().Match(text))) is { } price)
        {
            if (!_prices.TryGetValue(item.ObjectId!, out var old) || old != price)
            {
                _prices[item.ObjectId!] = price;
                Changed?.Invoke();
            }
        }
        else if (_readingPrices && StockLine().Match(text) is { Success: true } stock)
        {
            var each = PriceIn(stock)!.Value;
            _pricesRead++;
            if (item is not null)
            {
                _stacked[item.ObjectId!] = int.Parse(stock.Groups["count"].Value, CultureInfo.InvariantCulture);
            }

            _pricesByName[Bare(stock.Groups[1].Value)] = each;
            if (item is not null)
            {
                _prices[item.ObjectId!] = each;
            }
        }

        Hear(text);
    }

    public void OnPrompt()
    {
        _prompts++;
        if (_readingSign)
        {
            // The prompt itself, ">" or "R>", comes in as a line too.
            if (_signRead.Count > 0 && PromptText().IsMatch(_signRead[^1]))
            {
                _signRead.RemoveAt(_signRead.Count - 1);
            }

            Sign = string.Join('\n', _signRead).Trim();
            _signsRead++;
            Changed?.Invoke();
        }

        _section = null;
        _signRead.Clear();
        _ownersSign = _readingSign = false;
        Hear(null);
    }

    /// <summary>One line of a container's contents: "a white tanto".</summary>
    public static ShopItem? ItemIn(FeedLineViewModel line, string? containerId) =>
        line.Segments.OfType<FeedLinkSegmentViewModel>().FirstOrDefault(link => link.ObjectId is { Length: > 0 }) is { } link && link.ObjectId != containerId
            ? new ShopItem(link.ObjectId!, Bare(string.Concat(line.Segments.Select(segment => segment.Text))))
            : null;

    /// <summary>Another character, or the connection is gone.</summary>
    public void Forget()
    {
        _prices.Clear();
        _furniture.Clear();
        _stacked.Clear();
        Bags = null;
        _told.Clear();
        _about = null;
        _readingBags = false;
        _pricesByName.Clear();
        Partners.Clear();
        Banned.Clear();
        Lots.Clear();
        Entry = Owner = Rent = Sign = string.Empty;
        Silver = null;
        OnPrompt();
        Tell(string.Empty);
    }

    private static string Bare(string name) => Article().Replace(name.Trim(), string.Empty);

    private static long? PriceIn(Match match) =>
        match.Success && long.TryParse(match.Groups["silver"].Value, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var price) ? price : null;

    private void ReadInfo(string label, string value)
    {
        _section = null;
        switch (label)
        {
            case "Shop Entry":
                Entry = value;
                break;
            case "Shop Owner":
                Owner = value;
                break;
            case "Shop partners":
                Partners.Clear();
                _section = Partners;
                AddNames(value);
                break;
            case var banned when banned.StartsWith("Banned from", StringComparison.Ordinal):
                Banned.Clear();
                _section = Banned;
                AddNames(value);
                break;
            case "Owner's silver in shop":
                Silver = long.TryParse(value, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var silver) ? silver : null;
                break;
            case "Time until next Rent collection":
                Rent = value;
                break;
        }

        Changed?.Invoke();
    }

    private void AddNames(string names) =>
        _section!.AddRange(names.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Where(name => CharacterName().IsMatch(name) && !name.Equals("none", StringComparison.OrdinalIgnoreCase)));

    private string? SignHere() =>
        _game.RoomParts.GetValueOrDefault("objs")?.Segments.OfType<FeedLinkSegmentViewModel>().FirstOrDefault(link => link.Noun == "sign")?.ObjectId;

    // ---- walking --------------------------------------------------------------------------

    /// <summary>The directions from one room of the shop to another. Null when there is no known way.</summary>
    private List<string>? Path(string from, string to)
    {
        var ways = new Dictionary<string, List<string>> { [from] = [] };
        var next = new Queue<string>([from]);
        while (next.TryDequeue(out var at) && !ways.ContainsKey(to))
        {
            foreach (var (way, id) in _settings().ShopRooms.Find(room => room.Id == at)?.Exits ?? [])
            {
                if (_settings().ShopRooms.Exists(room => room.Id == id) && ways.TryAdd(id, [.. ways[at], way]))
                {
                    next.Enqueue(id);
                }
            }
        }

        return ways.GetValueOrDefault(to);
    }

    private ShopRoom? HasIt(ShopItem item) =>
        Rooms().Find(room => Spots(room).Exists(spot => In(spot.Id)?.Any(there => there.Id == item.Id) == true));

    private string NoWay(ShopRoom room) => $"Could not get to the {Label(room)} room. If you moved it, press Find my other rooms again.";

    private async Task<bool> GoAsync(string roomId)
    {
        while (_game.RoomId != roomId)
        {
            // Not the room it should be: stop rather than walk on from there.
            if (Path(_game.RoomId, roomId) is not [var way, ..] || !Room!.Exits.TryGetValue(way, out var there) || !await StepAsync(way) || _game.RoomId != there)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>One step. The room is all there once the prompt comes.</summary>
    private async Task<bool> StepAsync(string way)
    {
        var before = _game.RoomId;
        await PromptAsync();
        var moved = await AskAsync(way, text => text is null && _game.RoomId != before);
        Furniture();
        return moved;
    }

    // ---- asking ---------------------------------------------------------------------------

    private async Task AskInfoAsync()
    {
        await AskAsync("shop info", text => text?.StartsWith("Time since last SHOP checkin", StringComparison.OrdinalIgnoreCase) == true);
        await PromptAsync();
    }

    // Prompts come at other times too, so wait for the one after the sign's words.
    private Task ReadSignAsync(string id)
    {
        var before = _signsRead;
        return AskAsync($"read #{id}", text => text is null && _signsRead > before);
    }

    private Task<bool> LookAsync(string id, bool on)
    {
        // The game empties the list and sends it again, which makes a new one.
        var before = In(id);
        return AskAsync($"look {(on ? "on" : "in")} #{id}", text => text is null && !ReferenceEquals(before, In(id)));
    }

    /// <summary>Waits for the end of the answer: nothing more is sent while the game still speaks.</summary>
    private Task PromptAsync() => _prompts > _answeredAt ? Task.CompletedTask : AskAsync(null, text => text is null);

    /// <summary>Sends one command. False when nothing that was heard, null for a prompt, was the answer.</summary>
    private async Task<bool> AskAsync(string? command, Func<string?, bool> heard, bool quietly = false)
    {
        var done = new TaskCompletionSource();
        _waiting = (heard, done);
        if (command is not null)
        {
            await (quietly && SendQuietly is { } hush ? hush : _send)(command);
        }

        var answered = await Task.WhenAny(done.Task, Task.Delay(Patience)) == done.Task;
        _waiting = null;
        return answered;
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

    private async Task DoAsync(string what, Func<Task<string>> steps, bool anywhere = false)
    {
        if (Working.Length > 0)
        {
            return;
        }

        if (Room is null && !anywhere)
        {
            Tell("Lock this room as your shop first.");
            return;
        }

        Working = what;
        Notice = string.Empty;
        Changed?.Invoke();
        var said = string.Empty;
        var start = _game.RoomId;
        try
        {
            said = await steps();

            // Back to where you stood, unless you have left the shop meanwhile.
            if (Room is not null && _game.RoomId != start && !await GoAsync(start))
            {
                said = $"{said} Could not walk back to where you were.".Trim();
            }
        }
        finally
        {
            Working = string.Empty;
            _readingPrices = _readingBags = false;
            Tell(said);
        }
    }

    private void Tell(string notice)
    {
        Notice = notice;
        Changed?.Invoke();
    }

    [GeneratedRegex(@"^(\d+(?:\.\d+)?|\.\d+)\s*([kKmM]?)$")]
    private static partial Regex PriceText();

    [GeneratedRegex(@"^(Shop Entry|Shop Owner|Shop partners|Shop details|Owner's silver in shop|Time until next Rent collection|Time since last (?:OWNER|SHOP) checkin|Banned from [^:]+):(.*)$")]
    private static partial Regex InfoLine();

    [GeneratedRegex(@"^[A-Za-z!]{0,5}>$")]
    private static partial Regex PromptText();

    [GeneratedRegex(@"^([A-Za-z]+) has agreed to become a partner!")]
    private static partial Regex NewPartner();

    [GeneratedRegex(@"^You are (?:holding|wearing|carrying) ")]
    private static partial Regex BagsLine();

    [GeneratedRegex(@"^(?:As you recall |You are unable to recall |Looking closely at |You carefully inspect |You analyze |You cannot reach |You can't get close enough |It takes you a moment to focus on |There is nothing there to read|You can't (?:do|read) that)")]
    private static partial Regex AnswerStart();

    [GeneratedRegex(@"\b(?:palimpsest|paper|papyrus|parchment|scroll|vellum)$", RegexOptions.IgnoreCase)]
    private static partial Regex ScrollName();

    [GeneratedRegex(@"You cannot reach |You can't get close enough |must be holding|need to (?:be holding|hold)", RegexOptions.IgnoreCase)]
    private static partial Regex OutOfReach();

    [GeneratedRegex(@"^In the .+ language, it reads:")]
    private static partial Regex SignStart();

    [GeneratedRegex(@"^You place your .+, hoping to sell it for (?<silver>[\d,]+) silvers")]
    private static partial Regex ListedLine();

    [GeneratedRegex(@"^You place your .+ with the others just like it\.")]
    private static partial Regex JoinedLine();

    [GeneratedRegex(@"^The .+ is now selling for (?<silver>[\d,]+) silvers")]
    private static partial Regex RepricedLine();

    [GeneratedRegex(@"^Looking closely at .+, you see that it will cost (?<silver>[\d,]+) coins")]
    private static partial Regex CostLine();

    // "a solid silver mockingbird pin: 30,000 (1)", from the wiki.
    [GeneratedRegex(@"^\s*(\S.*?): (?<silver>[\d,]+) \((?<count>\d{1,6})\)\s*$")]
    private static partial Regex StockLine();

    [GeneratedRegex(@"^(?:an?|some|the)\s+")]
    private static partial Regex Article();

    [GeneratedRegex(@"^[A-Za-z]+$")]
    private static partial Regex CharacterName();

    [GeneratedRegex(@"\s+-\s+\d+\]?.*$|\s*\(u?\d+\)")]
    private static partial Regex RoomNote();
}
