using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Controls;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

/// <summary>Everything in the containers you carry: find it, tick it, and drop, move, discard or give it.</summary>
public sealed class InventoryWindow : Window
{
    /// <summary>A line in one of the drop-downs. Without an item it is "All containers", or asks you to pick.</summary>
    private sealed record Choice(ShopItem? Item, string Text)
    {
        public override string ToString() => Text;
    }

    /// <summary>A container, or a stack in it. A stack can be of one.</summary>
    private sealed record Line(string Key, ShopItem Bag, bool IsBag, bool Open, IReadOnlyList<PackItem> Items)
    {
        public bool Same(Line other) => Key == other.Key && Open == other.Open && Items.SequenceEqual(other.Items);
    }

    private const string RowColumns = "*,170,130";

    private readonly PackKeeper _packs;
    private readonly GameState _game;
    private readonly ShopKeeper? _shop;
    private bool _asked;
    private readonly HashSet<string> _ticked = [];
    private readonly ObservableCollection<Line> _rows = [];
    private readonly HashSet<string> _closed = [];
    private List<PackItem> _shown = [];
    private bool _byCategory;
    private bool _backwards;
    private readonly TextBox _search = new() { Watermark = "Find items by name or category" };
    private readonly ComboBox _bag = Pick("Show one container", 230);
    private readonly ComboBox _category = Pick("Show one category", 170);
    private readonly Button _containers;
    private readonly Button _refresh;
    private readonly CheckBox _all = new() { MinHeight = 0, MinWidth = 0 };
    private readonly Button _sortName;
    private readonly Button _sortCategory;
    private readonly Button _fold;
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = HudTheme.Muted };
    private readonly Button _clear;
    private readonly ListBox _list;
    private readonly TextBlock _empty = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = HudTheme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(30) };
    private readonly TextBlock _news = new() { Foreground = HudTheme.Gold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, MinHeight = 20 };
    private readonly Button _stop;
    private readonly WrapPanel _actions = new();
    private readonly ComboBox _moveTo = Pick("Move to", 210);
    private readonly ComboBox _discardIn = Pick("Discard in", 210);
    private readonly TextBox _name = new() { Watermark = "Name", Width = 130 };
    private readonly Button _drop;
    private readonly Button _move;
    private readonly Button _discard;
    private readonly Button _give;
    private readonly Button _sell;
    private bool _filling;
    private bool _queued;

    /// <param name="shop">Asks the game about an item. Without it, that is left out.</param>
    public InventoryWindow(PackKeeper packs, GameState game, ShopKeeper? shop = null)
    {
        (_packs, _game, _shop) = (packs, game, shop);
        Title = "Inventory";
        Width = 1240;
        Height = 780;
        MinWidth = 720;
        MinHeight = 420;
        ShowInTaskbar = false;
        Background = HudTheme.Ground;
        FontFamily = HudTheme.Body;
        FontSize = 14;

        _sortName = HudTheme.FlatButton("Item", () => Sort(false));
        _sortCategory = HudTheme.FlatButton("Category", () => Sort(true));
        _fold = Button("Collapse all", FoldAll, "Shows only the containers, or everything again");
        ToolTip.SetTip(_all, "Tick everything the search finds");
        Avalonia.Automation.AutomationProperties.SetName(_all, "Tick all");
        _containers = Button("Containers...", ShowContainers, "Pick the containers to show");
        _refresh = Button("Refresh", () => _ = _packs.RefreshAsync(), "Look in every container again");
        _clear = Button("Untick all", ClearTicks, "Also those the search leaves out");
        _stop = Button("Stop", _packs.Stop, "Stops after this item, and takes back an offer that is still open", "login-danger");
        _drop = Button("Drop", () => _ = WarnAsync("drop", "on the ground", _packs.DropAsync), "Drop the ticked items on the ground");
        _sell = Button("Sell", () => _ = WarnAsync("sell", "to whoever buys here", _packs.SellAsync), "Sell the ticked items in this shop. What they do not want is put back.");
        _move = Button("Move", () =>
        {
            if (Chosen(_moveTo) is { } to)
            {
                Act(items => _packs.MoveAsync(items, to));
            }
        }, "Move the ticked items to that container");
        _discard = Button("Discard", () =>
        {
            if (Chosen(_discardIn) is { } bin)
            {
                _ = WarnAsync("discard", $"in {bin.Name}", items => _packs.DiscardAsync(items, bin));
            }
        }, "Throw the ticked items in there");
        _give = Button("Give", Give, "Offers the ticked items one by one, the next when the last is accepted");

        _list = new ListBox
        {
            ItemsSource = _rows,
            Classes = { "rows" },
            Padding = new Thickness(0, 4),
            ItemTemplate = new FuncDataTemplate<Line>((line, _) => line is null ? null : new Row(this, line))
        };

        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,Auto"), ColumnSpacing = 8, Children = { _search, _category, _bag, _containers, _refresh } };
        for (var i = 0; i < top.Children.Count; i++)
        {
            Grid.SetColumn(top.Children[i], i);
        }

        // The same room at the sides as a row has, so the ticks stand under each other.
        var heads = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions(RowColumns),
            Margin = new Thickness(9, 10, 9, 4),
            Children = { new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { _all, _sortName } }, _sortCategory, Word("How many") }
        };
        _sortCategory.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(heads.Children[1], 1);
        Grid.SetColumn(heads.Children[2], 2);

        var counts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 8, 0, 0), Children = { _fold, _count, _clear } };
        var news = new DockPanel { Margin = new Thickness(0, 6), Children = { _stop, _news } };
        DockPanel.SetDock(_stop, Avalonia.Controls.Dock.Right);

        foreach (var group in new Control[][] { [_drop, _sell], [Word("Move to"), _moveTo, _move], [Word("Discard in"), _discardIn, _discard], [Word("Give to"), _name, _give] })
        {
            var together = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 22, 6) };
            together.Children.AddRange(group);
            _actions.Children.Add(together);
        }

        var page = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto,Auto"), Margin = new Thickness(14, 14, 14, 8) };
        var parts = new Control[] { top, heads, new Panel { Children = { _list, _empty } }, counts, news, _actions };
        for (var i = 0; i < parts.Length; i++)
        {
            Grid.SetRow(parts[i], i);
            page.Children.Add(parts[i]);
        }

        Content = page;

        _search.TextChanged += (_, _) => Fill();
        _bag.SelectionChanged += (_, _) => FillUnlessFilling();
        _category.SelectionChanged += (_, _) => FillUnlessFilling();
        _moveTo.SelectionChanged += (_, _) => FillUnlessFilling();
        _discardIn.SelectionChanged += (_, _) => FillUnlessFilling();
        _name.TextChanged += (_, _) => Fill();
        _name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _give.IsEnabled)
            {
                e.Handled = true;
                Give();
            }
        };
        _all.Click += (_, _) => Tick(_shown, _all.IsChecked == true ? _shown.Count : 0);
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);

        _packs.Changed += OnPacks;
        if (_shop is not null)
        {
            _shop.Changed += Queue;
        }

        _packs.Handled += Untick;
        _packs.BinAsked = AskToBinAsync;
        _packs.OfferMade = (item, offer) => new Question("Offer", offer.Silver is { } silver ? $"Sell the {item.Name} for {silver:N0} silver?" : $"Sell the {item.Name}?",
            new TextBlock { Text = offer.Words, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 8) }, "Sell").ShowDialog<bool>(this);
        _game.Changed += OnGame;
        Opened += (_, _) =>
        {
            _search.Focus();
            _ = _packs.RefreshAsync();
        };
        Closed += (_, _) =>
        {
            _packs.Changed -= OnPacks;
            if (_shop is not null)
            {
                _shop.Changed -= Queue;
            }

            _packs.Handled -= Untick;
            _packs.OfferMade = null;
            _packs.BinAsked = null;
            _game.Changed -= OnGame;
            _packs.Stop();
        };
        Fill();
    }

    private static ComboBox Pick(string name, double width)
    {
        var pick = new ComboBox { Width = width };
        Avalonia.Automation.AutomationProperties.SetName(pick, name);
        return pick;
    }

    private static TextBlock Word(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };

    internal static Button Button(string text, Action click, string? tip, string kind = "login-secondary")
    {
        var button = HudTheme.FlatButton(text, click, kind);
        button.Focusable = true;
        ToolTip.SetTip(button, tip);
        return button;
    }

    private static ShopItem? Chosen(ComboBox pick) => (pick.SelectedItem as Choice)?.Item;

    // Not for what a tip asks: that ends without a word, and may come between other things.
    private bool Busy => _packs.Working.Length > 0 || (_asked && _shop!.Working.Length > 0);

    private List<PackItem> Ticked() => [.. _packs.Items.Where(item => _ticked.Contains(item.Id)).OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)];

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || _bag.IsDropDownOpen || _category.IsDropDownOpen || _moveTo.IsDropDownOpen || _discardIn.IsDropDownOpen)
        {
            return;
        }

        e.Handled = true;
        if (!string.IsNullOrEmpty(_search.Text))
        {
            _search.Text = string.Empty;
        }
        else
        {
            Close();
        }
    }

    private void OnGame(HudTopic topics)
    {
        if (topics.HasFlag(HudTopic.Room))
        {
            Queue();
        }
    }

    private void OnPacks()
    {
        _asked = false;
        Queue();
    }

    private void Queue()
    {
        if (!_queued)
        {
            _queued = true;
            Dispatcher.UIThread.Post(() =>
            {
                _queued = false;
                Fill();
            });
        }
    }

    private void FillUnlessFilling()
    {
        if (!_filling)
        {
            Fill();
        }
    }

    // ---- the list -------------------------------------------------------------------------

    private void Fill()
    {
        _filling = true;
        var bags = _packs.Bags.OrderBy(bag => bag.Name, StringComparer.OrdinalIgnoreCase).ToList();
        SetChoices(_bag, "All containers", bags);
        if (!Busy)
        {
            // While it looks again, a category can be gone for a moment.
            SetChoices(_category, "All categories", [.. _packs.Items.Select(item => item.Category).Distinct()
                .OrderBy(category => category.Length == 0).ThenBy(category => category, StringComparer.OrdinalIgnoreCase)
                .Select(category => new ShopItem(category, category.Length == 0 ? "No category" : category))]);
        }

        SetChoices(_moveTo, "Pick a container", bags);
        SetChoices(_discardIn, "Pick a container", _packs.RoomContainers(), "None in this room");
        _filling = false;

        var known = _packs.Items.Select(item => item.Id).ToHashSet();
        if (!Busy)
        {
            // While it looks again, items are gone for a moment.
            _ticked.IntersectWith(known);
        }

        var bagId = Chosen(_bag)?.Id;
        var category = Chosen(_category)?.Id;
        _shown = [.. _packs.Items.Where(item => (bagId is null || item.BagId == bagId) && (category is null || item.Category == category) && ShopKeeper.Matches($"{item.Name} {item.Category}", _search.Text))];
        SetRows([.. bags.SelectMany(Lines)]);
        _empty.IsVisible = _rows.Count == 0;
        _empty.Text = Busy ? string.Empty
            : _packs.Items.Count > 0 ? "Nothing here matches."
            : _packs.AllBags.Count > 0 && bags.Count == 0 ? "Every container is ignored. Pick some under Containers."
            : "Nothing to show yet. Press Refresh.";
        ShowTicks();
    }

    private void SetChoices(ComboBox pick, string first, List<ShopItem> items, string? none = null)
    {
        List<Choice> choices = [new(null, items.Count == 0 && none is not null ? none : first), .. items.Select(item => new Choice(item, item.Name))];

        // Filling it again would close it while you pick.
        if (pick.ItemsSource is List<Choice> old && old.SequenceEqual(choices))
        {
            return;
        }

        var chosen = Chosen(pick)?.Id;
        pick.ItemsSource = choices;
        pick.SelectedItem = choices.Find(choice => choice.Item?.Id == chosen) ?? choices[0];
    }

    private bool Searching => !string.IsNullOrWhiteSpace(_search.Text) || Chosen(_category) is not null;

    private IEnumerable<Line> Lines(ShopItem bag)
    {
        var items = _shown.FindAll(item => item.BagId == bag.Id);
        if (items.Count == 0)
        {
            yield break;
        }

        // What a search finds is never left folded away.
        var open = Searching || !_closed.Contains(bag.Id);
        yield return new Line(bag.Id, bag, true, open, items);
        if (!open)
        {
            yield break;
        }

        var stacks = items.GroupBy(item => item.Stack).Select(alike => new Line(alike.Key, bag, false, true, [.. alike]));
        var name = (Line line) => line.Items[0].Name;
        var category = (Line line) => line.Items[0].Category;

        // Without a category last, whichever way it goes.
        var sorted = (_byCategory, _backwards) switch
        {
            (false, false) => stacks.OrderBy(name, StringComparer.OrdinalIgnoreCase),
            (false, true) => stacks.OrderByDescending(name, StringComparer.OrdinalIgnoreCase),
            (true, false) => stacks.OrderBy(line => category(line).Length == 0).ThenBy(category).ThenBy(name, StringComparer.OrdinalIgnoreCase),
            (true, true) => stacks.OrderBy(line => category(line).Length == 0).ThenByDescending(category).ThenBy(name, StringComparer.OrdinalIgnoreCase)
        };
        foreach (var line in sorted)
        {
            yield return line;
        }
    }

    private void Sort(bool byCategory)
    {
        (_backwards, _byCategory) = (byCategory == _byCategory && !_backwards, byCategory);
        Fill();
    }

    private void Fold(string bagId)
    {
        if (!_closed.Remove(bagId))
        {
            _closed.Add(bagId);
        }

        Fill();
    }

    private bool AllFolded => _packs.Bags.All(bag => _closed.Contains(bag.Id) || !_packs.Items.Any(item => item.BagId == bag.Id));

    private void FoldAll()
    {
        if (AllFolded)
        {
            _closed.Clear();
        }
        else
        {
            _closed.UnionWith(_packs.Bags.Select(bag => bag.Id));
        }

        Fill();
    }

    // Changes only the rows that differ, so the list stays where you scrolled it, and a box you type in stays.
    private void SetRows(List<Line> rows)
    {
        var stay = rows.Select(line => line.Key).ToHashSet();
        for (var i = _rows.Count - 1; i >= 0; i--)
        {
            if (!stay.Contains(_rows[i].Key))
            {
                _rows.RemoveAt(i);
            }
        }

        for (var i = 0; i < rows.Count; i++)
        {
            if (i >= _rows.Count)
            {
                _rows.Add(rows[i]);
            }
            else if (!_rows[i].Same(rows[i]))
            {
                if (_rows[i].Key != rows[i].Key && _rows.Count < rows.Count)
                {
                    _rows.Insert(i, rows[i]);
                }
                else
                {
                    _rows[i] = rows[i];
                }
            }
        }

        while (_rows.Count > rows.Count)
        {
            _rows.RemoveAt(_rows.Count - 1);
        }
    }

    /// <summary>Ticks the first so many, and unticks the rest.</summary>
    private void Tick(IReadOnlyList<PackItem> items, int count)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (i < count)
            {
                _ticked.Add(items[i].Id);
            }
            else
            {
                _ticked.Remove(items[i].Id);
            }
        }

        ShowTicks();
    }

    // Or the next action would take it along again: it keeps its id in its new place.
    private void Untick(PackItem item) => _ticked.Remove(item.Id);

    private int TickedIn(IReadOnlyList<PackItem> items) => items.Count(item => _ticked.Contains(item.Id));

    private static bool? Mark(int ticked, int of) => ticked == 0 ? false : ticked == of ? true : null;

    private void ClearTicks()
    {
        _ticked.Clear();
        ShowTicks();
    }

    private void ShowTicks()
    {
        foreach (var row in _list.GetVisualDescendants().OfType<Row>())
        {
            row.ShowTicks();
        }

        ShowState();
    }

    /// <summary>One container or stack in the list.</summary>
    private sealed class Row : Grid
    {
        private readonly InventoryWindow _window;
        private readonly Line _line;
        private readonly CheckBox _tick;
        private readonly TextBlock _news = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = HudTheme.Muted };
        private readonly TextBox? _number;
        private bool _showing;

        public Row(InventoryWindow window, Line line)
        {
            (_window, _line) = (window, line);
            ColumnDefinitions = new ColumnDefinitions(RowColumns);
            Background = Brushes.Transparent;

            // The theme gives every tick box 32 pixels, which is too much for a list.
            _tick = new CheckBox { MinHeight = 0, MinWidth = 0, Margin = new Thickness(line.IsBag ? 0 : 26, -5, 0, -5) };
            _tick.Click += (_, _) => window.Tick(line.Items, _tick.IsChecked == true ? line.Items.Count : 0);
            Avalonia.Automation.AutomationProperties.SetName(_tick, line.IsBag ? line.Bag.Name : line.Items[0].Name);
            Children.Add(_tick);
            if (line.IsBag)
            {
                var fold = HudTheme.FlatButton($"{(line.Open ? "▾" : "▸")}  {line.Bag.Name}", () => window.Fold(line.Bag.Id));
                fold.FontWeight = FontWeight.SemiBold;
                fold.Foreground = HudTheme.Gold;
                fold.Padding = new Thickness(6, 0);
                fold.Margin = new Thickness(28, 0, 0, 0);
                fold.VerticalAlignment = VerticalAlignment.Center;
                var ignore = HudTheme.FlatButton("Ignore", () => _ = window._packs.IgnoreAsync(line.Bag, true));
                ignore.Padding = new Thickness(6, 0);
                ignore.Foreground = HudTheme.Muted;
                ignore.VerticalAlignment = VerticalAlignment.Center;
                ToolTip.SetTip(ignore, "Never show this container or what is in it. Bring it back under Containers.");
                Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Children = { fold } });
                Children.Add(_news);
                SetColumn(_news, 1);
                Children.Add(ignore);
                SetColumn(ignore, 2);
            }
            else
            {
                // Over the whole name and category, so a click anywhere there ticks.
                var category = new TextBlock { Text = line.Items[0].Category, Foreground = HudTheme.Muted, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                SetColumn(category, 1);
                SetColumnSpan(_tick, 2);
                _tick.HorizontalAlignment = _tick.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                _tick.Content = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,170"),
                    Background = Brushes.Transparent,
                    Children = { new TextBlock { Text = line.Items[0].Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }, category }
                };
                if (window._shop is { } shop)
                {
                    ItemAbout.Attach(_tick, shop, new ShopItem(line.Items[0].Id, line.Items[0].Name), line.Bag.Id, free: () => !window.Busy, asked: () => window._asked = true, show: true);
                }

                if (line.Items.Count > 1)
                {
                    _number = new TextBox { Classes = { "form-field" }, Width = 46, MinHeight = 0, Height = 22, Padding = new Thickness(6, 0), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Right };
                    Avalonia.Automation.AutomationProperties.SetName(_number, $"How many: {line.Items[0].Name}");
                    _number.TextChanged += (_, _) =>
                    {
                        if (_number.IsFocused)
                        {
                            TakeNumber();
                        }
                    };
                    _number.GotFocus += (_, _) => Dispatcher.UIThread.Post(_number.SelectAll);
                    _number.LostFocus += (_, _) =>
                    {
                        TakeNumber();
                        ShowTicks();
                    };
                    _number.AddHandler(KeyDownEvent, OnNumberKey, RoutingStrategies.Tunnel);
                    _news.Text = $"of {line.Items.Count}";
                    var many = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, -2), Children = { _number, _news } };
                    SetColumn(many, 2);
                    Children.Add(many);
                }
            }

            ShowTicks();
        }

        public void ShowTicks()
        {
            var ticked = _window.TickedIn(_line.Items);
            _showing = true;
            _tick.IsChecked = Mark(ticked, _line.Items.Count);
            if (_line.IsBag)
            {
                _news.Text = ticked > 0 ? $"{ticked} of {_line.Items.Count} ticked" : Items(_line.Items.Count);
            }

            // Not while you type: an emptied box would fill itself with 0.
            if (_number is { IsFocused: false })
            {
                _number.Text = $"{ticked}";
            }

            _showing = false;
        }

        // At once, so there is nothing to forget to press.
        private void TakeNumber()
        {
            var count = int.TryParse(_number!.Text, out var typed) ? Math.Clamp(typed, 0, _line.Items.Count) : 0;
            if (!_showing && count != _window.TickedIn(_line.Items))
            {
                _window.Tick(_line.Items, count);
            }
        }

        private void OnNumberKey(object? sender, KeyEventArgs e)
        {
            if (e.Key is Key.Up or Key.Down)
            {
                e.Handled = true;
                _number!.Text = $"{Math.Clamp(_window.TickedIn(_line.Items) + (e.Key == Key.Up ? 1 : -1), 0, _line.Items.Count)}";
                _number.SelectAll();
            }
        }
    }

    private void ShowState()
    {
        var ticked = TickedIn(_packs.Items);
        var shown = TickedIn(_shown);
        _all.IsChecked = Mark(shown, _shown.Count);
        var arrow = _backwards ? " ▼" : " ▲";
        _sortName.Content = "Item" + (_byCategory ? string.Empty : arrow);
        _sortCategory.Content = "Category" + (_byCategory ? arrow : string.Empty);
        _fold.Content = AllFolded ? "Expand all" : "Collapse all";
        _fold.IsEnabled = !Searching && _packs.Items.Count > 0;
        _count.Text = $"{Items(_shown.Count)} shown of {_packs.Items.Count}. {ticked} ticked{(ticked > shown ? $", {ticked - shown} of them not shown" : string.Empty)}.";
        _clear.IsVisible = ticked > 0;

        _news.Text = _packs.Working.Length > 0 ? _packs.Working + "..." : !_asked ? _packs.Notice : _shop!.Working.Length > 0 ? _shop.Working + "..." : _shop.Notice;
        _stop.IsVisible = _packs.Working.Length > 0;
        _list.IsEnabled = _all.IsEnabled = _clear.IsEnabled = _refresh.IsEnabled = _containers.IsEnabled = !Busy;

        var can = !Busy && ticked > 0;
        _drop.IsEnabled = _sell.IsEnabled = can;
        _move.IsEnabled = can && Chosen(_moveTo) is not null;
        _discard.IsEnabled = can && Chosen(_discardIn) is not null;
        _give.IsEnabled = can && !string.IsNullOrWhiteSpace(_name.Text);
    }

    private static string Items(int count) => count == 1 ? "1 item" : $"{count} items";

    // ---- containers -----------------------------------------------------------------------

    private void ShowContainers()
    {
        var list = new StackPanel { Spacing = 2, MinWidth = 240 };
        list.Children.Add(new TextBlock { Text = "Show these containers", Margin = new Thickness(0, 0, 0, 6), FontWeight = FontWeight.SemiBold });
        foreach (var bag in _packs.AllBags.DistinctBy(bag => bag.Name).OrderBy(bag => bag.Name, StringComparer.OrdinalIgnoreCase))
        {
            var tick = new CheckBox { Content = bag.Name, IsChecked = !_packs.IsIgnored(bag), MinHeight = 26 };
            tick.Click += async (_, _) =>
            {
                // One at a time: the next waits until this one has been looked in.
                list.IsEnabled = false;
                await _packs.IgnoreAsync(bag, tick.IsChecked != true);
                tick.IsChecked = !_packs.IsIgnored(bag);
                list.IsEnabled = true;
            };
            list.Children.Add(tick);
        }

        if (_packs.AllBags.Count == 0)
        {
            list.Children.Add(new TextBlock { Text = "None found yet. Press Refresh.", Foreground = HudTheme.Muted });
        }

        var flyout = new Flyout { Content = new ScrollViewer { Content = list, MaxHeight = 480 }, Placement = PlacementMode.BottomEdgeAlignedRight };
        flyout.FlyoutPresenterClasses.Add("iron");
        flyout.ShowAt(_containers);
    }

    // ---- actions --------------------------------------------------------------------------

    private void Act(Func<IReadOnlyList<PackItem>, Task> action)
    {
        if (!Busy && Ticked() is { Count: > 0 } items)
        {
            _ = action(items);
        }
    }

    private void Give() => Act(items => _packs.GiveAsync(items, _name.Text ?? string.Empty));

    private async Task WarnAsync(string verb, string where, Func<IReadOnlyList<PackItem>, Task> action)
    {
        var items = Ticked();
        if (!Busy && items.Count > 0 && await Warning($"You are going to {verb} {(items.Count == 1 ? "this item" : $"these {items.Count} items")} {where}:",
            [.. items.GroupBy(item => item.Stack).Select(alike => (alike.First().Name + (alike.Count() > 1 ? $" ({alike.Count()})" : string.Empty), _packs.Bag(alike.First().BagId)?.Name ?? string.Empty))]).ShowDialog<bool>(this))
        {
            await action(items);
        }
    }
    private async Task<IReadOnlyList<PackItem>> AskToBinAsync(IReadOnlyList<Unwanted> unwanted, ShopItem bin)
    {
        var list = new StackPanel { Spacing = 4, Margin = new Thickness(10, 8) };
        foreach (var (item, words, junk) in unwanted)
        {
            var about = new StackPanel { Children = { new TextBlock { Text = item.Name, TextWrapping = TextWrapping.Wrap }, new TextBlock { Text = words, Foreground = HudTheme.Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap } } };
            var tick = new CheckBox { IsChecked = junk, Content = about, Tag = item, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            Avalonia.Automation.AutomationProperties.SetName(tick, item.Name);
            list.Children.Add(tick);
        }

        var yes = await new Question("Not wanted", $"Put these in the {bin.Name}?", list, "Bin it", "What you don't tick stays in your containers. Items marked as unsellable are kept.", "Keep all").ShowDialog<bool>(this);
        return yes ? [.. list.Children.OfType<CheckBox>().Where(tick => tick.IsChecked == true).Select(tick => (PackItem)tick.Tag!)] : [];
    }

    /// <summary>Names every item before it leaves your inventory.</summary>
    private static Question Warning(string what, IReadOnlyList<(string Name, string From)> items)
    {
        var list = new StackPanel { Spacing = 3, Margin = new Thickness(10, 8) };
        foreach (var (name, from) in items)
        {
            var bag = new TextBlock { Text = from, Foreground = HudTheme.Muted, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(bag, 1);
            list.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("3*,2*"), ColumnSpacing = 10, Children = { new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap }, bag } });
        }

        return new Question("Warning", what, list, "Accept", "Items marked as unsellable are kept.");
    }
}

