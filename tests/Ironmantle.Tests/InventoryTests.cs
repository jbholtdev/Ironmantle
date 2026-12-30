using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

public class InventoryTests
{
    [Avalonia.Headless.XUnit.AvaloniaTheory]
    [InlineData("!im inventory", 1)]
    [InlineData("!im INV", 1)]
    [InlineData("!im inv look", 0)]
    public async Task A_command_opens_the_window(string command, int times)
    {
        using var vm = new Ironmantle.ViewModels.MainWindowViewModel([]);
        var opened = 0;
        vm.InventoryRequested += () => opened++;
        await vm.SubmitAsync(command);
        Assert.Equal(times, opened);
    }

    /// <summary>Answers the way the game does: a pack and a robe worn, a locked kit, and a bin and a sack in the room.</summary>
    internal sealed class Pack
    {
        private readonly GameStreamReader _reader;
        private string _asked = string.Empty;

        public Dictionary<string, (string Name, string Where)> Things { get; } = new()
        {
            ["11"] = ("gold ring", "90"), ["12"] = ("blue crystal", "90"), ["13"] = ("ruby", "91"), ["14"] = ("gold-hilted dagger", "91")
        };

        public Pack()
        {
            _reader = new GameStreamReader(State);
            Keeper = new PackKeeper(State, () => Settings, Send, Send, () => Saves++) { Patience = TimeSpan.FromMilliseconds(150), OfferPatience = TimeSpan.FromMilliseconds(600) };
            _reader.QuietLine = Keeper.TakeLine;
            Shop = new ShopKeeper(State, () => Settings, Send, () => { }) { SendQuietly = Send, Patience = TimeSpan.FromMilliseconds(150) };
            _reader.Quiet = Shop.TakeLine;
            _reader.PromptSeen += Shop.OnPrompt;
            _reader.PromptSeen += Keeper.OnPrompt;
            _reader.LineReady += (stream, line) =>
            {
                if (stream.Length == 0)
                {
                    Shop.OnLine(line);
                    Story.Add(string.Concat(line.Segments.Select(segment => segment.Text)));
                }
            };
            _reader.Feed($"<nav rm='1'/><component id='room objs'>You also see a {Link("-7", "wastebin", "wicker wastebin")}, <pushBold/>a {Link("31", "chest", "mimic chest")}<popBold/>, a {Link("70", "ruby", "red ruby")} and a {Link("71", "sack", "burlap sack")}.</component>\n<right>Empty</right><left>Empty</left>\n");
        }

        public GameState State { get; } = new();

        public HudSettings Settings { get; } = new();

        public PackKeeper Keeper { get; }

        public ShopKeeper Shop { get; }

        public List<string> Sent { get; } = [];

        public List<string> Story { get; } = [];

        public int Saves { get; private set; }

        /// <summary>The flag SaferDrop.</summary>
        public bool Safer { get; set; }

        public string Marked { get; set; } = string.Empty;

        /// <summary>What they do with an offer: accept, decline, or nothing.</summary>
        public string Answers { get; set; } = "accept";

        public string Full { get; set; } = string.Empty;

        public int Roundtime { get; set; }

        /// <summary>The pawnshop. Its broker wants no rubies.</summary>
        public bool InShop { get; set; }

        public bool PaysNotes { get; set; }

        /// <summary>Items he has made an offer for. Null when he pays at once.</summary>
        public HashSet<string>? Offers { get; set; }

        public bool StowWorks { get; set; } = true;

        private static string Link(string id, string noun, string text) => $"<a exist=\"{id}\" noun=\"{noun}\">{text}</a>";

        private string Thing(string id) => Link(id, Things[id].Name.Split(' ')[^1], Things[id].Name);

        public void Say(string text) => _reader.Feed(text + "<prompt time=\"1\">&gt;</prompt>\n");

        private Task Send(string command)
        {
            Sent.Add(command);
            Say(Answer(command));
            return Task.CompletedTask;
        }

        private static string Category(string name) => name.Split(' ')[^1] switch
        {
            "ring" or "mirror" => "Clothing", "crystal" or "ruby" or "opal" => "Gems", "dagger" => "Weapons", "leaf" => "Herbs", "parchment" => "Scrolls", "wand" => "Wands", _ => string.Empty
        };

        private string Put(string id, string where)
        {
            Things[id] = (Things[id].Name, where);
            return where == "hand" ? $"<right exist=\"{id}\" noun=\"x\">{Things[id].Name}</right>" : "<right>Empty</right>";
        }

