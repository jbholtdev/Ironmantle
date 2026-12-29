using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>Your player shop, on four pages: the shop itself, picking what to sell, what is for sale, and partners. Prices are set in a panel of their own.</summary>
public sealed class ShopCard : UserControl
{
    private static readonly string[] Pages = ["Shop", "Sell", "For sale", "Partners"];

    private readonly MainWindowViewModel _vm;
    private readonly ShopKeeper _shop;
    private readonly StackPanel _body = new() { Margin = new Thickness(7, 4, 7, 7), Spacing = 4 };
    private readonly HashSet<string> _ticked = [];
    private readonly Dictionary<string, string> _typed = [];
    private string _page = Pages[0];
    private string? _bag;
    private string? _pricing;
    private bool _writingSign;
    private ScrollViewer? _scroller;
    private Control? _pinned;
    private bool _waiting;
    private string _roomSeen = string.Empty;

    private readonly Action? _openPrices;

    /// <summary>Without a way to open the prices panel, it is that panel.</summary>
    public ShopCard(MainWindowViewModel vm, Action? openPrices = null)
    {
        (_vm, _shop, _openPrices) = (vm, vm.Shop, openPrices);
        MaxWidth = 560;
        HorizontalAlignment = HorizontalAlignment.Left;
        Content = _body;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _shop.Changed += Queue;
        _scroller = this.FindAncestorOfType<ScrollViewer>();
        if (_scroller is not null)
        {
            _scroller.ScrollChanged += OnScroll;
        }

        LayoutUpdated += OnLayout;
        _vm.Game.Changed += OnGame;
        Fill();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _shop.Changed -= Queue;
        if (_scroller is not null)
        {
            _scroller.ScrollChanged -= OnScroll;
        }

        LayoutUpdated -= OnLayout;
        _vm.Game.Changed -= OnGame;
        base.OnDetachedFromVisualTree(e);
    }

    // The width the panel has, not the width the text would like.
    protected override Size MeasureOverride(Size available)
    {
        var size = base.MeasureOverride(available);
        return double.IsFinite(available.Width) ? size.WithWidth(Math.Min(available.Width, MaxWidth)) : size;
    }

    private void OnScroll(object? sender, ScrollChangedEventArgs e) => KeepPinned();

    private void OnLayout(object? sender, EventArgs e) => KeepPinned();

    // The pinned bar moves down with the page once it would scroll out at the top.
    private void KeepPinned()
    {
        if (_scroller is null || _pinned?.RenderTransform is not TranslateTransform shift || _pinned.TranslatePoint(default, _scroller) is not { } at)
        {
            return;
        }

        var down = Math.Max(0, shift.Y - at.Y);
        if (Math.Abs(down - shift.Y) > 0.5)
        {
            shift.Y = down;
        }
    }

    // Only another room matters here: filling the page again would take the box you type in away.
    private void OnGame(HudTopic topics)
    {
        if (topics.HasFlag(HudTopic.Room) && RoomNow() != _roomSeen)
        {
            Queue();
        }
    }

    private string RoomNow() => $"{_vm.Game.RoomId}|{string.Join('|', _shop.Furniture().Select(spot => spot.Id))}";

    private void Queue()
    {
        if (!_waiting)
        {
            _waiting = true;
            Dispatcher.UIThread.Post(() =>
            {
                _waiting = false;
                Fill();
            });
        }
    }

