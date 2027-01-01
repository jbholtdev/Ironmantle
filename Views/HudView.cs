using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

/// <summary>The game screen: a slim header, the docks, and the compass, vitals and command line.</summary>
public sealed partial class HudView : Grid, ILinkClicks
{
    private static readonly string[] Shelves = ["Streams", "Character", "Combat", "World", "Tools", WebShelf, ScriptShelf, "Script windows"];

    private readonly MainWindowViewModel _vm;
    private readonly GameState _game;
    private readonly Dictionary<string, HudPanel> _panels = [];
    private readonly Dictionary<string, Border> _scriptHosts = [];
    private readonly Dictionary<string, StoryView> _texts = [];
    private readonly StoryView _story;
    private readonly HudDock _dock;
    private readonly Grid _surface = new() { RowDefinitions = new RowDefinitions("26,*") };
    private readonly LayoutTransformControl _zoom = new();
    private readonly MeterStack _vitals;
    private readonly Border _picker = new() { IsVisible = false, ZIndex = 60 };
    private readonly TextBlock _roomTitle;
    private readonly TextBlock _roomNumber = new() { FontSize = 14, Foreground = HudTheme.Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private LichMaps? _maps;
    private readonly Button _panelsButton;
    private readonly DockButton _leftDock;
    private readonly DockButton _rightDock;
    private Paperdoll? _doll;
    private EffectList? _effects;

    public HudView(MainWindowViewModel vm)
    {
        _vm = vm;
        _game = vm.Game;
        Background = HudTheme.Ground;
        _zoom.Child = _surface;
        Children.Add(_zoom);

        CommandBox = BuildCommandBox();
        _story = Text("story", vm.FeedLines, null);
        _vitals = new MeterStack(_game, HudTopic.Vitals, sideBySide: true, 28, 0, MeterStack.Vitals);
        DefinePanels();

        _roomTitle = new TextBlock
        {
            FontFamily = HudTheme.Caps,
            FontWeight = FontWeight.Bold,
            FontSize = 17,
            Foreground = ViewModelColors.Room,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        _panelsButton = HudTheme.FlatButton("Panels", TogglePicker, "hud-plate");
        _leftDock = new DockButton(true, () => _dock!.ToggleSide(true));
        _rightDock = new DockButton(false, () => _dock!.ToggleSide(false));
        _dock = new HudDock(_panels, vm.Hud.Layout, BuildFooter(), OnLayoutChanged) 
        {
            WindowMoved = vm.QueueHudSave,
            NewPanels = () => vm.Hud.NewPanels,
            HelpAsked = panel => vm.ShowHelpCommand.Execute(HelpLibrary.ForPanel(panel.Id, panel.Shelf))
        };
        Grid.SetRow(_dock, 1);
        _surface.Children.Add(BuildHeader());
        _surface.Children.Add(_dock);

        _picker.HorizontalAlignment = HorizontalAlignment.Right;
        _picker.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetRow(_picker, 1);
        _surface.Children.Add(_picker);
        _surface.SizeChanged += (_, _) =>
        {
            if (!_picker.IsVisible) return;
            if ((_picker.Width > 760) != (PickerWidth > 760)) FillPicker();
            else _picker.Width = PickerWidth;
        };
        ApplyUiScale();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.UiScale)) ApplyUiScale();
        };