        private string Answer(string command)
        {
            var words = command.Split(' ');
            var id = words.FirstOrDefault(word => word.StartsWith('#'))?[1..] ?? string.Empty;
            var asked = _asked;
            _asked = command;
            if (words[0] == "get" && Roundtime > 0)
            {
                Roundtime--;
                return "...wait 1 seconds.\n";
            }

            switch (words[0])
            {
                case "inventory":
                    return $"You are holding no containers at this time.\nYou are wearing a {Link("90", "pack", "leather pack")}, some {Link("91", "robe", "silk robe")} and a {Link("92", "kit", "olive kit")}.\n";
                case "look" when id == "92":
                    return "That is closed.\n";
                case "look":
                    return $"<container id='{id}' title='X' target='#{id}' location='right'/><clearContainer id=\"{id}\"/><inv id='{id}'>In the {Link(id, "thing", "thing")}:</inv>" +
                           string.Concat(Things.Where(thing => thing.Value.Where == id).Select(thing => $"<inv id='{id}'> a {Thing(thing.Key)}</inv>").DefaultIfEmpty($"<inv id='{id}'> nothing</inv>")) +
                           "In the thing:\n" + string.Concat(Things.Where(thing => thing.Value.Where == id).GroupBy(thing => Category(thing.Value.Name)).Where(kind => kind.Key.Length > 0).Select(kind =>
                               $"<pushBold/>{kind.Key} [{kind.Count()}]:<popBold/> {string.Join(", ", kind.GroupBy(thing => thing.Value.Name).Select(alike => $"a {Thing(alike.First().Key)}{(alike.Count() > 1 ? $" ({alike.Count()})" : string.Empty)}"))}\n")) +
                           "Total items: 1\nDaela waves.\n";
                case "trash" when id.Length == 0:
                    return $"You could discard items in a {Link("-7", "wastebin", "wicker wastebin")}.\n";
                case "get":
                    return Things[id].Where == "gone" ? "Get what?\n" : Put(id, "hand") + $"You remove a {Thing(id)}.\n";
                case "mark":
                    return $"Your {Thing(id)} {(Marked == id ? "has been" : "is not")} marked as unsellable.\n";
                case "recall":
                    return $"As you recall Cy's song, you feel a faint vibration from the {Thing(id)} in your hand...\nIt is a holy item.\n";
                case "analyze":
                    return Things[id].Where == "hand" ? $"You analyze your {Thing(id)} and sense nothing.\n" : $"You cannot reach a {Thing(id)}.\n";
                case "drop" or "trash" when Safer && asked != command:
                    return $"You are about to move a {Thing(id)} out of your inventory and into the room.  If you are sure this is what you want, repeat the command in the next 10 seconds.\n[You can disable this feature by using the SET SAFERDROP OFF command at any time.]\n";
                case "sell" when !InShop:
                    return "You need to be in a shop to do that.\n";
                case "sell" when id == "15":
                    return $"You offer to sell your {Thing(id)} to Bramblefist.\nBramblefist takes the small sack, inspects the contents carefully and removes the items he is interested in.  Bramblefist hands it back to you, along with 1,500 silver.\n";
                case "sell" when id == "16":
                    return $"You offer to sell your {Thing(id)} to Relynard.\nRelynard says, \"I am sorry, but that is worthless to me.  Perhaps someone else will buy it, but I doubt it.\"\n";
                case "sell" when !PaysNotes && id == "14":
                    return $"You offer to sell your {Thing(id)} to Cendadric.\nCendadric examines your dagger with a practiced eye and says with a chuckle,  \"This is a pawnshop, sir, not a junkshop.\"\n";
                case "sell" when !PaysNotes && id == "13":
                    return $"You offer to sell your {Thing(id)} to Cendadric.\nCendadric arches his eyebrows and says, \"Not my line, really.\"\n";
                case "sell" when Offers?.Add(id) == true:
                    return $"You offer to sell your {Thing(id)} to Cendadric.\nCendadric examines your ring with a practiced eye, grins, then states, \"It's a lovely piece--indeed, too good, really.  It's worth about 66,000, but I'll offer you 25,000 silver for it.\"\n[To accept the offered price, attempt to resell it again within the next 30 seconds.]\n";
                case "sell" when PaysNotes:
                    Put(id, "sold");
                    return $"You ask the gemcutter if he would like to buy a {Thing(id)}.\nThe gemcutter hands you a Northwatch bond note for 60,000 silvers.\n<right exist=\"9{id}\" noun=\"note\">Northwatch bond note</right>";
                case "stow":
                    return StowWorks ? "You put a Northwatch bond note in your leather pack.\n<right>Empty</right>" : "Your leather pack is full.\n";
                case "sell":
                    return $"You offer to sell your {Thing(id)} to Cendadric.\nCendadric takes your {Thing(id)}, glances at it briefly, then hands you 1,383 silver coins.\n" + Put(id, "sold");
                case "drop":
                    return Put(id, "ground") + $"You drop a {Thing(id)}.\n";
                case "trash":
                    return Put(id, "bin") + $"As you place a {Thing(id)} into a wicker wastebin you feel pleased with yourself.\n";
                case "_drag":
                    var to = words[2][1..];
                    return to == Full ? $"Your {Thing(id)} won't fit in the {Link(to, "robe", "silk robe")}.\n" : Put(id, to) + $"You slip a {Thing(id)} beneath your silk robe and into one of several concealed pockets.\n";
                case "give":
                    if (words[3] == "Nobody")
                    {
                        return "I could not find what you were referring to.\n";
                    }

                    var offer = $"You offer your {Thing(id)} to {words[3]}, who has 30 seconds to accept the offer.  Click CANCEL to prematurely cancel the offer.\n";
                    if (Answers.Length > 0)
                    {
                        _ = Task.Delay(40).ContinueWith(_ => Dispatcher.UIThread.Post(() => Say(Answers == "accept"
                            ? Put(id, words[3]) + $"{words[3]} has accepted your offer and is now holding a {Thing(id)}.\n"
                            : $"{words[3]} has declined the offer.\n")));
                    }

                    return offer;
                default:
                    return "You do that.\n";
            }
        }