    private void Fill()
    {
        _roomSeen = RoomNow();
        _body.Children.Clear();
        _pinned = null;
        var tabs = new WrapPanel();
        foreach (var page in Pages)
        {
            var tab = HudTheme.FlatButton(page, () =>
            {
                _page = page;
                Fill();
            }, "hud-choice");
            tab.Classes.Set("on", page == _page);
            tab.Margin = new Thickness(0, 0, 4, 4);
            tabs.Children.Add(tab);
        }

        if (_openPrices is not null)
        {
            _body.Children.Add(tabs);
        }

        var says = _shop.Working.Length > 0 ? _shop.Working + "..." : _shop.Notice;
        var news = Words(says, HudTheme.Gold);
        news.IsVisible = says.Length > 0;
        var pricing = _openPrices is null && _shop.Lots.Count > 0;
        if (!pricing)
        {
            _body.Children.Add(news);
        }

        var content = new StackPanel { Spacing = 4, IsEnabled = _shop.Working.Length == 0 };
        _body.Children.Add(content);
        if (_openPrices is null)
        {
            FillPrices(content);
            if (pricing && _pinned is Border { Child: StackPanel bar })
            {
                // Pinned with the button, so you see it from anywhere in a long list.
                bar.Children.Add(news);
            }

            return;
        }

        switch (_page)
        {
            case "Sell":
                FillSell(content);
                break;
            case "For sale":
                FillStock(content);
                break;
            case "Partners":
                FillPartners(content);
                break;
            default:
                FillShop(content);
                break;
        }

        if (_page is "Sell" or "For sale" && _shop.Bags is null && _shop.Working.Length == 0)
        {
            _ = _shop.FindBagsAsync();
        }
    }

    // ---- the shop -------------------------------------------------------------------------

    private void FillShop(StackPanel page)
    {
        if (_shop.Room is null)
        {
            page.Children.Add(Words("This room is not locked as your shop. Stand in your shop and lock it. Nothing is sold, pulled or changed in any other room.", HudTheme.Muted));
            var locks = HudTheme.FlatButton("Lock this room as my shop", _shop.Lock, "hud-plate");
            locks.IsEnabled = _shop.CanLock;
            ToolTip.SetTip(locks, "Remembers this room by the game's own number for it. Then find its other rooms from here.");
            page.Children.Add(Row(locks));
        }
        else
        {
            page.Children.Add(Row(Act("Read the shop", _shop.RefreshAsync, "Sends SHOP INFO and SHOP INVENTORY, reads the sign and looks at what you sell from, walking to each room of the shop"),
                Act("Find my other rooms", _shop.FindRoomsAsync, "Walks every way but out, locks the rooms there and remembers the directions. Do it again if you move a room.")));
        }

        if (_shop.Silver is { } silver)
        {
            Head(page, "Silver");
            Fact(page, "In the shop", $"{silver:N0}");
            if (_shop.Listed() is { Count: > 0 } listed)
            {
                Fact(page, $"Listed ({listed.Count})", $"{listed.Value:N0}");
                page.Children.Add(Words(AfterTaxWords(listed), HudTheme.Muted));
            }

            Fact(page, "Rent in", _shop.Rent.Split(',')[0]);
            var amount = Box("silver", "125,000 or 1.5m", 150);
            page.Children.Add(Row(
                amount,
                Act("Deposit", () => _shop.MoveSilverAsync(Take("silver"), true), "SHOP DEPOSIT"),
                Act("Withdraw", () => _shop.MoveSilverAsync(Take("silver"), false), "SHOP WITHDRAW. You get a bank note.")));
        }

        if (_shop.Room is not { } room)
        {
            AddRooms(page);
            return;
        }

        Head(page, "Sign");
        if (_writingSign)
        {
            var box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60, Text = _typed.GetValueOrDefault("sign", _shop.Sign) };
            box.TextChanged += (_, _) => _typed["sign"] = box.Text ?? string.Empty;
            page.Children.Add(box);
            page.Children.Add(Row(
                Act("Put it up", () =>
                {
                    _writingSign = false;
                    return _shop.SetSignAsync(Take("sign", _shop.Sign));
                }, "SHOP SIGN. An empty text takes the sign away."),
                Button("Cancel", () => { _typed.Remove("sign"); _writingSign = false; })));
        }
        else
        {
            page.Children.Add(Words(_shop.Sign.Length > 0 ? _shop.Sign : "No sign read yet.", _shop.Sign.Length > 0 ? HudTheme.White : HudTheme.Muted));
            page.Children.Add(Row(Button("Change it", () => _writingSign = true)));
        }

