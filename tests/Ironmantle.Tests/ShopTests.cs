using Avalonia.Headless.XUnit;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Tests;

public class ShopTests
{
    /// <summary>Answers the way the game does, for a shop with a counter and a footlocker and a pack of yours.</summary>
    private sealed class Game
    {
        private const string Counter = "-50";
        private readonly GameStreamReader _reader;
        private readonly Dictionary<string, (string Name, long Price, string Where)> _items = new()
        {
            ["11"] = ("glowing white tanto", 125_000_000, Counter),
            ["21"] = ("blue crystal", 0, "90"),
            ["22"] = ("blue crystal", 0, "90"),
            ["23"] = ("gold ring", 0, "90")
        };

        private string _hand = string.Empty;

        public Game()
        {
            _reader = new GameStreamReader(State);
            Shop = new ShopKeeper(State, () => Settings, command =>
            {
                Sent.Add(command);
                Say(Answer(command));
                return Task.CompletedTask;
            }, () => { }) { Patience = TimeSpan.FromMilliseconds(120) };
            _reader.LineReady += (stream, line) =>
            {
                if (stream.Length == 0)
                {
                    Story.Add(string.Concat(line.Segments.Select(segment => segment.Text)));
                    Shop.OnLine(line);
                }
            };
            _reader.PromptSeen += Shop.OnPrompt;
            _reader.Quiet = Shop.TakeLine;
            Enter("632");
        }

        public GameState State { get; } = new();

        public HudSettings Settings { get; } = new();

        public ShopKeeper Shop { get; }

        public List<string> Sent { get; } = [];

        public List<string> Story { get; } = [];

        public long Silver { get; set; } = 490_990;

        public string Sign { get; set; } = "Blades\nand more";

        /// <summary>Puts alike items together, as the real shop does.</summary>
        public bool Stacks { get; set; }

        public bool Refuses { get; set; }

        public long? Misprints { get; set; }

        /// <summary>A counter each in an east room and a west room of the same shop.</summary>
        public bool Three { get; set; }

        /// <summary>The way to the side room 634.</summary>
        public string Side { get; set; } = "w";

        public string Where(string id) => _items[id].Where;