        InitializeForms();
        AddHandler(PointerPressedEvent, OnAnyPress, RoutingStrategies.Tunnel);
        vm.IsPanelOpen = _dock.IsOpen;
        vm.IsPanelShowing = _dock.IsShowing;
        vm.HudLoaded += OnHudLoaded;
        GameFonts.Changed += ApplyTextSize;
        vm.RoomNumbers = RoomNumber;
        WatchScriptPanels();
        WatchLichWindows();
        AttachedToVisualTree += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is Window window)
            {
                window.Activated += (_, _) =>
                {
                    StoryLinks.Check();
                    StoryHistory.Check();
                };
            }
        };
        vm.FigureFound += () => SetFigure(_vm.Hud.Figure);
        vm.PanelRequested += id =>
        {
            if (!_dock.IsShowing(id))
            {
                _dock.Open(id);
            }
        };
        vm.ScrollRequested += where =>
        {
            switch (where)
            {
                case "lineup":
                    _story.LineBy(-1);
                    break;
                case "linedown":
                    _story.LineBy(1);
                    break;
                default:
                    _story.ToEnd(top: where == "buffertop");
                    break;
            }
        };
        vm.ScriptWindowChanged += OnScriptWindow;
        vm.ScriptWindowClosed += OnScriptWindowClosed;
        _game.Changed += OnGameChanged;
        OnLayoutChanged();
        OnGameChanged(HudTopic.All);
    }

    public TextBox CommandBox { get; }

    public HudDock Dock => _dock;

    // Measure and hit-test in the same coordinates. Avalonia still handles each monitor's DPI.
    private void ApplyUiScale()
    {
        var factor = _vm.UiScale / 100d;
        _zoom.LayoutTransform = new ScaleTransform(factor, factor);
        _dock.ScaleWindows(factor);
    }

    /// <summary>Handles keys that belong to the HUD itself.</summary>
    public bool TryKey(Key key)
    {
        switch (key)
        {
            case Key.Escape when _picker.IsVisible:
                TogglePicker();
                return true;
            case Key.Escape when CloseTopForm():
                return true;
            case Key.PageUp:
                _story.PageBy(-1);
                return true;
            case Key.PageDown:
                _story.PageBy(1);
                return true;
            default:
                return false;
        }
    }

    // ---- panels ---------------------------------------------------------------------------

    private void DefinePanels()
    {
        void Add(string id, string title, string shelf, string about, PanelShape shape, Func<Control> build, Func<Control, IEnumerable<Control>>? menu = null, Func<Control>? tools = null) =>
            _panels[id] = new HudPanel(id, title, shelf, about, shape, build) { Menu = menu, HeaderTools = tools };

        void AddText(string id, string title, string shelf, string about, Func<Control> build) =>
            _panels[id] = new HudPanel(id, title, shelf, about, PanelShape.Grow, build) { SmallOptions = () => TextOptions(id) };

        void Stream(string id, string title, string shelf, string about, string empty)
        {
            AddText(id, title, shelf, about, () => Text(id, _vm.StreamLines(id), empty));
            CountUnread(id, _vm.StreamLines(id));
        }

        AddText("story", "Story", "Streams", "Main game text", () => _story);
        const string unified = MainWindowViewModel.UnifiedPanel;
        _panels[unified] = new HudPanel(unified, "Unified Story", "Streams", "The stories of all your characters on this PC as one", PanelShape.Grow, () => Text(unified, _vm.StreamLines(unified), "What happens to your characters shows here."))
        {
            Menu = UnifiedOptions,
            BesideStory = true,
            SmallOptions = () => TextOptions(unified)
        };
        CountUnread(unified, _vm.StreamLines(unified));
        Stream("thoughts", "Thoughts", "Streams", "The thought net", "No thoughts yet.");
        Stream("speech", "Speech", "Streams", "Speech and whispers near you", "Nobody has spoken yet.");
        Stream("arrivals", "Arrivals", "Streams", "Players logging on and off", "No arrivals yet.");
        Stream("deaths", "Deaths", "Streams", "Death announcements", "No deaths yet.");
        Stream("announce", "Announcements", "Streams", "Gamewide announcements", "No announcements.");
        Stream("familiar", "Familiar", "Streams", "What your familiar sees", "No familiar is out.");
        Stream("ambient", "Atmospherics", "Streams", "Ambient messaging", "Nothing yet.");

        Add("vitals", "Vitals", "Character", "Health, mana, stamina and spirit", PanelShape.Whole, () => new MeterStack(_game, HudTopic.Vitals, false, 23, 52, MeterStack.Vitals));
        Add("mind", "Mind", "Character", "How full your head is", PanelShape.Slim, () => Bar(HudTopic.Mind, new MeterRow("Mind", MeterStyle.Mind, game => game.Mind)));
        Add("stance", "Stance", "Character", "Current stance", PanelShape.Slim, () => Bar(HudTopic.Stance, new MeterRow("Stance", MeterStyle.Stance, game => game.Stance)));
        Add("enc", "Encumbrance", "Character", "Current load", PanelShape.Slim, () => Bar(HudTopic.Encumbrance, new MeterRow("Enc", MeterStyle.Encumbrance, game => game.Encumbrance)));
        Add("chips", "State", "Character", "Posture and active conditions", PanelShape.Whole, () => new StateStrip(_game));
        Add("hands", "Hands", "Character", "What you hold and your prepared spell", PanelShape.Whole, () => new HandsList(_game, () => _vm.Hud, Press, _vm.QueueHudSave));
        Add("body", "Injuries", "Character", "Wounds and scars", PanelShape.Whole, () => _doll = new Paperdoll(_game, Send) { Female = _vm.Hud.Figure == "female" });
        Add("effects", "Effects", "Character", "Buffs and debuffs together", PanelShape.Fit, () => Scroll(_effects = new EffectList(_game, "No active effects")), tools: EffectCounts);
        Add("spells", "Active spells", "Character", "Spells only", PanelShape.Fit, () => Scroll(new EffectList(_game, "No active spells", GameState.SpellGroup)));
        Add("buffs", "Buffs", "Character", "Beneficial effects only", PanelShape.Fit, () => Scroll(new EffectList(_game, "No buffs", GameState.BuffGroup)));
        Add("debuffs", "Debuffs", "Character", "Harmful effects only", PanelShape.Fit, () => Scroll(new EffectList(_game, "No debuffs", GameState.DebuffGroup)));
        Add("cool", "Cooldowns", "Character", "Ability cooldowns", PanelShape.Fit, () => Scroll(new EffectList(_game, "No cooldowns", GameState.CooldownGroup)));
        Add("xp", "Exp", "Character", "Level and training points", PanelShape.Fit, () => Scroll(new ExperienceCard(_game, _vm.OpenGoals, () => _vm.Hud.AscensionRate, _vm.ExperienceRate)));
        Stream("inventory", "Worn items", "Character", "What you are wearing", "No inventory sent yet.");
        Stream("spellbook", "Spells", "Character", "Spells you know", "No spells sent yet.");

        Add("group", "Group", "Combat", "Your other characters on this PC, and the rest of your group", PanelShape.Fit, () => Scroll(GroupList()), GroupOptions, AssistSwitch);
        Add("board", "Room", "Combat", "People, hazards and creatures here; click one to target it", PanelShape.Grow, () => Scroll(new RoomList(_vm, (foe, click) => ShowMenu(foe.Id, foe.Name.Split(' ')[^1], foe.Name, click))), RoomOptions);
        _panels["battle"] = new HudPanel("battle", "Battlefield", "Combat", "The fight drawn out; click a creature to target it", PanelShape.Grow, BuildBattle) { Menu = BattleOptions, TopHeight = 340 };
        Add(MainWindowViewModel.FirstBar, "Action buttons", "Combat", "Buttons and keys you set yourself", PanelShape.Whole, () => BuildActions(MainWindowViewModel.FirstBar, hud => hud.Bar));
        _panels[MainWindowViewModel.SecondBar] = new HudPanel(MainWindowViewModel.SecondBar, "Action buttons 2", "Combat", "A second bar, under the story at first", PanelShape.Whole, () => BuildActions(MainWindowViewModel.SecondBar, hud => hud.SecondBar)) { UnderStory = true };

        Add("room", "Room text", "World", "Room description and exits", PanelShape.Grow, BuildRoom);
        Add("map", "Map", "World", "The map around you; double-click a room to walk there with Lich", PanelShape.Grow, BuildMap, from => MapOptions(_map!, from));
        Add("bounty", "Quests", "World", "Bounty, society task and quests, with progress", PanelShape.Fit, () => Scroll(new QuestCard(_vm, Send)));
        CountUnread("bounty", _vm.StreamLines("bounty"));
        Add("shop", "Shop", "World", "Run your player shop: stock, prices, silver, sign and partners", PanelShape.Grow, () => Scroll(new ShopCard(_vm, ShowShopPrices)));
        _panels["shop-prices"] = new HudPanel("shop-prices", "Shop prices", "World", "The things you picked to sell: how many, for how much and where", PanelShape.Grow, () => Scroll(new ShopCard(_vm))) { PopUpSize = new Size(480, 420) };
        AddText("loot", "Loot", "World", "Loot messages, with a search", BuildLoot);
        CountUnread("loot", _vm.StreamLines("loot"));
        AddText("container", "Container", "World", "Contents of your stow container", () => Text("container", _game.ContainerLines, "No container open."));

        Add("running", "Running scripts", "Tools", "Scripts running now, with Restart and Kill", PanelShape.Grow, () => new RunningScriptList(_vm),
            _ => [Tick("Show hidden scripts", _vm.ShowHiddenScripts, on => _vm.ShowHiddenScripts = on, "Scripts that hide themselves from Lich's own list")]);
        Add("notes", "Notes", "Tools", "Your notes for this character", PanelShape.Grow, BuildNotes);
        AddText("log", "Session log", "Tools", "Connection and app messages", () => Text("log", _vm.StatusLines, "Nothing yet."));
        CountUnread("log", _vm.StatusLines);
        ReadWebPanels();
    }

    private MeterStack Bar(HudTopic topic, MeterRow row) => new(_game, topic, false, 23, 58, row);

    private static ScrollViewer Scroll(Control content) => new()
    {
        Content = content,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };

    /// <summary>How much bigger or smaller this character has all game text than the fonts in Game settings.</summary>
    private double TextSteps => _vm.Hud.StorySize - HudSettings.UsualTextSize;

    private StoryView Text(string id, ObservableCollection<FeedLineViewModel> lines, string? empty) =>
        _texts[id] = new StoryView(lines, this, id is "story" or MainWindowViewModel.UnifiedPanel ? GameFonts.Story : GameFonts.Tabs, TextSteps, empty) { HasArrow = _vm.Hud.NewestArrows.Contains(id) };

    private Control BuildLoot()
    {
        const string none = "Nothing yet.";
        var search = new LineSearch(_vm.StreamLines("loot"));
        var text = Text("loot", search.Found, none);
        var box = new TextBox { Watermark = "Find loot", Classes = { "form-field" }, Margin = new Thickness(4, 3) };
        Avalonia.Automation.AutomationProperties.SetName(box, "Find loot");
        ToolTip.SetTip(box, "Shows only the lines with every word you type. Esc clears it.");
        box.TextChanged += (_, _) =>
        {
            text.EmptyText = string.IsNullOrWhiteSpace(box.Text) ? none : "No lines match.";
            search.Find(box.Text);
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !string.IsNullOrEmpty(box.Text))
            {
                box.Clear();
                e.Handled = true;
            }
        };
        DockPanel.SetDock(box, Avalonia.Controls.Dock.Top);
        return new DockPanel { Children = { box, text } };
    }

    private IEnumerable<Control> UnifiedOptions(Control from)
    {
        foreach (var name in _vm.GroupMembers.Select(member => member.Name).Append(_vm.CharacterName).Where(name => name.Length > 0).Order(StringComparer.OrdinalIgnoreCase))
        {
            yield return Tick(name, _vm.IsInUnified(name), on => _vm.SetInUnified(name, on));
        }

        yield return new Separator();
        yield return Tick("Room descriptions", !_vm.Hud.UnifiedHidesRooms, _vm.SetUnifiedRooms, "Each room once, for whoever walks in first");
    }

    private IEnumerable<Control> TextOptions(string id)
    {
        yield return Tick(
            "Jump to Newest",
            _vm.Hud.NewestArrows.Contains(id),
            on =>
            {
                _ = on ? _vm.Hud.NewestArrows.Add(id) : _vm.Hud.NewestArrows.Remove(id);
                ApplyArrows();
                _vm.QueueHudSave();
            },
            "An arrow that shows while you are scrolled up. Click it to go to the newest line.");

        if (HudSettings.CanTimestamp(id))
        {
            yield return Tick("Timestamps", _vm.Hud.TimestampedPanels.Contains(id), on =>
            {
                _ = on ? _vm.Hud.TimestampedPanels.Add(id) : _vm.Hud.TimestampedPanels.Remove(id);
                _vm.QueueHudSave();
            }, "Show the local time on new messages in this panel.");
        }
    }

    private void ApplyArrows()
    {
        foreach (var (id, text) in _texts)
        {
            text.HasArrow = _vm.Hud.NewestArrows.Contains(id);
        }
    }

    private void CountUnread(string id, ObservableCollection<FeedLineViewModel> lines) =>
        lines.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add)
            {
                _dock?.AddUnread(id);
            }
        };

    internal IEnumerable<HudPanel> Panels => _panels.Values;

    private void Send(string command) => _ = _vm.SendFromHudAsync(command);

    /// <summary>For commands people write themselves, which may be an alias.</summary>
    private void SendOwn(string command) => _ = _vm.SubmitAsync(command);

    /// <summary>For what players write themselves, which can be several commands.</summary>
    private void Press(string commands) => _ = _vm.PressAsync(commands);

    private Control BuildActions(string id, Func<HudSettings, HotBar> bar)
    {
        // Rebuilt in place when a button changes or another character's load.
        var host = new Border();
        (bool, int, int) look = default;
        void Build()
        {
            var now = bar(_vm.Hud);
            look = (now.Squares, now.Count, now.Side);
            host.Child = new ActionPad(_vm, now);
            // The dock gave the panel its height, so it has to be told that another may be needed.
            foreach (var above in host.GetVisualAncestors().OfType<Layoutable>())
            {
                above.InvalidateMeasure();
            }
        }

        _vm.HudLoaded += Build;
        _vm.ButtonsChanged += () =>
        {
            // A height dragged for the old look does not suit the new one.
            var now = bar(_vm.Hud);
            if (look != (now.Squares, now.Count, now.Side) && _vm.Hud.Layout.Zones.SelectMany(zone => zone).FirstOrDefault(group => group.Tabs.Contains(id)) is { Tabs.Count: 1 } group)
            {
                group.Height = null;
            }

            Build();
        };
        Build();
        return host;
    }

    private Control BuildNotes()
    {
        var box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Text = _vm.Hud.Notes, Watermark = "Notes for this character", Classes = { "hud-notes" } };
        box.TextChanged += (_, _) =>
        {
            if (box.Text != _vm.Hud.Notes)
            {
                _vm.Hud.Notes = box.Text ?? string.Empty;
                _vm.QueueHudSave();
            }
        };
        _vm.HudLoaded += () => box.Text = _vm.Hud.Notes;
        return box;
    }

    private Action? _fillRoomText;

    private Control BuildRoom()
    {
        var stack = new StackPanel { Margin = new Thickness(6, 2), Spacing = 3 };
        void Fill()
        {
            stack.Children.Clear();
            if (_game.RoomTitle.Length > 0)
            {
                var name = _vm.Highlighter.Apply(new FeedLineViewModel(string.Empty, [new FeedTextSegmentViewModel(RoomName(), ViewModelColors.Room) { Strong = true }], ViewModelColors.Room), quiet: true);
                stack.Children.Add(new StoryLine(new FeedLineViewModel(string.Empty, [.. name.Segments, new FeedTextSegmentViewModel("  " + RoomNumber(), HudTheme.Dim)], ViewModelColors.Room), GameFonts.Room.Family, GameFonts.Room.SizeWith(TextSteps + 1), this));
            }

            foreach (var part in new[] { "desc", "objs", "players", "exits" })
            {
                if (_game.RoomParts.TryGetValue(part, out var line) && line.Segments.Any(segment => !string.IsNullOrWhiteSpace(segment.Text)))
                {
                    stack.Children.Add(new StoryLine(_vm.Highlighter.Apply(line, quiet: true), GameFonts.Room.Family, GameFonts.Room.SizeWith(TextSteps), this));
                }
            }
        }

        _game.Changed += topics =>
        {
            if (topics.HasFlag(HudTopic.Room))
            {
                Fill();
            }
        };
        _vm.Highlighter.Changed += Fill;
        StoryLinks.Changed += Fill;
        _fillRoomText = Fill;
        Fill();
        return Scroll(stack);
    }

    private Control EffectCounts()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        ToggleButton Count(string mark, string tip, EffectKind kind, string style)
        {
            var button = new ToggleButton { Focusable = false, IsChecked = _effects?.Only == kind, Classes = { "hud-count", style } };
            ToolTip.SetTip(button, tip);
            TextBlock? number = null;
            if (kind == EffectKind.Cooldown)
            {
                number = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
                button.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { new StopwatchIcon(), number } };
            }

            void Show()
            {
                var now = DateTime.UtcNow;
                var count = _game.CombinedWithCooldowns(now).Count(effect => EffectList.KindOf(effect) == kind && effect.Remaining(now) > 0);
                if (number is null)
                {
                    button.Content = $"{mark} {count}";
                }
                else
                {
                    number.Text = count.ToString();
                }
            }

            void OnChanged(HudTopic topics)
            {
                if (topics.HasFlag(HudTopic.Effects))
                {
                    Show();
                }
            }

            var timer = new Avalonia.Threading.DispatcherTimer(TimeSpan.FromSeconds(1), Avalonia.Threading.DispatcherPriority.Background, (_, _) => Show());
            button.AttachedToVisualTree += (_, _) =>
            {
                Show();
                _game.Changed += OnChanged;
                timer.Start();
            };
            button.DetachedFromVisualTree += (_, _) =>
            {
                _game.Changed -= OnChanged;
                timer.Stop();
            };
            button.Click += (_, _) =>
            {
                _effects!.Only = button.IsChecked == true ? kind : null;
                foreach (var other in row.Children.OfType<ToggleButton>().Where(other => other != button))
                {
                    other.IsChecked = false;
                }
            };
            return button;
        }

        row.Children.Add(Count("▲", "Show buffs only", EffectKind.Good, "good"));
        row.Children.Add(Count("▼", "Show debuffs only", EffectKind.Bad, "bad"));
        row.Children.Add(Count(string.Empty, "Show cooldowns only", EffectKind.Cooldown, "wait"));
        return row;
    }

    // ---- frame ----------------------------------------------------------------------------

    private Control BuildHeader()
    {
        var crest = new Crest { Width = 16, Height = 18, Margin = new Thickness(6, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { FontFamily = HudTheme.Caps, FontWeight = FontWeight.ExtraBold, FontSize = 18, Foreground = HudTheme.Gold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        name.Bind(TextBlock.TextProperty, new Binding(nameof(MainWindowViewModel.CharacterName)) { Source = _vm });

        var menu = HudTheme.FlatButton("Menu", () => { }, "hud-flat");
        menu.Flyout = BuildMenu(menu);
        Button lich = null!;
        lich = HudTheme.FlatButton("Lich", () =>
        {
            FlyoutBase.SetAttachedFlyout(lich, BuildLichMenu(lich));
            FlyoutBase.ShowAttachedFlyout(lich);
        }, "hud-flat");
        lich.Bind(IsVisibleProperty, new Binding(nameof(MainWindowViewModel.IsThroughLich)) { Source = _vm });

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,0*,Auto,Auto,Auto,Auto,Auto,Auto") };
        // On a narrow screen keep Menu and Panels accessible even during an update.
        row.SizeChanged += (_, _) => name.MaxWidth = Math.Max(80, row.Bounds.Width - 410);
        var room = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 0) };
        DockPanel.SetDock(_roomNumber, Avalonia.Controls.Dock.Right);
        room.Children.Add(_roomNumber);
        room.Children.Add(_roomTitle);
        Control[] cells = [crest, name, room, _bars, BuildUpdateButton(), _panelsButton, _leftDock.Button, _rightDock.Button, lich, menu];
        for (var i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            row.Children.Add(cells[i]);
        }

        return new Border { Child = row, Background = HudTheme.Down("#20252C", "#13171C"), BorderBrush = HudTheme.BrassLine, BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    private MenuFlyout BuildMenu(Control from)
    {
        MenuItem Item(string header, System.Windows.Input.ICommand command) => new() { Header = header, Command = command };
        var exit = new MenuItem { Header = "Exit" };
        exit.Click += (_, _) => (TopLevel.GetTopLevel(this) as Window)?.Close();
        var updates = new MenuItem { Header = "Check for updates..." };
        updates.Click += (_, _) => AskForUpdates(_updateButton.IsVisible ? _updateButton : from);
        var reset = new MenuItem { Header = "Reset UI" };
        reset.Items.Add(Note("Replace this character's panel layout"));
        reset.Items.Add(HudView.Item("Left dock", () => UsePreset("leftdock")));
        reset.Items.Add(HudView.Item("Two docks", () => UsePreset("twodocks")));
        reset.Items.Add(HudView.Item("Right dock", () => UsePreset("rightdock")));
        return new MenuFlyout
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
            Items =
            {
                Item("Sign in...", _vm.ShowLoginCommand),
                Item("Refresh room", _vm.RefreshSessionCommand),
                Item("Inventory...", _vm.OpenInventoryCommand),
                ReportMenu(),
                HudView.Item("Search Logs...", ShowLogSearch),
                new Separator(),
                Item("Scripts...", _vm.OpenProfileScriptsCommand),
                Item("Key bindings...", _vm.OpenProfileKeyBindingsCommand),
                Item("Aliases...", _vm.OpenProfileAliasesCommand),
                Item("Variables...", _vm.OpenProfileVariablesCommand),
                Item("Game menu...", _vm.OpenGameMenuCommand),
                reset,
                new Separator(),
                new MenuItem { Header = "Import", Items = { Item("Wrayth...", _vm.OpenWraythImportCommand) } },
                new Separator(),
                Item("Help...", _vm.ShowHelpCommand),
                updates,
                exit
            }
        };
    }

    private GroupBanner GroupList()
    {
        var list = new GroupBanner(_vm);
        list.MenuRequested += ShowMemberMenu;
        return list;
    }

    /// <summary>You or not, then who else: everyone, your in-game group, or a group saved with !im.</summary>
    private IEnumerable<Control> GroupOptions(Control from)
    {
        MenuItem Show(string title, string filter, string tip)
        {
            var item = Tick(title, _vm.Hud.GroupFilter.Equals(filter, StringComparison.OrdinalIgnoreCase), _ => _vm.SetGroupFilter(filter), tip);
            item.ToggleType = MenuItemToggleType.Radio;
            return item;
        }

        var layout = new MenuItem { Header = "Group layout" };
        foreach (var (mode, name, tip) in new[]
        {
            (GroupLayout.Party, "Expanded Group - Narrow", "Smaller portraits with paired vital bars"),
            (GroupLayout.Portraits, "Expanded Group - Wide", "Large portraits with stacked vital bars"),
            (GroupLayout.Compact, "Compressed Group", "Two lines per character")
        })
        {
            var option = Tick(name, _vm.Hud.GroupLayout == mode, _ => _vm.SetGroupLayout(mode), tip);
            option.ToggleType = MenuItemToggleType.Radio;
            layout.Items.Add(option);
        }
        yield return layout;
        yield return Tick("Show me in group", _vm.Hud.ShowMe, _vm.SetShowMe, "Puts this window's own character at the top of the list");
        yield return Tick("Show bounties", !_vm.Hud.HideBounties, on => _vm.SetHideBounties(!on), "A circled B that fills up in blue, and is green when the bounty is done");
        yield return new Separator();
        yield return Show("Show everyone", string.Empty, "All your characters on this PC, and the rest of your group");
        yield return Show("Show my group", MainWindowViewModel.MyGroup, "Only those in your group in the game");
        foreach (var name in _vm.SavedGroupNames())
        {
            yield return Show("Show @" + name, name, "A group saved with !im group join");
        }

        yield return new Separator();
        foreach (var option in TargetingOptions()) yield return option;
        yield return new Separator();
        yield return Item(_vm.Assist.On ? "Group Assist (on)..." : "Group Assist (off)...", () => ShowAssist(from));
    }

    private Control BuildFooter()
    {
        var command = new Panel { Height = 34, Background = HudTheme.Solid("#0B0E13") };
        command.Children.Add(new TimerStrip(_game));
        command.Children.Add(CommandBox);

        var lines = new StackPanel();
        lines.Children.Add(_vitals);
        lines.Children.Add(command);

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        row.Children.Add(new CompassRose(_game, Send));
        Grid.SetColumn(lines, 1);
        row.Children.Add(lines);
        return new Border { Child = row, Background = HudTheme.Dock, BorderBrush = HudTheme.BrassLine, BorderThickness = new Thickness(0, 1, 0, 0) };
    }

    private TextBox BuildCommandBox()
    {
        var box = new TextBox { Watermark = "Enter a command", Classes = { "hud-command" }, Name = "CommandBox" };
        box.Bind(TextBox.TextProperty, new Binding(nameof(MainWindowViewModel.CommandText)) { Source = _vm, Mode = BindingMode.TwoWay });
        return box;
    }

    // ---- picker ---------------------------------------------------------------------------

    private void TogglePicker()
    {
        _picker.IsVisible = !_picker.IsVisible;
        if (_picker.IsVisible)
        {
            FillPicker();
        }
    }

    private void OnAnyPress(object? sender, PointerPressedEventArgs e)
    {
        if (_picker.IsVisible && e.Source is Visual source &&
            !_picker.IsVisualAncestorOf(source) && source != _picker &&
            !_panelsButton.IsVisualAncestorOf(source) && source != _panelsButton)
        {
            _picker.IsVisible = false;
        }
    }

    private double PickerWidth => Math.Clamp(_surface.Bounds.Width - 12, 420, 900);

    private void FillPicker()
    {
        var options = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        void Dropdown(string label, string current, params (string Text, Action Apply)[] choices)
        {
            var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var (text, apply) in choices)
            {
                var item = Tick(text, text == current, _ =>
                {
                    apply();
                    FillPicker();
                });
                item.ToggleType = MenuItemToggleType.Radio;
                flyout.Items.Add(item);
            }

            var button = HudTheme.FlatButton($"{label}  {current}  ▾", () => { }, "hud-choice");
            button.Flyout = flyout;
            button.Margin = new Thickness(0, 0, 6, 2);
            options.Children.Add(button);
        }

        options.Children.Add(LayoutButton());
        options.Children.Add(new UiScaleControl { DataContext = _vm, Margin = new Thickness(0, 0, 8, 2) });
        Dropdown("Paperdoll", _vm.Hud.Figure == "female" ? "Female" : "Male",
            ("Male", () => SetFigure("male")), ("Female", () => SetFigure("female")));
        string SizeLabel(double size) => GameFonts.Story.SizeWith(size - HudSettings.UsualTextSize).ToString("0");
        Dropdown("Text size", SizeLabel(_vm.Hud.StorySize), Enumerable.Range(11, 10)
            .Select(size => (SizeLabel(size), (Action)(() => SetTextSize(size)))).DistinctBy(option => option.Item1).ToArray());
        Dropdown("New panels", _vm.Hud.NewPanels switch { "largest" => "Largest box", "popup" => "Pop up", _ => "Usual place" },
            ("Usual place", () => SetNewPanels(string.Empty)), ("Largest box", () => SetNewPanels("largest")),
            ("Pop up", () => SetNewPanels("popup")));
        Dropdown("Script panels", _vm.Hud.PopUpPanels ? "Pop up" : "Docked",
            ("Docked", () => SetPopUp(false)), ("Pop up", () => SetPopUp(true)));
        if (OperatingSystem.IsWindows())
        {
            Dropdown("Lich windows", _vm.Hud.WrapWindows ? "In panels" : "On their own",
                ("In panels", () => SetWrap(true)), ("On their own", () => SetWrap(false)));
        }

        var width = PickerWidth;
        var columnCount = width > 760 ? 3 : 2;
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", Enumerable.Repeat("*", columnCount))), ColumnSpacing = 16 };
        var stacks = Enumerable.Range(0, columnCount).Select(_ => new StackPanel()).ToArray();
        for (var i = 0; i < stacks.Length; i++)
        {
            Grid.SetColumn(stacks[i], i);
            columns.Children.Add(stacks[i]);
        }

        foreach (var shelf in Shelves)
        {
            var items = _panels.Values.Where(panel => panel.Shelf == shelf).ToList();
            var loose = shelf == ScriptShelf && _vm.Hud.WrapWindows ? _vm.Hud.LooseWindows.Order().ToList() : [];
            if (items.Count + loose.Count == 0 && shelf != WebShelf)
            {
                continue;
            }

            // Put each shelf under the shortest column so far.
            var stack = stacks.MinBy(candidate => candidate.Children.Count)!;
            stack.Children.Add(new TextBlock { Text = shelf, Classes = { "caps-heading" }, Margin = new Thickness(0, 6, 0, 2) });
            if (shelf == WebShelf)
            {
                stack.Children.Add(BuildWebShelf());
                continue;
            }

            foreach (var panel in items)
            {
                stack.Children.Add(PickerRow(panel));
            }

            foreach (var id in loose)
            {
                stack.Children.Add(LooseRow(id));
            }
        }

        var body = new StackPanel();
        body.Children.Add(options);
        body.Children.Add(_layoutMessage);
        body.Children.Add(new Border { Height = 1, Background = HudTheme.BrassDark });
        body.Children.Add(columns);
        _picker.Width = width;
        _picker.Margin = new Thickness(0, 2, 4, 8);
        _picker.Padding = new Thickness(12, 8, 12, 12);
        _picker.Background = HudTheme.Solid("#12161B");
        _picker.BorderBrush = HudTheme.Solid("#8D7440");
        _picker.BorderThickness = new Thickness(1);
        _picker.BoxShadow = BoxShadows.Parse("0 10 40 0 #C0000000");
        _picker.Child = Scroll(body);
    }

    private Control PickerRow(HudPanel panel)
    {
        var on = _dock.IsOpen(panel.Id);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), ColumnSpacing = 8 };
        var dot = new Border
        {
            Width = 9,
            Height = 9,
            BorderThickness = new Thickness(1),
            BorderBrush = HudTheme.Solid("#C2A05A"),
            Background = on ? HudTheme.Solid("#E0B04C") : HudTheme.Clear,
            RenderTransform = new RotateTransform(45),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 0, 0, 0)
        };
        var title = new TextBlock { Text = panel.Title, FontWeight = FontWeight.SemiBold, Foreground = on ? HudTheme.White : HudTheme.Muted };
        var about = new TextBlock { Text = panel.About, FontSize = 13, Foreground = HudTheme.Dim, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(title, 1);
        Grid.SetColumn(about, 2);
        row.Children.AddRange([dot, title, about]);
        var button = new Button { Content = row, Focusable = false, Classes = { "hud-row" } };
        if (panel.Id == "story")
        {
            about.Text = _dock.Layout.Center.Any(group => group.Tabs.Contains("story")) ? "Show in center" : "Return to center";
            button.Click += (_, _) =>
            {
                _picker.IsVisible = false;
                _dock.ReturnStory();
            };
            return button;
        }

        button.Click += (_, _) =>
        {
            _dock.Toggle(panel.Id);
            FillPicker();
        };
        return button;
    }

    private void SetFigure(string figure)
    {
        _vm.Hud.Figure = figure;
        if (_doll is not null)
        {
            _doll.Female = figure == "female";
        }

        _vm.QueueHudSave();
    }

    private void SetNewPanels(string place)
    {
        _vm.Hud.NewPanels = place;
        _vm.QueueHudSave();
    }

    private void SetTextSize(double size)
    {
        _vm.Hud.StorySize = Math.Clamp(size, 11, 20);
        ApplyTextSize();
        _vm.QueueHudSave();
    }

    private void ApplyTextSize()
    {
        foreach (var text in _texts.Values)
        {
            text.SetSteps(TextSteps);
        }

        _fillRoomText?.Invoke();
    }

    private void UsePreset(string name) => ApplyLayout(DockLayout.Preset(name), null);

    // ---- events ---------------------------------------------------------------------------

    private void OnLayoutChanged()
    {
        _leftDock.Show(!_dock.Layout.HideLeft);
        _rightDock.Show(!_dock.Layout.HideRight);
        if (!_placingPanels)
        {
            CloseLichWindows();
        }

        // The vitals row steps aside when the Vitals panel is showing the same bars.
        _vitals.IsVisible = !_dock.IsOpen("vitals");
        _vm.UnifiedMoved();
        _vm.QueueHudSave();
    }

    private void OnHudLoaded()
    {
        ReadWebPanels();
        SetFigure(_vm.Hud.Figure);
        ApplyTextSize();
        ApplyArrows();
        foreach (var id in _scriptHosts.Keys)
        {
            _panels.Remove(id);
        }

        _scriptHosts.Clear();
        ApplyLayout(_vm.Hud.Layout, _vm.Hud.LayoutName);
    }

    private void OnGameChanged(HudTopic topics)
    {
        if (topics.HasFlag(HudTopic.Room))
        {
            ShowRoom();
        }
    }

    private void ShowRoom()
    {
        _roomTitle.Text = RoomName();
        _roomNumber.Text = RoomNumber();
        ToolTip.SetTip(_roomNumber, _game.RoomId.Length > 0 ? "Lich's room number, and the game's own with a u in front" : null);
        if (_game.RoomId.Length > 0 && _maps is not { IsCurrent: true })
        {
            _ = LearnRoomNumbersAsync();
        }
    }

    private async Task LearnRoomNumbersAsync()
    {
        try
        {
            if (await LichMapStore.LoadAsync() is { } maps && maps != _maps)
            {
                _maps = maps;
                _game.Touch(HudTopic.Room);
                _game.Publish();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // The game's own number still shows.
        }
    }

    // A game flag puts the number at the end of the name as well.
    private string RoomName() =>
        _game.RoomId.Length > 0 && _game.RoomTitle.EndsWith(" - " + _game.RoomId, StringComparison.Ordinal) ? _game.RoomTitle[..^(_game.RoomId.Length + 3)] : _game.RoomTitle;

    /// <summary>"228 (u7120)", or just "(u7120)" for a room Lich does not know.</summary>
    private string RoomNumber() =>
        _game.RoomId.Length == 0 ? string.Empty
        : _maps is not null && long.TryParse(_game.RoomId, out var id) && _maps.LichIds.TryGetValue(id, out var lich) ? $"{lich} (u{_game.RoomId})"
        : $"(u{_game.RoomId})";

    /// <summary>In a window of its own, unless you keep it in a dock.</summary>
    private void ShowShopPrices()
    {
        if (_dock.IsOpen("shop-prices"))
        {
            _dock.Open("shop-prices");
        }
        else
        {
            _dock.PopUp("shop-prices");
        }
    }

    private void OnScriptWindow(string dialog, string title, Control content, bool bringUp)
    {
        var id = "window:" + dialog;
        if (_scriptHosts.TryGetValue(id, out var host))
        {
            host.Child = content;
            if (_panels[id].Title != title)
            {
                _panels[id].Title = title;
                _dock.Rebuild();
            }

            return;
        }

        _scriptHosts[id] = host = new Border { Child = content };
        _panels[id] = new HudPanel(id, title, "Script windows", "Opened by a Lich script", PanelShape.Fit, () => host);
        if (bringUp)
        {
            _dock.Open(id);
        }
    }

    private void OnScriptWindowClosed(string dialog)
    {
        // The layout keeps its place, so the window comes back where you left it.
        var id = "window:" + dialog;
        if (_scriptHosts.Remove(id))
        {
            _panels.Remove(id);
            _dock.Rebuild();
            OnLayoutChanged();
        }
    }
}

internal static class ViewModelColors
{
    public static readonly IBrush Room = HudTheme.Solid("#FF7AA6");
}

/// <summary>The Ironmantle shield.</summary>
public sealed class Crest : Control
{
    private static readonly Geometry Shield = Geometry.Parse("M1 2 L8 0.5 L15 2 L14 11 L8 17 L2 11 Z");
    private static readonly Geometry Sword = Geometry.Parse("M8 3 L8 14 M4.5 6.5 L11.5 6.5");

    public override void Render(DrawingContext context)
    {
        var scale = Math.Min(Bounds.Width / 16, Bounds.Height / 18);
        using var _ = context.PushTransform(Matrix.CreateScale(scale, scale));
        context.DrawGeometry(HudTheme.Down("#268A7E", "#124A44"), new Pen(HudTheme.Brass, 1.2), Shield);
        context.DrawGeometry(null, new Pen(HudTheme.Gold, 1.3), Sword);
    }
}