        var rooms = _shop.Rooms();
        foreach (var each in rooms)
        {
            Head(page, rooms.Count > 1 ? $"Sell from: {_shop.Label(each)}" : "Sell from");
            var spots = new WrapPanel();
            foreach (var spot in _shop.Furniture(each))
            {
                var on = each.Spots.Contains(spot.Name);
                var chip = Button(spot.Name, () => _shop.SetSpot(spot, !on));
                chip.Classes.Set("on", on);
                chip.Margin = new Thickness(0, 0, 4, 4);
                ToolTip.SetTip(chip, on ? "You sell from this. Click to leave it out." : "Click if you sell from this");
                spots.Children.Add(chip);
            }

            page.Children.Add(spots.Children.Count > 0 ? spots : Words(each == room ? "LOOK, so the room's description shows what is here." : "Read the shop to see what is there.", HudTheme.Muted));
        }

        AddRooms(page);
    }

    private void AddRooms(StackPanel page)
    {
        if (_vm.Hud.ShopRooms.Count == 0)
        {
            return;
        }

        Head(page, "Locked rooms");
        foreach (var room in _vm.Hud.ShopRooms.ToList())
        {
            var unlock = Button("Unlock", () => _shop.Unlock(room));
            Line(page, $"{_shop.Label(room)}: {room.Title} (u{room.Id})", room == _shop.Room ? "here" : string.Empty, unlock);
        }
    }

    // ---- putting things up for sale -------------------------------------------------------

    private void FillSell(StackPanel page)
    {
        var bags = _shop.Bags ?? [];
        var pick = new ComboBox { ItemsSource = bags.Select(bag => bag.Name).ToList(), PlaceholderText = "Pick a container", MinWidth = 230, SelectedIndex = bags.FindIndex(bag => bag.Id == _bag) };
        pick.SelectionChanged += (_, _) =>
        {
            if (pick.SelectedIndex >= 0 && bags[pick.SelectedIndex].Id != _bag)
            {
                _bag = bags[pick.SelectedIndex].Id;
                _ticked.Clear();
                _ = _shop.OpenAsync(_bag);
            }
        };
        page.Children.Add(Row(pick, Act("Look again", async () =>
        {
            await _shop.FindBagsAsync();
            if (_bag is not null)
            {
                await _shop.OpenAsync(_bag);
            }
        }, "INVENTORY CONTAINERS, then LOOK IN the one you picked")));

        Action? ticksChanged = null;
        var ticks = new List<(Control Tick, string Name)>();
        var noMatch = Words("Nothing here matches.", HudTheme.Muted);
        void Filter()
        {
            var typed = _typed.GetValueOrDefault("filter");
            ticks.ForEach(each => each.Tick.IsVisible = ShopKeeper.Matches(each.Name, typed));
            noMatch.IsVisible = ticks.Count > 0 && !ticks.Exists(each => each.Tick.IsVisible);
        }

        var taken = _shop.Lots.SelectMany(lot => lot.Ids).ToHashSet();
        var unique = _bag is not null && _shop.In(_bag) is { } inside ? ShopKeeper.Unique(inside.Where(item => !taken.Contains(item.Id))) : [];
        if (unique.Count > 0 || _shop.Lots.Count > 0)
        {
            var set = Button("Set prices", () =>
            {
                var only = _shop.AllSpots() is [var one] ? one.Key : string.Empty;
                var picked = unique.Where(lot => _ticked.Contains(lot.Ids[0])).ToList();
                foreach (var lot in picked)
                {
                    (lot.Spot, lot.BagId) = (only, _bag);
                }

                _ticked.Clear();
                _shop.AddLots(picked);
                _openPrices!();
            });
            void Count()
            {
                var ticked = unique.Count(lot => _ticked.Contains(lot.Ids[0]));
                (set.IsEnabled, set.Content) = (ticked > 0, ticked > 0 ? $"Set prices ({ticked})" : "Set prices");
            }

            Count();
            ticksChanged = Count;
            // Hides and shows what is there already, so the box keeps the keyboard while you type.
            var filter = Box("filter", "Filter by name", 150);
            filter.TextChanged += (_, _) => Filter();
            var bar = Row(filter, set);
            if (_shop.Lots.Count > 0)
            {
                var open = Button($"Open the price list ({_shop.Lots.Count})", _openPrices!);
                open.Margin = new Thickness(0, 0, 0, 4);
                bar.Children.Add(open);
            }

            _pinned = new Border { Background = HudTheme.Dock, Padding = new Thickness(0, 4, 0, 0), ZIndex = 1, RenderTransform = new TranslateTransform(), Child = bar };
            page.Children.Add(_pinned);
        }

        foreach (var lot in unique)
        {
            var tick = new CheckBox { Content = lot.Ids.Count > 1 ? $"{lot.Name}  ×{lot.Ids.Count}" : lot.Name, IsChecked = _ticked.Contains(lot.Ids[0]), MinHeight = 24, Padding = new Thickness(6, 0, 0, 0) };
            tick.IsCheckedChanged += (_, _) =>
            {
                _ = tick.IsChecked == true ? _ticked.Add(lot.Ids[0]) : _ticked.Remove(lot.Ids[0]);
                ticksChanged?.Invoke();
            };
            About(tick, new ShopItem(lot.Ids[0], lot.Name), _bag, "Recall");
            ticks.Add((tick, lot.Name));
            page.Children.Add(tick);
        }

        page.Children.Add(noMatch);
        Filter();

        if (unique.Count == 0 && _bag is not null && _shop.In(_bag) is not null)
        {
            page.Children.Add(Words("Nothing more in there.", HudTheme.Muted));
        }

    }

    // ---- prices, in their own panel -------------------------------------------------------

    private void FillPrices(StackPanel page)
    {
        if (_shop.Lots.Count == 0)
        {
            page.Children.Add(Words("Nothing to price. Tick items on the Sell page of the Shop panel and press Set prices.", HudTheme.Muted));
            return;
        }

        var spots = _shop.AllSpots();
        if (spots.Count == 0)
        {
            page.Children.Add(Words(_shop.Room is null ? "Stand in your locked shop room to list these." : "Pick what you sell from on the Shop page.", HudTheme.Muted));
        }

        var total = new TextBlock { FontSize = 13, Foreground = HudTheme.Muted, TextWrapping = TextWrapping.Wrap };
        void Sum()
        {
            var prices = _shop.Lots.Select(lot => (lot.Count, Price: ShopKeeper.ReadPrice(lot.Price))).ToList();
            total.Text = prices.Exists(lot => lot.Price is null)
                ? "Every item needs a price, such as 125,000, 250k or 1.5m."
                : $"{prices.Sum(lot => lot.Count)} for {prices.Sum(lot => lot.Count * lot.Price!.Value):N0} in all. You get {prices.Sum(lot => lot.Count * ShopKeeper.AfterTax(lot.Price!.Value)):N0} after tax.";
        }

        _pinned = new Border
        {
            Background = HudTheme.Dock, Padding = new Thickness(0, 4, 0, 4), ZIndex = 1, RenderTransform = new TranslateTransform(),
            Child = new StackPanel { Children = { Row(Act("List them", _shop.ListAsync, "Takes each item in your right hand and sends SHOP SELL, walking to the room it goes in. Stops if anything goes wrong.")), total } }
        };
        page.Children.Add(_pinned);
        foreach (var lot in _shop.Lots.ToList())
        {
            var name = Line(page, lot.Name, string.Empty, Button("Leave out", () => _shop.LeaveOut(lot)));
            if (lot.Ids.Count > 0)
            {
                About(name, new ShopItem(lot.Ids[0], lot.Name), lot.BagId, "Recall");
            }

            var says = new TextBlock { FontSize = 13, Foreground = HudTheme.Gold, VerticalAlignment = VerticalAlignment.Center };
            var price = new TextBox { Text = lot.Price, Watermark = "Price each", Width = 120 };
            void Say() => says.Text = ShopKeeper.ReadPrice(lot.Price) is { } silver ? $"{silver:N0}" : string.Empty;
            price.TextChanged += (_, _) =>
            {
                lot.Price = price.Text ?? string.Empty;
                Say();
                Sum();
            };
            var where = new ComboBox { ItemsSource = spots.Select(spot => _shop.Rooms().Count > 1 ? $"{LabelOf(spot)}: {spot.Name}" : spot.Name).ToList(), PlaceholderText = "Where", MinWidth = 130, SelectedIndex = spots.FindIndex(spot => spot.Key == lot.Spot) };
            where.SelectionChanged += (_, _) => lot.Spot = where.SelectedIndex >= 0 ? spots[where.SelectedIndex].Key : string.Empty;
            var parts = new List<Control> { price, where, says };
            if (lot.Ids.Count > 1)
            {
                var count = new NumericUpDown { Value = lot.Count, Minimum = 1, Maximum = lot.Ids.Count, Increment = 1, FormatString = "0", ShowButtonSpinner = false, MinWidth = 0, Width = 52 };
                ToolTip.SetTip(count, "How many to list, each at this price");
                count.ValueChanged += (_, e) =>
                {
                    lot.Count = (int)(e.NewValue ?? 1);
                    Sum();
                };
                parts.InsertRange(0, [Words("Sell", HudTheme.Ink), count, Words($"of {lot.Ids.Count} @", HudTheme.Ink)]);
            }

            page.Children.Add(Row([.. parts]));
            Say();
        }

        Sum();
    }

    // ---- what is for sale -----------------------------------------------------------------

    private void FillStock(StackPanel page)
    {
        if (_shop.Room is null)
        {
            page.Children.Add(Words("Stand in your locked shop room to see what is for sale there.", HudTheme.Muted));
            return;
        }

        var bags = _shop.Bags ?? [];
        var pick = new ComboBox { ItemsSource = (List<string>)["Keep it in hand", .. bags.Select(bag => bag.Name)], MinWidth = 200, SelectedIndex = bags.FindIndex(bag => bag.Id == _typed.GetValueOrDefault("into")) + 1 };
        pick.SelectionChanged += (_, _) => _typed["into"] = pick.SelectedIndex > 0 ? bags[pick.SelectedIndex - 1].Id : string.Empty;
        page.Children.Add(Row(Act("Read the shop", _shop.RefreshAsync, "Looks again at what is for sale, walking to each room of the shop"), Words("Pulled items:", HudTheme.Muted), pick));
        var shelves = new List<(int From, List<(string Name, int From, int To)> Lots, int To)>();
        var noMatch = Words("Nothing for sale matches.", HudTheme.Muted);
        void Filter()
        {
            var typed = _typed.GetValueOrDefault("filter-sale");
            var filtering = !string.IsNullOrWhiteSpace(typed);
            void Show(int from, int to, bool on)
            {
                for (var i = from; i < to; i++)
                {
                    page.Children[i].IsVisible = on;
                }
            }

            foreach (var shelf in shelves)
            {
                // Its heading stays only while something under it matches.
                Show(shelf.From, shelf.To, !filtering || shelf.Lots.Exists(lot => ShopKeeper.Matches(lot.Name, typed)));
                shelf.Lots.ForEach(lot => Show(lot.From, lot.To, ShopKeeper.Matches(lot.Name, typed)));
            }

            noMatch.IsVisible = filtering && !shelves.Exists(shelf => shelf.Lots.Exists(lot => ShopKeeper.Matches(lot.Name, typed)));
        }

        var filter = Box("filter-sale", "Filter by name", 150);
        filter.TextChanged += (_, _) => Filter();
        var bar = new StackPanel { Children = { Row(filter) } };
        if (_shop.Listed() is { Count: > 0 } listed)
        {
            bar.Children.Add(Words($"{listed.Count} listed for {listed.Value:N0}. {AfterTaxWords(listed)}", HudTheme.Gold));
        }

        _pinned = new Border { Background = HudTheme.Dock, Padding = new Thickness(0, 4, 0, 0), ZIndex = 1, RenderTransform = new TranslateTransform(), Child = bar };
        page.Children.Add(_pinned);
        var many = _shop.Rooms().Count > 1;
        foreach (var spot in _shop.AllSpots())
        {
            var items = _shop.In(spot.Id);
            var top = page.Children.Count;
            var lots = new List<(string Name, int From, int To)>();
            var groups = _shop.Alike(items ?? []);
            Head(page, $"{(many ? LabelOf(spot) + ": " : string.Empty)}{spot.Name} ({(items is null ? "?" : groups.Sum(_shop.CountOf))})");
            if (items is null or { Count: 0 })
            {
                page.Children.Add(Words(items is null ? "Not looked at yet." : "Empty.", HudTheme.Muted));
                shelves.Add((top, lots, page.Children.Count));
                continue;
            }

            foreach (var alike in groups)
            {
                var count = _shop.CountOf(alike);
                var from = page.Children.Count;
                var item = alike[0];
                var pull = new NumericUpDown { Value = 1, Minimum = 1, Maximum = count, Increment = 1, FormatString = "0", ShowButtonSpinner = false, MinWidth = 0, Width = 52, IsVisible = count > 1 };
                ToolTip.SetTip(pull, "How many to pull");

                // The name on its own line: beside the price and buttons a narrow panel would cut it off.
                var name = Words(count > 1 ? $"{item.Name}  ×{count}" : item.Name, HudTheme.White);
                About(name, item, null, "Inspect");
                page.Children.Add(name);
                Line(page, _shop.PriceOf(item) is { } price ? $"{price:N0}{(count > 1 ? " each" : string.Empty)}" : "price not known", string.Empty,
                    Button("Price", () => _pricing = _pricing == item.Id ? null : item.Id),
                    pull,
                    Act("Pull", () => _shop.PullAsync([.. alike.Take((int)(pull.Value ?? 1))], _typed.GetValueOrDefault("into") is { Length: > 0 } into ? into : null, (int)(pull.Value ?? 1)), "PULL it out of the shop"));
                if (_pricing == item.Id)
                {
                    page.Children.Add(Row(Box("price", "New price", 130), Act("Set", () =>
                    {
                        _pricing = null;
                        return _shop.PriceAsync(alike, Take("price"));
                    }, alike.Count > 1 ? "SHOP PRICE, for every one of them" : "SHOP PRICE")));
                }

                lots.Add((item.Name, from, page.Children.Count));
            }

            shelves.Add((top, lots, page.Children.Count));
        }

        page.Children.Add(noMatch);
        Filter();
    }

    // ---- partners -------------------------------------------------------------------------

    private void FillPartners(StackPanel page)
    {
        if (_shop.Silver is null)
        {
            page.Children.Add(Words("Read the shop first, on the Shop page.", HudTheme.Muted));
            return;
        }

        Fact(page, "Owner", _shop.Owner);
        Head(page, $"Partners ({_shop.Partners.Count})");
        foreach (var partner in _shop.Partners.ToList())
        {
            Line(page, partner, string.Empty, Act("Remove", () => _shop.SetPartnerAsync(partner, false), "SHOP PARTNER CLEAR"));
        }

        page.Children.Add(Row(Box("partner", "Character's name", 170), Act("Offer partnership", () => _shop.SetPartnerAsync(Take("partner").Trim(), true), "SHOP PARTNER. A partner can sell from your shop.")));
        if (_shop.Banned.Count > 0)
        {
            Head(page, $"Banned ({_shop.Banned.Count})");
            page.Children.Add(Words(string.Join(", ", _shop.Banned), HudTheme.Ink));
        }
    }

    // ---- parts ----------------------------------------------------------------------------

    private static string AfterTaxWords((int Count, long Value, long AfterTax, int Unpriced) listed) =>
        $"You get {listed.AfterTax:N0} after tax if it all sells.{(listed.Unpriced > 0 ? $" {listed.Unpriced} without a known price left out." : string.Empty)}";

    private string LabelOf(ShopSpot spot) => _shop.Rooms().Find(room => room.Id == spot.RoomId) is { } room ? _shop.Label(room) : string.Empty;

    private string Take(string box, string otherwise = "") => _typed.Remove(box, out var text) ? text : otherwise;

    private TextBox Box(string id, string hint, double width)
    {
        var box = new TextBox { Text = _typed.GetValueOrDefault(id), Watermark = hint, Width = width };
        box.TextChanged += (_, _) => _typed[id] = box.Text ?? string.Empty;
        return box;
    }

    private Button Button(string text, Action click) => HudTheme.FlatButton(text, () =>
    {
        click();
        Fill();
    }, "hud-choice");

    /// <summary>Shows what the game says about an item when you point at it, and asks for more from a right-click menu.</summary>
    private void About(Control part, ShopItem item, string? bagId, string first)
    {
        if (part is TextBlock text)
        {
            // Without a background only the letters themselves would answer the mouse.
            text.Background = Brushes.Transparent;
        }

        // A scroll's spells are what matters about it.
        first = ShopKeeper.IsScroll(item.Name) ? "Read" : first;
        const string Hint = "Right-click for Recall, Inspect, Analyze and Read";
        var tip = new TextBlock { Text = _shop.Told(item) ?? Hint, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
        ToolTip.SetTip(part, tip);
        ToolTip.SetShowDelay(part, 600);
        ToolTip.AddToolTipOpeningHandler(part, async (_, _) => tip.Text = await _shop.PeekAsync(item, first) ?? Hint);
        var menu = new MenuFlyout { Placement = PlacementMode.Pointer };
        foreach (var verb in new[] { "Recall", "Inspect", "Analyze", "Read" })
        {
            var entry = new MenuItem { Header = verb };
            entry.Click += (_, _) => _ = _shop.AskAboutAsync(item, verb, bagId);
            menu.Items.Add(entry);
        }

        part.ContextFlyout = menu;
    }

    private static Button Act(string text, Func<Task> click, string tip)
    {
        var button = HudTheme.FlatButton(text, () => _ = click(), "hud-plate");
        ToolTip.SetTip(button, tip);
        return button;
    }

    private static WrapPanel Row(params Control[] parts)
    {
        var row = new WrapPanel();
        foreach (var part in parts)
        {
            part.Margin = new Thickness(0, 0, 6, 4);
            part.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(part);
        }

        return row;
    }

    private static void Head(StackPanel page, string text) => page.Children.Add(new TextBlock
    {
        Text = text, FontFamily = HudTheme.Caps, FontWeight = FontWeight.Bold, FontSize = 16, Foreground = HudTheme.Brass, Margin = new Thickness(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap
    });

    private static void Fact(StackPanel page, string label, string value) => Line(page, label, value);

    private static TextBlock Line(StackPanel page, string text, string value, params Control[] buttons)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        var name = new TextBlock { Text = text, FontSize = 14, Foreground = HudTheme.Ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(name, text);
        var said = new TextBlock { Text = value, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = HudTheme.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        var side = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(buttons.Length > 0 ? 8 : 0, 0, 0, 0) };
        side.Children.AddRange(buttons);
        Grid.SetColumn(said, 1);
        Grid.SetColumn(side, 2);
        row.Children.AddRange([name, said, side]);
        page.Children.Add(row);
        return name;
    }

    private static TextBlock Words(string text, IBrush ink) => new() { Text = text, FontSize = 13, Foreground = ink, TextWrapping = TextWrapping.Wrap };
}