        public void Enter(string room)
        {
            if (room is "633" or "634")
            {
                var way = room == "633" ? "w" : Side == "w" ? "e" : "s";
                _reader.Feed($"<nav rm='{room}'/><compDef id='room desc'>A {Link(room == "633" ? "-60" : "-61", "counter", "slate counter")} by a {Link("-62", "rug", "worn rug")}.</compDef>\n<component id='room objs'></component>\n<compass><dir value=\"{way}\"/></compass>\n");
                return;
            }

            _reader.Feed($"<nav rm='{room}'/>\n<component id='room desc'>By the {Link("-48", "wall", "blue canvas wall")}, a {Link(Counter, "counter", "white granite counter")} and a {Link("-51", "footlocker", "oak footlocker")}.</component>\n" +
                         $"<component id='room objs'>You also see an {Link("77", "sign", "oak-framed sign")}.</component>\n<compass>{(Three ? $"<dir value=\"e\"/><dir value=\"{Side}\"/>" : string.Empty)}<dir value=\"out\"/></compass>\n");
        }

        public void Say(string text) => _reader.Feed(text + "<prompt time=\"1\">&gt;</prompt>\n");

        private static string Link(string id, string noun, string text) => $"<preset id='link'><a exist=\"{id}\" noun=\"{noun}\">{text}</a></preset>";

        private string Item(string id) => Link(id, _items[id].Name.Split(' ')[^1], _items[id].Name);

        private string Contents(string id) =>
            $"<container id='{id}' title='X' target='#{id}' location='right'/><clearContainer id=\"{id}\"/><inv id='{id}'>In the {Link(id, "thing", "thing")}:</inv>" +
            string.Concat(_items.Where(item => item.Value.Where == id).Select(item => $"<inv id='{id}'> a {Item(item.Key)}</inv>").DefaultIfEmpty($"<inv id='{id}'> nothing</inv>"));

        private string Hold(string id)
        {
            _hand = id;
            return id.Length == 0 ? "<right>Empty</right>" : $"<right exist=\"{id}\" noun=\"x\">{_items[id].Name}</right>";
        }

        private string Answer(string command)
        {
            var words = command.Split(' ');
            var id = words.FirstOrDefault(word => word.StartsWith('#'))?[1..] ?? string.Empty;
            if (Refuses && words[0] is not "look")
            {
                return "You can't do that.\n";
            }

            var to = (State.RoomId, command) switch
            {
                ("632", "e") => "633",
                ("632", _) when command == Side => "634",
                ("633", "w") or ("634", "e") or ("634", "s") => "632",
                _ => null
            };
            if (Three && to is not null)
            {
                Enter(to);
                return string.Empty;
            }

            var counter = State.RoomId switch { "633" => "-60", "634" => "-61", _ => Counter };
            switch (words[0], words.ElementAtOrDefault(1))
            {
                case ("recall", _):
                    return $"Bob waves.\nAs you recall Cy's song, you feel a faint vibration from the {Item(id)} in your hand...\n\nIt is a holy item.\n";
                case ("inspect", _):
                    return _items[id].Where == "hand" ? $"You carefully inspect your {Item(id)}.\n" : _items[id].Where == counter ? $"Looking closely at the {Item(id)}, you see that it will cost 5 coins.\n" : "You can't get close enough to inspect that.\n";
                case ("analyze", _):
                    return _items[id].Where == "hand" ? $"You analyze your {Item(id)} and sense nothing.\n" : $"You cannot reach a {Item(id)}.\n";
                case ("inventory", "containers"):
                    return $"You are holding no containers at this time.\nYou are wearing a {Link("90", "pack", "leather pack")} and a {Link("91", "pouch", "silk pouch")}.\n";
                case ("look", _):
                    return Contents(id) + "You look.\n";
                case ("read", "#30"):
                    return "It takes you a moment to focus on the scroll.\n\nOn the scroll you see\n\n(405) Elemental Detection\n";
                case ("read", _):
                    return "<pushBold/>****\n* This message was posted by the shop owner.  None   *\n****\n<popBold/>\nIn the Common language, it reads:\n" + Sign + "\n";
                case ("get", _):
                    _items[id] = _items[id] with { Where = "hand" };
                    return Hold(id) + $"You remove a {Item(id)}.\n";
                case ("pull", _):
                    var place = _items[id].Where;
                    _items[id] = _items[id] with { Where = "hand" };
                    if (_items.FirstOrDefault(item => item.Value.Where == "stack" && item.Value.Name == _items[id].Name).Key is { } next)
                    {
                        _items[next] = _items[next] with { Where = place };
                    }

                    return Hold(id) + Contents(Counter) + $"You pull a {Item(id)} from in the {Link(Counter, "counter", "granite counter")}.\n";
                case ("_drag", _):
                    _items[id] = _items[id] with { Where = words[2][1..] };
                    return Hold(string.Empty) + $"You put a {Item(id)} in your pack.\n";
                case ("shop", "info"):
                    return $"<pushBold/>---- Playershops ----\n<popBold/><pushBold/>\nShop Entry:<popBold/> a {Link("-46", "building", "plain grey stone building")}\n<pushBold/>\nShop Owner:<popBold/> Ann\n<pushBold/>\nShop partners:\n<popBold/>  Bob\n<pushBold/>\nShop details:\n<popBold/>  Roof: a pine roof\n" +
                           $"<pushBold/>\nOwner's silver in shop:<popBold/> {Silver:N0}\n<pushBold/>Time until next Rent collection:<popBold/> 25 days, 12 hours and 46 minutes\n<pushBold/>Time since last OWNER checkin:<popBold/> less than a minute\n<pushBold/>Time since last SHOP checkin:<popBold/> less than a minute\n" +
                           $"<pushBold/>\nBanned from the {Link("-46", "building", "grey stone building")}:\n<popBold/>\n";
                case ("shop", "inventory"):
                    return string.Concat(_items.Where(item => item.Value.Where == counter).Select(item => $"  a {Item(item.Key)}: {item.Value.Price:N0} ({1 + _items.Values.Count(other => other.Where == "stack" && other.Name == item.Value.Name)})\n"));
                case ("shop", "price"):
                    _items[id] = _items[id] with { Price = long.Parse(words[3]) };
                    return $"The {Item(id)} is now selling for {_items[id].Price:N0} silvers.\n";
                case ("shop", "sell"):
                    var sold = _hand;
                    if (Stacks && _items.Any(item => item.Value.Where == counter && item.Value.Name == _items[sold].Name))
                    {
                        _items[sold] = _items[sold] with { Where = "stack" };
                        return Hold(string.Empty) + $"You place your {Item(sold)} in the {Link(counter, "counter", "slate counter")} with the others just like it.\n";
                    }

                    _items[sold] = _items[sold] with { Where = words[4] == "counter" ? counter : "-51", Price = Misprints ?? long.Parse(words[2]) };
                    return Hold(string.Empty) + Contents(_items[sold].Where) + $"You place your {Item(sold)} on the {Link(Counter, "counter", "counter")}, hoping to sell it for {_items[sold].Price:N0} silvers.\n";
                case ("shop", "withdraw"):
                    Silver -= long.Parse(words[2]);
                    return "You get a note.\n";
                case ("shop", "sign"):
                    Sign = string.Join(' ', words[2..]).Replace("]]", "\n");
                    return "Done.\n";
                default:
                    return "What?\n";
            }
        }
    }

    [Theory]
    [InlineData("125,000,000", 125_000_000L)]
    [InlineData("1.5m", 1_500_000L)]
    [InlineData(" 250K ", 250_000L)]
    [InlineData("0", null)]
    [InlineData("1.5", null)]
    [InlineData("-5", null)]
    [InlineData("12x", null)]
    [InlineData("", null)]
    public void Prices_can_be_typed_the_short_way(string typed, long? price) => Assert.Equal(price, ShopKeeper.ReadPrice(typed));

    [Fact]
    public void The_shop_keeps_three_percent_up_to_a_million()
    {
        Assert.Equal(48_500, ShopKeeper.AfterTax(50_000));
        Assert.Equal(124_000_000, ShopKeeper.AfterTax(125_000_000));
    }

    [AvaloniaFact]
    public async Task Reading_the_shop_shows_silver_sign_partners_stock_and_prices()
    {
        var game = new Game();
        game.Shop.Lock();
        Assert.Equal(["white granite counter", "oak footlocker"], game.Shop.Spots().Select(spot => spot.Name));

        await game.Shop.RefreshAsync();

        Assert.Equal("", game.Shop.Notice);
        Assert.Equal(490_990, game.Shop.Silver);
        Assert.Equal("Ann", game.Shop.Owner);
        Assert.Equal(["Bob"], game.Shop.Partners);
        Assert.Empty(game.Shop.Banned);
        Assert.Equal("Blades\nand more", game.Shop.Sign);
        var tanto = Assert.Single(game.Shop.In("-50")!);
        Assert.Equal("glowing white tanto", tanto.Name);
        Assert.Equal(125_000_000, game.Shop.PriceOf(tanto));
        Assert.Empty(game.Shop.In("-51")!);
    }

    [AvaloniaFact]
    public async Task Never_waits_for_a_prompt_that_is_not_coming()
    {
        // Nobody else is in the shop, so the game says nothing unasked.
        var game = new Game { Three = true };
        game.Enter("632");
        game.Say(string.Empty);
        game.Shop.Patience = TimeSpan.FromSeconds(3);
        game.Shop.Lock();
        List<string> slow = [];
        async Task Time(string what, Func<Task> step)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await step();
            if (watch.Elapsed > TimeSpan.FromSeconds(1.5))
            {
                slow.Add($"{what}: {watch.Elapsed.TotalSeconds:0.0} s");
            }
        }

        await Time("rooms", game.Shop.FindRoomsAsync);
        await Time("read", game.Shop.RefreshAsync);
        await Time("bags", game.Shop.FindBagsAsync);
        await Time("open", () => game.Shop.OpenAsync("90"));
        var lot = ShopKeeper.Unique(game.Shop.In("90")!)[0];
        (lot.Price, lot.Spot) = ("250k", "632|white granite counter");
        game.Shop.AddLots([lot]);
        await Time("list", game.Shop.ListAsync);
        var tanto = game.Shop.In("-50")!.Single(item => item.Id == "11");
        await Time("price", () => game.Shop.PriceAsync([tanto], "120m"));
        await Time("pull", () => game.Shop.PullAsync([tanto], "90"));
        await Time("silver", () => game.Shop.MoveSilverAsync("90,990", deposit: false));
        await Time("sign", () => game.Shop.SetSignAsync("New"));
        await Time("ask", () => game.Shop.AskAboutAsync(new ShopItem("23", "gold ring"), "Analyze", "90"));
        Assert.Equal([], slow);
        Assert.Equal("90", game.Where("11"));
    }

    [AvaloniaFact]
    public async Task Alike_items_are_listed_one_by_one_where_you_say()
    {
        var game = new Game();
        game.Shop.Lock();
        await game.Shop.OpenAsync("90");
        var lots = ShopKeeper.Unique(game.Shop.In("90")!);
        Assert.Equal(["blue crystal", "gold ring"], lots.Select(lot => lot.Name));

        (lots[0].Price, lots[0].Spot) = ("250k", "632|oak footlocker");
        (lots[1].Price, lots[1].Spot) = ("1,000", "632|white granite counter");
        game.Shop.Lots.AddRange(lots);
        game.Sent.Clear();
        await game.Shop.ListAsync();

        Assert.Equal("Listed 3.", game.Shop.Notice);
        Assert.Equal(["get #21", "shop sell 250000 in footlocker", "get #22", "shop sell 250000 in footlocker", "get #23", "shop sell 1000 on counter"], game.Sent);
        Assert.Empty(game.Shop.Lots);
        Assert.Equal(2, game.Shop.In("-51")!.Count);
    }

    [AvaloniaFact]
    public async Task Items_the_shop_stacks_are_all_listed_and_counted()
    {
        var game = new Game { Stacks = true };
        game.Shop.Lock();
        await game.Shop.OpenAsync("90");
        var lot = ShopKeeper.Unique(game.Shop.In("90")!)[0];
        (lot.Price, lot.Spot) = ("250k", "632|white granite counter");
        game.Shop.AddLots([lot]);
        await game.Shop.ListAsync();
        Assert.Equal("Listed 2.", game.Shop.Notice);
        Assert.Empty(game.Shop.Lots);

        await game.Shop.RefreshAsync();
        var crystal = game.Shop.In("-50")!.Single(item => item.Name == "blue crystal");
        Assert.Equal(2, game.Shop.CountOf([crystal]));
        Assert.Equal(250_000, game.Shop.PriceOf(crystal));
        Assert.Equal((3, 125_500_000L, 124_485_000L, 0), game.Shop.Listed());

        await game.Shop.PullAsync([crystal], "90", 2);
        Assert.Equal("Pulled 2 of the blue crystal.", game.Shop.Notice);
        Assert.Equal(("90", "90"), (game.Where("21"), game.Where("22")));
    }

    [AvaloniaFact]
    public async Task Listing_stops_when_something_is_wrong()
    {
        var game = new Game();
        game.Shop.Lock();
        await game.Shop.OpenAsync("90");
        var lot = ShopKeeper.Unique(game.Shop.In("90")!)[0];
        game.Shop.Lots.Add(lot);
        game.Sent.Clear();

        await game.Shop.ListAsync();
        Assert.Contains("Set a price", game.Shop.Notice);
        lot.Price = "5m";
        await game.Shop.ListAsync();
        Assert.Contains("Pick where", game.Shop.Notice);
        Assert.Empty(game.Sent);

        lot.Spot = "632|white granite counter";
        game.Misprints = 5;
        await game.Shop.ListAsync();
        Assert.Contains("Check it", game.Shop.Notice);
        Assert.Equal(2, game.Sent.Count);

        game.Refuses = true;
        await game.Shop.ListAsync();
        Assert.Contains("did not get into your right hand", game.Shop.Notice);
        Assert.Equal(3, game.Sent.Count);

        game.Enter("700");
        await game.Shop.ListAsync();
        Assert.Contains("Lock this room", game.Shop.Notice);
        Assert.Equal(3, game.Sent.Count);
    }

    [AvaloniaFact]
    public async Task Things_for_sale_can_be_repriced_and_pulled()
    {
        var game = new Game();
        game.Shop.Lock();
        await game.Shop.RefreshAsync();
        var tanto = game.Shop.In("-50")![0];

        await game.Shop.PriceAsync([tanto], "120m");
        Assert.Equal(120_000_000, game.Shop.PriceOf(tanto));

        await game.Shop.PullAsync([tanto], "90");
        Assert.Equal("90", game.Where("11"));
        Assert.Empty(game.Shop.In("-50")!);
        Assert.Equal("Pulled the glowing white tanto.", game.Shop.Notice);
    }

    [AvaloniaFact]
    public async Task Silver_and_the_sign_are_read_again_after_a_change()
    {
        var game = new Game();
        game.Shop.Lock();
        await game.Shop.RefreshAsync();

        await game.Shop.MoveSilverAsync("1m", deposit: false);
        Assert.Equal("The shop has 490,990.", game.Shop.Notice);
        await game.Shop.MoveSilverAsync("90,990", deposit: false);
        Assert.Equal(400_000, game.Shop.Silver);

        await game.Shop.SetSignAsync("New\nblades");
        Assert.Contains("shop sign New]]blades", game.Sent);
        Assert.Equal("New\nblades", game.Shop.Sign);
    }

    [AvaloniaFact]
    public void The_container_you_stow_into_is_known_by_its_own_number()
    {
        var game = new Game();
        game.Say("<exposeContainer id='stow'/><container id='stow' title=\"My Cloak\" target='#95' location='right' save='' resident='true'/><clearContainer id=\"stow\"/>" +
                 "<inv id='stow'>In the <a exist=\"95\" noun=\"cloak\">cloak</a>:</inv><inv id='stow'> a <a exist=\"96\" noun=\"crystal\">blue crystal</a></inv>");
        Assert.Equal([new ShopItem("96", "blue crystal")], game.Shop.In("95")!);
    }

    [AvaloniaFact]
    public async Task Pointing_at_an_item_recalls_it_once_out_of_sight()
    {
        var game = new Game();
        var ring = new ShopItem("23", "gold ring");
        var told = await game.Shop.PeekAsync(ring, "Recall");
        Assert.Equal("As you recall Cy's song, you feel a faint vibration from the gold ring in your hand...\nIt is a holy item.", told);
        Assert.Contains("Bob waves.", game.Story);
        Assert.DoesNotContain("It is a holy item.", game.Story);
        await game.Shop.PeekAsync(ring, "Recall");
        Assert.Equal(["recall #23"], game.Sent);
        game.Say("It is a holy item.\n");
        Assert.Contains("It is a holy item.", game.Story);
    }

    [AvaloniaFact]
    public async Task What_must_be_held_is_taken_out_and_put_back()
    {
        var game = new Game();
        var ring = new ShopItem("23", "gold ring");
        await game.Shop.AskAboutAsync(ring, "Analyze", "90");
        Assert.Equal(["analyze #23", "get #23", "analyze #23", "_drag #23 #90"], game.Sent);
        Assert.Equal("You analyze your gold ring and sense nothing.", game.Shop.Told(ring));
        Assert.Contains("You analyze your gold ring and sense nothing.", game.Story);
        Assert.Equal("90", game.Where("23"));
    }

    [Fact]
    public void Recall_is_added_to_the_menu_of_items_only()
    {
        LinkMenuItem look = new("look at ring", "look #5", 1, []), analyze = new("analyze ring", "analyze #5", 1, []);
        Assert.Equal(["look #5", "analyze #5", "recall #5"], LinkCommands.WithRecall([look, analyze], "5", "ring").Select(item => item.Command));
        Assert.Equal([look], LinkCommands.WithRecall([look], "5", "ring"));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData(null, true)]
    [InlineData("GOLD", true)]
    [InlineData("ring  gold", true)]
    [InlineData("gold wand", false)]
    public void The_filter_wants_every_word(string? typed, bool found) => Assert.Equal(found, ShopKeeper.Matches("ornate gold ring", typed));

    [Fact]
    public void Scrolls_with_the_same_name_stay_apart()
    {
        var lots = ShopKeeper.Unique([new("1", "ancient scroll"), new("2", "blue crystal"), new("3", "ancient scroll"), new("4", "Blue crystal"), new("5", "scroll case"), new("6", "scroll case")]);
        Assert.Equal(["1", "2,4", "3", "5,6"], lots.Select(lot => string.Join(',', lot.Ids)));
    }

    [AvaloniaFact]
    public async Task A_scroll_is_read_out_of_sight()
    {
        var game = new Game();
        var told = await game.Shop.PeekAsync(new ShopItem("30", "ancient scroll"), "Read");
        Assert.Equal("It takes you a moment to focus on the scroll.\nOn the scroll you see\n(405) Elemental Detection", told);
        Assert.DoesNotContain(game.Story, line => line.Contains("Elemental Detection"));
        Assert.Equal(["read #30"], game.Sent);
    }

    [AvaloniaFact]
    public async Task Inspect_takes_an_item_out_and_a_shop_item_is_only_asked_about_in_its_room()
    {
        var game = new Game { Three = true };
        game.Enter("632");
        game.Shop.Lock();
        await game.Shop.FindRoomsAsync();
        var ring = new ShopItem("23", "gold ring");
        game.Sent.Clear();
        await game.Shop.AskAboutAsync(ring, "Inspect", "90");
        Assert.Equal("You carefully inspect your gold ring.", game.Shop.Told(ring));
        Assert.Equal("90", game.Where("23"));

        var crystal = new ShopItem("21", "blue crystal");
        await game.Shop.OpenAsync("90");
        var lot = ShopKeeper.Unique(game.Shop.In("90")!).First(lot => lot.Name == "blue crystal");
        (lot.Price, lot.Spot) = ("5", "633|slate counter");
        game.Shop.AddLots([lot]);
        await game.Shop.ListAsync();
        game.Sent.Clear();
        Assert.Null(await game.Shop.PeekAsync(crystal, "Inspect"));
        Assert.Empty(game.Sent);
        await game.Shop.AskAboutAsync(crystal, "Inspect", null);
        Assert.Equal(["e", "inspect #21", "w"], game.Sent);
        Assert.StartsWith("Looking closely", game.Shop.Told(crystal));
    }

    [AvaloniaFact]
    public void Someone_who_agrees_becomes_a_partner()
    {
        var game = new Game();
        game.Say("Dee has agreed to become a partner!\n");
        Assert.Equal(["Dee"], game.Shop.Partners);
        Assert.Contains("Dee", game.Shop.Notice);
    }

    [AvaloniaFact]
    public async Task Only_containers_are_offered()
    {
        var game = new Game();
        await game.Shop.FindBagsAsync();
        Assert.Equal([new ShopItem("90", "leather pack"), new ShopItem("91", "silk pouch")], game.Shop.Bags!);
    }

    [AvaloniaFact]
    public async Task The_other_rooms_are_found_and_never_by_going_out()
    {
        foreach (var start in new[] { "632", "633" })
        {
            var game = new Game { Three = true };
            game.Enter(start);
            game.Shop.Lock();
            await game.Shop.FindRoomsAsync();

            Assert.StartsWith("Your shop has 3 rooms", game.Shop.Notice);
            Assert.Equal(start, game.State.RoomId);
            Assert.DoesNotContain("out", game.Sent);
            Assert.Equal(["632", "633", "634"], game.Settings.ShopRooms.Select(room => room.Id).Order());
            Assert.Equal(["East", "Main", "West"], game.Shop.Rooms().Select(game.Shop.Label).Order());
        }
    }

    [AvaloniaFact]
    public async Task Things_are_listed_repriced_and_pulled_in_the_room_they_belong_in()
    {
        var game = new Game { Three = true };
        game.Enter("632");
        game.Shop.Lock();
        await game.Shop.FindRoomsAsync();
        await game.Shop.OpenAsync("90");
        var lots = ShopKeeper.Unique(game.Shop.In("90")!);
        (lots[0].Price, lots[0].Spot) = ("250k", "634|slate counter");
        (lots[1].Price, lots[1].Spot) = ("1,000", "633|slate counter");
        game.Shop.Lots.AddRange(lots);
        game.Sent.Clear();
        await game.Shop.ListAsync();

        Assert.Equal("Listed 3.", game.Shop.Notice);
        Assert.Equal(["e", "get #23", "shop sell 1000 on counter", "w", "w", "get #21", "shop sell 250000 on counter", "get #22", "shop sell 250000 on counter", "e"], game.Sent);
        Assert.Equal("632", game.State.RoomId);
        Assert.Equal(("-60", "-61", "-61"), (game.Where("23"), game.Where("21"), game.Where("22")));

        await game.Shop.RefreshAsync();
        Assert.Equal("", game.Shop.Notice);
        var ring = Assert.Single(game.Shop.In("-60")!);
        Assert.Equal(1_000, game.Shop.PriceOf(ring));

        game.Sent.Clear();
        await game.Shop.PriceAsync([ring], "2k");
        Assert.Equal(["e", "shop price #23 2000", "w"], game.Sent);
        await game.Shop.PullAsync([ring], "90");
        Assert.Equal("90", game.Where("23"));

        var crystals = game.Shop.In("-61")!.ToList();
        await game.Shop.PriceAsync(crystals, "300k");
        Assert.All(crystals, crystal => Assert.Equal(300_000, game.Shop.PriceOf(crystal)));
        await game.Shop.PullAsync(crystals, "90");
        Assert.Equal("Pulled 2 of the blue crystal.", game.Shop.Notice);
        Assert.Equal(("90", "90"), (game.Where("21"), game.Where("22")));
        Assert.Equal("632", game.State.RoomId);
    }

    [AvaloniaFact]
    public async Task A_room_that_moved_stops_the_walk_until_it_is_found_again()
    {
        var game = new Game { Three = true };
        game.Enter("632");
        game.Shop.Lock();
        await game.Shop.FindRoomsAsync();
        game.Side = "n";
        game.Enter("632");
        await game.Shop.RefreshAsync();
        Assert.Contains("Could not get to the West room", game.Shop.Notice);
        Assert.Equal("632", game.State.RoomId);

        await game.Shop.FindRoomsAsync();
        Assert.Equal(["East", "Main", "North"], game.Shop.Rooms().Select(game.Shop.Label).Order());
    }

    [AvaloniaFact]
    public void The_locked_room_is_kept_with_the_character()
    {
        var game = new Game();
        game.Shop.Lock();
        Assert.Equal("632", Assert.Single(game.Settings.ShopRooms).Id);
        game.Enter("700");
        Assert.Null(game.Shop.Room);
        game.Enter("632");
        Assert.NotNull(game.Shop.Room);
        game.Shop.Unlock(game.Shop.Room!);
        Assert.Null(game.Shop.Room);
    }
}