/// <summary>Asks before something that cannot be undone. True for the first button.</summary>
public sealed class Question : Window
{
    public Question(string title, string what, Control about, string yes, string note = "", string no = "Cancel")
    {
        Title = title;
        Width = 560;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 620;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = HudTheme.Ground;
        FontFamily = HudTheme.Body;
        FontSize = 14;

        var cancel = InventoryWindow.Button(no, () => Close(false), null);
        var accept = InventoryWindow.Button(yes, () => Close(true), null, "login-danger");
        var heading = new TextBlock { Text = what, FontWeight = FontWeight.SemiBold, FontSize = 16, TextWrapping = TextWrapping.Wrap };
        var small = new TextBlock { Text = note, IsVisible = note.Length > 0, Foreground = HudTheme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { accept, cancel } };
        var box = new Border { Child = new ScrollViewer { Content = about, MaxHeight = 400 }, BorderBrush = HudTheme.BrassLine, BorderThickness = new Thickness(1), Background = HudTheme.Dock, Margin = new Thickness(0, 10, 0, 0) };
        Content = new StackPanel { Margin = new Thickness(16), Children = { heading, box, small, buttons } };

        // Enter on a window that just opened must not throw anything away.
        Opened += (_, _) => cancel.Focus();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close(false);
            }
        };
    }
}