        public List<PackItem> Pick(params string[] ids) => [.. ids.Select(id => Keeper.Items.Single(item => item.Id == id))];
    }

    private static async Task<Pack> OpenAsync()
    {
        var pack = new Pack();
        await pack.Keeper.RefreshAsync();
        return pack;
    }

    [AvaloniaFact]
    public async Task Lists_every_container_out_of_sight()
    {
        var pack = await OpenAsync();
        Assert.Equal(["leather pack", "silk robe", "olive kit"], pack.Keeper.AllBags.Select(bag => bag.Name));
        Assert.Equal(["11", "12", "13", "14"], pack.Keeper.Items.Select(item => item.Id));
        Assert.Equal("91", pack.Pick("13")[0].BagId);
        Assert.Equal(["Clothing", "Gems", "Gems", "Weapons"], pack.Keeper.Items.Select(item => item.Category));
        Assert.Contains("olive kit", pack.Keeper.Notice);
        Assert.Empty(pack.Keeper.Working);

        // Only what others did meanwhile shows in the story.
        Assert.Equal(["Daela waves."], pack.Story.Where(line => line.Trim() is not (">" or "")).Distinct());
        Assert.Equal(["wicker wastebin", "burlap sack"], pack.Keeper.RoomContainers().Select(bin => bin.Name));
    }

    [AvaloniaFact]
    public async Task Ignored_containers_stay_away_until_they_are_picked_again()
    {
        var pack = await OpenAsync();
        await pack.Keeper.IgnoreAsync(pack.Keeper.Bag("91")!, true);
        Assert.Equal(["11", "12"], pack.Keeper.Items.Select(item => item.Id));
        Assert.DoesNotContain(pack.Keeper.Bags, bag => bag.Id == "91");
        Assert.Equal(1, pack.Saves);

        pack.Sent.Clear();
        await pack.Keeper.RefreshAsync();
        Assert.DoesNotContain("look in #91", pack.Sent);

        await pack.Keeper.IgnoreAsync(pack.Keeper.Bag("91")!, false);
        Assert.Equal(4, pack.Keeper.Items.Count);
    }

    [AvaloniaFact]
    public async Task Moves_each_item_and_stops_when_one_does_not_fit()
    {
        var pack = await OpenAsync();
        await pack.Keeper.MoveAsync(pack.Pick("11", "13"), pack.Keeper.Bag("91")!);
        Assert.Equal("91", pack.Things["11"].Where);
        Assert.Equal("91", pack.Pick("11")[0].BagId);
        Assert.Equal("Moved 1 of 1.", pack.Keeper.Notice);

        pack.Full = "90";
        await pack.Keeper.MoveAsync(pack.Pick("13", "14"), pack.Keeper.Bag("90")!);
        Assert.Equal("91", pack.Things["13"].Where);
        Assert.DoesNotContain("get #14", pack.Sent);
        Assert.Contains("won't fit", pack.Keeper.Notice);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Drops_and_discards_but_keeps_marked_items(bool safer)
    {
        var pack = await OpenAsync();
        (pack.Safer, pack.Marked) = (safer, "12");
        await pack.Keeper.DropAsync(pack.Pick("11", "12"));
        Assert.Equal(("ground", "90"), (pack.Things["11"].Where, pack.Things["12"].Where));
        Assert.Equal(safer ? 2 : 1, pack.Sent.Count(sent => sent == "drop #11"));
        Assert.Equal("Dropped 1 of 2. Put 1 back: marked as unsellable.", pack.Keeper.Notice);

        await pack.Keeper.DiscardAsync(pack.Pick("13"), pack.Keeper.RoomContainers()[0]);
        Assert.Equal("bin", pack.Things["13"].Where);
        await pack.Keeper.DiscardAsync(pack.Pick("14"), pack.Keeper.RoomContainers()[1]);
        Assert.Equal("71", pack.Things["14"].Where);
        Assert.Equal(["12"], pack.Keeper.Items.Select(item => item.Id));
    }

    [AvaloniaFact]
    public async Task Sells_what_is_wanted_and_puts_the_rest_back()
    {
        var pack = await OpenAsync();
        await pack.Keeper.SellAsync(pack.Pick("11", "12"));
        Assert.Equal(("90", "90"), (pack.Things["11"].Where, pack.Things["12"].Where));
        Assert.DoesNotContain("get #12", pack.Sent);
        Assert.StartsWith("Sold 0 of 2.", pack.Keeper.Notice);

        (pack.InShop, pack.Marked) = (true, "14");
        await pack.Keeper.SellAsync(pack.Pick("11", "13", "14", "12"));
        Assert.Equal(("sold", "sold", "91", "91"), (pack.Things["11"].Where, pack.Things["12"].Where, pack.Things["13"].Where, pack.Things["14"].Where));
        Assert.Equal($"Sold 2 of 4 for {2766:N0} silver. Put 1 back: not wanted here. Put 1 back: marked as unsellable.", pack.Keeper.Notice);
    }

    [AvaloniaFact]
    public async Task An_offer_is_taken_only_when_you_say_so()
    {
        var pack = await OpenAsync();
        (pack.InShop, pack.Offers) = (true, []);
        List<BuyerOffer> offers = [];
        pack.Keeper.OfferMade = (item, offer) =>
        {
            offers.Add(offer);

            // The first offer for the ring has run out by the time you say yes, so he makes it again.
            if (offers.Count == 1)
            {
                pack.Offers.Clear();
            }

            return Task.FromResult(item.Id == "11");
        };
        await pack.Keeper.SellAsync(pack.Pick("11", "12"));
        Assert.Equal(["sell #11", "sell #11", "sell #11", "sell #12"], pack.Sent.Where(sent => sent.StartsWith("sell")));
        Assert.Equal(("sold", "90"), (pack.Things["11"].Where, pack.Things["12"].Where));
        Assert.All(offers, offer => Assert.Equal(25_000, offer.Silver));
        Assert.StartsWith("Cendadric examines", offers[0].Words);
        Assert.Equal($"Sold 1 of 2 for {1383:N0} silver. Put 1 back: offer turned down.", pack.Keeper.Notice);
    }

    [AvaloniaFact]
    public async Task The_window_shows_the_offer()
    {
        if (Pictures.Folder is null)
        {
            Application.Current!.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        }

        var pack = new Pack { InShop = true, Offers = [] };
        var window = new InventoryWindow(pack.Keeper, pack.State);
        window.Show();
        await SettleAsync();
        Click(Named<CheckBox>(window, "gold ring"));
        Click(Named<Button>(window, "Sell"));
        await SettleAsync();
        Click(Named<Button>(window.OwnedWindows[0] as Window ?? window, "Accept"));
        await SettleAsync();
        var offer = Assert.IsType<Question>(Assert.Single(window.OwnedWindows));
        Assert.Contains(offer.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == $"Sell the gold ring for {25000:N0} silver?");
        if (Pictures.Folder is { } folder)
        {
            offer.CaptureRenderedFrame()!.Save(Path.Combine(folder, "inventory-offer.png"));
        }

        Assert.Equal("hand", pack.Things["11"].Where);
        Click(Named<Button>(offer, "Sell"));
        await SettleAsync();
        Assert.Equal("sold", pack.Things["11"].Where);
        window.Close();
    }

    [AvaloniaFact]
    public async Task What_nobody_wanted_can_go_in_the_bin()
    {
        if (Pictures.Folder is null)
        {
            Application.Current!.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        }

        var pack = new Pack { InShop = true };
        var window = new InventoryWindow(pack.Keeper, pack.State);
        window.Show();
        await SettleAsync();

        // Into the shop after the list was read: the bin is looked for again.
        pack.Say("<nav rm='2'/>");
        Click(Named<CheckBox>(window, "Tick all"));
        Click(Named<Button>(window, "Sell"));
        await SettleAsync();
        Click(Named<Button>(window.OwnedWindows[0] as Window ?? window, "Accept"));
        await SettleAsync();
        await SettleAsync();
        var question = Assert.IsType<Question>(Assert.Single(window.OwnedWindows));
        if (Pictures.Folder is { } folder)
        {
            question.CaptureRenderedFrame()!.Save(Path.Combine(folder, "inventory-bin.png"));
        }

        // Junk is ticked. What another buyer may want is not, and stays.
        Assert.True(Named<CheckBox>(question, "gold-hilted dagger").IsChecked);
        Assert.False(Named<CheckBox>(question, "ruby").IsChecked);
        Assert.Equal(("91", "91"), (pack.Things["13"].Where, pack.Things["14"].Where));
        Click(Named<Button>(question, "Bin it"));
        await SettleAsync();
        Assert.Equal(("91", "bin"), (pack.Things["13"].Where, pack.Things["14"].Where));
        Assert.Equal($"Sold 2 of 4 for {2766:N0} silver. Put 2 back: not wanted here. Discarded 1 of 1.", pack.Keeper.Notice);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_container_that_was_sold_from_is_never_offered_to_the_bin()
    {
        var pack = new Pack { InShop = true };
        (pack.Things["15"], pack.Things["16"]) = (("small sack", "90"), ("old sock", "90"));
        IReadOnlyList<Unwanted> asked = [];
        pack.Keeper.BinAsked = (unwanted, _) =>
        {
            asked = unwanted;
            return Task.FromResult<IReadOnlyList<PackItem>>([]);
        };
        await pack.Keeper.RefreshAsync();
        await pack.Keeper.SellAsync(pack.Pick("15", "16"));
        Assert.True(Assert.Single(asked) is { Item.Id: "16", Junk: true });
        Assert.Equal(("90", "90"), (pack.Things["15"].Where, pack.Things["16"].Where));
        Assert.Equal($"Sold 0 of 2 for {1500:N0} silver. Sold things from inside 1. Put 1 back: not wanted here.", pack.Keeper.Notice);
    }

    [AvaloniaFact]
    public async Task An_item_can_be_asked_about()
    {
        if (Pictures.Folder is null)
        {
            Application.Current!.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        }

        var pack = new Pack();
        var window = new InventoryWindow(pack.Keeper, pack.State, pack.Shop);
        window.Show();
        await SettleAsync();
        pack.Sent.Clear();

        // Pointing at it asks out of sight.
        var ring = Named<CheckBox>(window, "gold ring");
        ToolTip.SetIsOpen(ring, true);
        await SettleAsync();
        ToolTip.SetIsOpen(ring, false);
        Assert.Equal(["recall #11"], pack.Sent);
        Assert.DoesNotContain("It is a holy item.", pack.Story);
        Assert.Contains("It is a holy item.", ((TextBlock)ToolTip.GetTip(ring)!).Text);
        Assert.True(Named<CheckBox>(window, "ruby").IsEffectivelyEnabled);

        // From the menu. It has to be held, with a shield in the other hand, and goes back under the robe: "You slip ...".
        pack.Say("<right exist=\"1\" noun=\"shield\">tower shield</right>");
        pack.Say("<left exist=\"2\" noun=\"x\">sword</left>");
        var ruby = Named<CheckBox>(window, "ruby");
        var analyze = ((MenuFlyout)ruby.ContextFlyout!).Items.OfType<MenuItem>().Single(item => item.Header as string == "Analyze");
        analyze.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await SettleAsync();
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Analyze needs it in your hand. Empty one first.");

        pack.Say("<right>Empty</right>");
        pack.Sent.Clear();
        analyze.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await SettleAsync();
        Assert.Equal(["analyze #13", "get #13", "analyze #13", "_drag #13 #91"], pack.Sent);
        Assert.Equal("91", pack.Things["13"].Where);
        Assert.Empty(pack.Shop.Notice);
        Assert.True(ToolTip.GetIsOpen(ruby));
        Assert.Contains("sense nothing", ((TextBlock)ToolTip.GetTip(ruby)!).Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Stows_the_note_it_is_paid_with()
    {
        var pack = await OpenAsync();
        (pack.InShop, pack.PaysNotes) = (true, true);
        pack.Say("<left exist=\"2\" noun=\"shield\">tower shield</left>");
        await pack.Keeper.SellAsync(pack.Pick("11", "12"));
        Assert.Equal(["sell #11", "stow #911", "sell #12", "stow #912"], pack.Sent.Where(sent => sent.StartsWith('s')));
        Assert.Equal($"Sold 2 of 2 for {120000:N0} silver.", pack.Keeper.Notice);

        pack.StowWorks = false;
        await pack.Keeper.SellAsync(pack.Pick("14", "13"));
        Assert.Contains("still in your hand", pack.Keeper.Notice);
        Assert.Equal("91", pack.Things["13"].Where);
    }

    [AvaloniaFact]
    public async Task Gives_the_next_only_when_the_last_was_accepted()
    {
        var pack = await OpenAsync();
        await pack.Keeper.GiveAsync(pack.Pick("11", "12"), " brielle ");
        Assert.Equal(["get #11", "give #11 to Brielle", "get #12", "give #12 to Brielle"], pack.Sent.Where(sent => sent[0] == 'g'));
        Assert.Equal("Gave Brielle 2 of 2.", pack.Keeper.Notice);

        pack.Answers = "decline";
        await pack.Keeper.GiveAsync(pack.Pick("13", "14"), "Brielle");
        Assert.Equal("91", pack.Things["13"].Where);
        Assert.DoesNotContain("get #14", pack.Sent);
        Assert.Contains("declined", pack.Keeper.Notice);

        pack.Answers = string.Empty;
        await pack.Keeper.GiveAsync(pack.Pick("13"), "Brielle");
        Assert.Contains("did not accept", pack.Keeper.Notice);
        Assert.Equal("91", pack.Things["13"].Where);

        await pack.Keeper.GiveAsync(pack.Pick("13"), "Nobody");
        Assert.Contains("could not find", pack.Keeper.Notice);
        Assert.Equal("91", pack.Things["13"].Where);
    }

    [AvaloniaFact]
    public async Task Stop_takes_back_the_offer_and_puts_the_item_away()
    {
        var pack = await OpenAsync();
        pack.Answers = string.Empty;
        var giving = pack.Keeper.GiveAsync(pack.Pick("11", "12"), "Brielle");
        for (var i = 0; i < 100 && !pack.Keeper.Working.StartsWith("Waiting"); i++)
        {
            await Task.Delay(5);
        }

        pack.Keeper.Stop();
        await giving;
        Assert.Contains("cancel", pack.Sent);
        Assert.Equal(("90", "90"), (pack.Things["11"].Where, pack.Things["12"].Where));
        Assert.DoesNotContain("get #12", pack.Sent);
    }

    [AvaloniaFact]
    public async Task Waits_out_roundtime_and_stops_for_what_is_gone_or_full_hands()
    {
        var pack = await OpenAsync();
        pack.Roundtime = 1;
        await pack.Keeper.MoveAsync(pack.Pick("11"), pack.Keeper.Bag("91")!);
        Assert.Equal("91", pack.Things["11"].Where);

        var gone = pack.Pick("12");
        pack.Things["12"] = ("blue crystal", "gone");
        await pack.Keeper.DropAsync(gone);
        Assert.Contains("Get what?", pack.Keeper.Notice);

        pack.Say("<right exist=\"1\" noun=\"x\">sword</right><left exist=\"2\" noun=\"x\">shield</left>");
        pack.Sent.Clear();
        await pack.Keeper.DropAsync(pack.Pick("13"));
        Assert.Contains("hands are full", pack.Keeper.Notice);
        Assert.Empty(pack.Sent);
    }

    [AvaloniaFact]
    public async Task Never_waits_for_a_prompt_that_is_not_coming()
    {
        // Nobody else is in the room, so the game says nothing unasked.
        var pack = new Pack { Keeper = { Patience = TimeSpan.FromSeconds(5), OfferPatience = TimeSpan.FromSeconds(5) } };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await pack.Keeper.RefreshAsync();
        await pack.Keeper.DropAsync(pack.Pick("11"));
        await pack.Keeper.MoveAsync(pack.Pick("12"), pack.Keeper.Bag("91")!);
        await pack.Keeper.GiveAsync(pack.Pick("13"), "Brielle");
        await pack.Keeper.DiscardAsync(pack.Pick("14"), pack.Keeper.RoomContainers()[0]);
        Assert.Equal(("ground", "91", "Brielle", "bin"), (pack.Things["11"].Where, pack.Things["12"].Where, pack.Things["13"].Where, pack.Things["14"].Where));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(4), $"Took {watch.Elapsed}.");
    }

    private static async Task SettleAsync()
    {
        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static T Named<T>(Window window, string name) where T : ContentControl =>
        window.GetVisualDescendants().OfType<T>().First(control => control.IsEffectivelyVisible && (control.Content as string ?? Avalonia.Automation.AutomationProperties.GetName(control)) == name);

    private static void Click(Button button)
    {
        Assert.True(button.IsEffectivelyEnabled);
        if (button is CheckBox box)
        {
            box.IsChecked = box.IsChecked != true;
        }

        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    [AvaloniaFact]
    public async Task The_window_finds_ticks_and_warns_before_it_drops()
    {
        if (Pictures.Folder is null)
        {
            Application.Current!.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        }

        var pack = new Pack();
        var window = new InventoryWindow(pack.Keeper, pack.State);
        window.Show();
        await SettleAsync();
        Assert.Equal(["leather pack", "blue crystal", "gold ring", "silk robe", "gold-hilted dagger", "ruby"], Rows(window));
        Assert.False(Named<Button>(window, "Drop").IsEnabled);

        var search = window.GetVisualDescendants().OfType<TextBox>().First();
        search.Text = "gold";
        await SettleAsync();
        Assert.Equal(["leather pack", "gold ring", "silk robe", "gold-hilted dagger"], Rows(window));
        Click(Named<CheckBox>(window, "gold ring"));
        search.Text = string.Empty;
        await SettleAsync();
        Assert.True(Named<CheckBox>(window, "gold ring").IsChecked);

        // Cancel sends nothing.
        pack.Sent.Clear();
        foreach (var answer in new[] { "Cancel", "Accept" })
        {
            Click(Named<Button>(window, "Drop"));
            await SettleAsync();
            var warning = Assert.IsType<Question>(Assert.Single(window.OwnedWindows));
            Assert.Contains(warning.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "gold ring");
            Assert.Empty(pack.Sent);
            Click(Named<Button>(warning, answer));
            await SettleAsync();
        }

        Assert.Equal("ground", pack.Things["11"].Where);
        Assert.Equal("90", pack.Things["12"].Where);
        Assert.Equal(["leather pack", "blue crystal", "silk robe", "gold-hilted dagger", "ruby"], Rows(window));

        Click(Named<Button>(window, "Containers..."));
        window.Close();
    }

    private static void Choose(Window window, string name, string choice)
    {
        var pick = window.GetVisualDescendants().OfType<ComboBox>().Single(box => Avalonia.Automation.AutomationProperties.GetName(box) == name);
        pick.SelectedItem = pick.Items.Single(item => item!.ToString() == choice);
    }

    [AvaloniaFact]
    public async Task What_was_handled_is_no_longer_ticked()
    {
        if (Pictures.Folder is null)
        {
            Application.Current!.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        }

        var pack = new Pack();
        var window = new InventoryWindow(pack.Keeper, pack.State);
        window.Show();
        await SettleAsync();

        // Moved ones, and the ruby that was there already.
        Click(Named<CheckBox>(window, "blue crystal"));
        Click(Named<CheckBox>(window, "ruby"));
        Choose(window, "Move to", "silk robe");
        await SettleAsync();
        Click(Named<Button>(window, "Move"));
        await SettleAsync();
        Assert.Equal("91", pack.Things["12"].Where);
        Assert.False(Named<CheckBox>(window, "blue crystal").IsChecked);
        Assert.False(Named<CheckBox>(window, "ruby").IsChecked);

        pack.Sent.Clear();
        Click(Named<CheckBox>(window, "gold-hilted dagger"));
        Choose(window, "Move to", "leather pack");
        await SettleAsync();
        Click(Named<Button>(window, "Move"));
        await SettleAsync();
        Assert.Equal(["get #14"], pack.Sent.Where(sent => sent.StartsWith("get")));

        // One that did not fit stays ticked, to try elsewhere. A marked one that was put back does not.
        pack.Full = "91";
        Click(Named<CheckBox>(window, "gold ring"));
        Choose(window, "Move to", "silk robe");
        await SettleAsync();
        Click(Named<Button>(window, "Move"));
        await SettleAsync();
        Assert.True(Named<CheckBox>(window, "gold ring").IsChecked);

        pack.Marked = "11";
        Click(Named<Button>(window, "Drop"));
        await SettleAsync();
        Click(Named<Button>(window.OwnedWindows[0] as Window ?? window, "Accept"));
        await SettleAsync();
        Assert.Equal("90", pack.Things["11"].Where);
        Assert.False(Named<CheckBox>(window, "gold ring").IsChecked);
        window.Close();
    }

    private static List<string?> Rows(Window window) =>
    [
        .. window.GetVisualDescendants().OfType<ListBoxItem>().Where(row => row.IsEffectivelyVisible).OrderBy(row => row.TranslatePoint(default, window)!.Value.Y)
            .Select(row => Avalonia.Automation.AutomationProperties.GetName(row.GetVisualDescendants().OfType<CheckBox>().First()))
    ];

    [AvaloniaFact]
    public async Task Stacks_take_a_number_and_containers_fold_sort_and_tick_whole()
    {
        if (Pictures.Folder is null)
        {
            Application.Current!.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        }

        var pack = new Pack();
        foreach (var id in new[] { "21", "22", "23" })
        {
            pack.Things[id] = ("gold ring", "90");
        }

        pack.Things["31"] = pack.Things["32"] = ("old parchment", "90");
        var window = new InventoryWindow(pack.Keeper, pack.State);
        window.Show();
        await SettleAsync();
        Assert.Empty(pack.Keeper.Working);
        Assert.True(window.GetVisualDescendants().OfType<ListBox>().Single().IsEnabled);

        // Four rings are one row. Scrolls never are: the same name can hold other spells.
        Assert.Equal(["leather pack", "blue crystal", "gold ring", "old parchment", "old parchment", "silk robe", "gold-hilted dagger", "ruby"], Rows(window));
        var number = window.GetVisualDescendants().OfType<TextBox>().Single(box => Avalonia.Automation.AutomationProperties.GetName(box) == "How many: gold ring");
        number.Focus();
        Assert.True(number.IsFocused);
        number.Text = "2";

        // Clicking away at once must not lose it.
        window.GetVisualDescendants().OfType<TextBox>().First().Focus();
        await SettleAsync();
        Assert.Null(Named<CheckBox>(window, "gold ring").IsChecked);
        Click(Named<Button>(window, "Drop"));
        await SettleAsync();
        var warning = Assert.IsType<Question>(Assert.Single(window.OwnedWindows));
        Assert.Contains(warning.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "gold ring (2)");
        Click(Named<Button>(warning, "Accept"));
        await SettleAsync();
        await SettleAsync();
        Assert.Equal(2, pack.Things.Values.Count(thing => thing == ("gold ring", "ground")));
        Assert.Equal(2, pack.Things.Values.Count(thing => thing == ("gold ring", "90")));

        Click(Named<Button>(window, "Category"));
        await SettleAsync();
        Assert.Equal(["leather pack", "gold ring", "blue crystal", "old parchment", "old parchment", "silk robe", "ruby", "gold-hilted dagger"], Rows(window));

        var categories = window.GetVisualDescendants().OfType<ComboBox>().Single(box => Avalonia.Automation.AutomationProperties.GetName(box) == "Show one category");
        Assert.Equal(["All categories", "Clothing", "Gems", "Scrolls", "Weapons"], categories.Items.Select(item => item!.ToString()));
        categories.SelectedIndex = 2;
        await SettleAsync();
        Assert.Equal(["leather pack", "blue crystal", "silk robe", "ruby"], Rows(window));

        // Looking again keeps what you picked.
        Click(Named<Button>(window, "Refresh"));
        await SettleAsync();
        Assert.Equal(["leather pack", "blue crystal", "silk robe", "ruby"], Rows(window));
        categories.SelectedIndex = 0;
        await SettleAsync();

        // Folded or not, the container's box ticks all that is in it.
        Click(Named<Button>(window, "Collapse all"));
        await SettleAsync();
        Assert.Equal(["leather pack", "silk robe"], Rows(window));
        Click(Named<CheckBox>(window, "silk robe"));
        Click(Named<Button>(window, "Expand all"));
        await SettleAsync();
        Assert.True(Named<CheckBox>(window, "ruby").IsChecked);
        Assert.False(Named<CheckBox>(window, "blue crystal").IsChecked);
        window.Close();
    }
}
