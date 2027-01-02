using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Models;

namespace Ironmantle.Controls;

public enum PanelShape
{
    /// <summary>A one-line bar with no frame at all.</summary>
    Slim,

    /// <summary>As tall as its contents.</summary>
    Fit,

    /// <summary>As tall as its content, which cannot scroll, so in a crowded dock it is squeezed last.</summary>
    Whole,

    /// <summary>Takes whatever height is left.</summary>
    Grow
}

public sealed class HudPanel(string id, string title, string shelf, string about, PanelShape shape, Func<Control> build)
{
    private Control? _content;

    public string Id { get; } = id;

    public string Title { get; set; } = title;

    public string Shelf { get; } = shelf;

    public string About { get; set; } = about;

    public PanelShape Shape { get; } = shape;

    /// <summary>Built once and moved around the docks from then on.</summary>
    public Control Content => _content ??= build();

    /// <summary>Things to read at the right of the tab strip, such as counts, or a single action. Options go in the menu.</summary>
    public Func<Control>? HeaderTools { get; init; }

    /// <summary>
    /// The panel's options, behind the menu button at the right of the tab strip. Asked for each time it opens, with the
    /// button, so a box that an option opens has something to hang from.
    /// </summary>
    public Func<Control, IEnumerable<Control>>? Menu { get; init; }

    /// <summary>Options too small for a button: they are only there when you right-click the panel's tab or grip.</summary>
    public Func<IEnumerable<Control>>? SmallOptions { get; init; }

    /// <summary>A panel with something in its strip shows it even when there is no other tab.</summary>
    public bool NeedsStrip => Id == "story" || HeaderTools is not null || Menu is not null;

    /// <summary>First opens across the top of the middle at this height, instead of in a side dock.</summary>
    public double? TopHeight { get; init; }

    /// <summary>First opens at the bottom of the middle, under the story.</summary>
    public bool UnderStory { get; init; }

    /// <summary>It opens as a tab next to the story.</summary>
    public bool BesideStory { get; init; }

    /// <summary>How big it is when it pops up over the game. No height means as high as its contents.</summary>
    public Size? PopUpSize { get; init; }

    /// <summary>The player closed it, in the dock or by its own window.</summary>
    public Action? Closed { get; init; }

    /// <summary>Lines that arrived while the panel was behind another tab.</summary>
    public int Unread { get; set; }
}

/// <summary>
/// Left dock, centre and right dock. Each holds a stack of panel groups; drag a tab or a brass grip to
/// move a panel, drop it on another group to tab them together, or outside the window to float it.
/// Drop on a panel's left or right edge to sit beside it if the dock has room.
/// </summary>
public sealed class HudDock : Grid
{
    private const double Splitter = 5;
    private const double LeastWidth = 110;

    /// <summary>Room for the tabs and a few lines of text.</summary>
    private const double LeastDropped = 80;

    private readonly Dictionary<string, HudPanel> _panels;
    private readonly Control _footer;
    private readonly Action _changed;
    private readonly Panel _parked = new() { IsVisible = false };
    private readonly Canvas _overlay = new() { IsHitTestVisible = false, ZIndex = 50 };
    private readonly Rectangle _dropMark = new()
    {
        Fill = HudTheme.Solid("#2EFFD24A"),
        Stroke = HudTheme.Solid("#FFD24A"),
        StrokeThickness = 2,
        IsVisible = false
    };

    private readonly Dictionary<string, TextBlock> _tabLabels = [];
    private readonly Dictionary<string, Window> _windows = [];
    private double _scale = 1;
    private sealed record DockColumn(DockGroup Head, Control View, List<(DockGroup Group, Control View)> Cells);
    private readonly List<(string Zone, Control View, List<List<DockColumn>> Rows)> _zones = [];
    private DockLayout _layout;

    private string? _dragging;
    private Point _dragStart;
    private bool _dragMoved;
    private Drop? _drop;
    private Control? _typing;
    private readonly SizeGuard _guard;

    public HudDock(Dictionary<string, HudPanel> panels, DockLayout layout, Control footer, Action changed)
    {
        _panels = panels;
        _layout = layout;
        _footer = footer;
        _changed = changed;
        _guard = new SizeGuard(this);
        _overlay.Children.Add(_dropMark);
        Background = HudTheme.Ground;

        // The command box is in the footer. It never leaves the window, so building docks can't disturb the typing.
        RowDefinitions = new RowDefinitions("*,Auto");
        Grid.SetRow(_footer, 1);
        Children.Add(_footer);
        AddHandler(GotFocusEvent, (_, e) => _typing = e.Source as Control, handledEventsToo: true);
        AttachedToVisualTree += (_, _) => RestoreWindows();
        SizeChanged += (_, _) => FitSides();
        Rebuild();
    }

    /// <summary>Where a dragged panel would land. Side is -1 or 1 for left or right of the group at At.</summary>
    private sealed record Drop(string Zone, int At, bool Join, Rect Mark, int Side = 0, int Vertical = 0);

    public DockLayout Layout => _layout;

    /// <summary>A panel in its own window was moved or resized.</summary>
    public Action? WindowMoved { get; set; }

    internal Action<Window>? StoryWindowOpened { get; set; }

    /// <summary>Where you want panels that have no place yet: "largest", "popup", or anything else for the usual one.</summary>
    public Func<string>? NewPanels { get; set; }

    /// <summary>Opens what the guides say about a panel.</summary>
    public Action<HudPanel>? HelpAsked { get; set; }

    /// <summary>
    /// Docks built while another window was in front lose the place you were typing. Puts you back there, unless
    /// something else has the keyboard.
    /// </summary>
    public void TypeAgain()
    {
        if (TopLevel.GetTopLevel(this) is { } window && window.FocusManager?.GetFocusedElement() is null or TopLevel &&
            _typing is not null && ReferenceEquals(TopLevel.GetTopLevel(_typing), window))
        {
            _typing.Focus();
        }
    }

    public void SetLayout(DockLayout layout)
    {
        using var hold = new Held(_panels.Values);
        CloseWindows();
        _layout = layout;
        Rebuild();
        RestoreWindows();
    }

    public bool IsOpen(string id) => _layout.Contains(id) && _panels.ContainsKey(id);

    /// <summary>True if the panel's contents are actually on screen, not behind another tab.</summary>
    public bool IsShowing(string id) =>
        _layout.Floating.ContainsKey(id) ||
        (!_layout.HideLeft && Fronts(_layout.Left, id)) || Fronts(_layout.Center, id) || (!_layout.HideRight && Fronts(_layout.Right, id));

    private bool Fronts(List<DockGroup> zone, string id) =>
        zone.Any(group => !group.Shut && Visible(group).Any() && Same(Front(group), id));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);

    public void Toggle(string id)
    {
        if (_layout.Contains(id))
        {
            Close(id);
        }
        else
        {
            Open(id);
        }
    }

    public void Close(string id)
    {
        // The story is the one panel you can't play without.
        if (Same(id, "story"))
        {
            return;
        }

        _layout.Close(id);
        if (_windows.Remove(id, out var window))
        {
            window.Close();
        }

        Commit();
        _panels.GetValueOrDefault(id)?.Closed?.Invoke();
    }

    /// <summary>Shows a panel where it was last time, bringing it to the front if it is already docked somewhere.</summary>
    public void Open(string id)
    {
        if (NewPanels?.Invoke() == "popup" && !_layout.Contains(id) && !_layout.Closed.ContainsKey(id) &&
            _panels.TryGetValue(id, out var fresh) && ShowPopUp(fresh))
        {
            return;
        }

        Dock(id);
    }

    private void Dock(string id)
    {
        if (_layout.Contains(id))
        {
            foreach (var group in _layout.Zones.SelectMany(zone => zone).Where(group => group.Tabs.Contains(id)))
            {
                group.Active = id;
                group.Shut = false;
            }

            Commit();
            return;
        }

        if (_layout.Reopen(id))
        {
            Commit();
            return;
        }

        // The saved return position of a floating Story may have expired.
        if (id == "story")
        {
            _layout.Center.Insert(0, DockGroup.Of(id));
            Commit();
            return;
        }

        if (_panels.TryGetValue(id, out var wide) && wide.TopHeight is { } height)
        {
            _layout.Center.Insert(0, DockGroup.Sized(height, id));
            Commit();
            return;
        }

        if (wide?.UnderStory == true)
        {
            _layout.Center.Add(DockGroup.Of(id));
            Commit();
            return;
        }

        if (wide?.BesideStory == true && _layout.Floating.ContainsKey("story"))
        {
            _layout.Center.Add(DockGroup.Of(id));
            Commit();
            return;
        }

        if (wide?.BesideStory == true && _layout.Zones.SelectMany(zone => zone).FirstOrDefault(group => group.Tabs.Contains("story")) is { } home)
        {
            home.Tabs.Insert(home.Tabs.IndexOf("story") + 1, id);
            home.Active = id;
            home.Shut = false;
            Commit();
            return;
        }

        if (NewPanels?.Invoke() == "largest" && wide?.Shape != PanelShape.Slim && Largest() is { } roomy)
        {
            roomy.Tabs.Add(id);
            roomy.Active = id;
            Commit();
            return;
        }

        var toRight = _layout.Right.Count > 0 || _layout.Left.Count == 0;
        var target = toRight ? _layout.Right : _layout.Left;
        if (toRight)
        {
            _layout.HideRight = false;
        }
        else
        {
            _layout.HideLeft = false;
        }

        if (_panels.TryGetValue(id, out var panel) && panel.Shape == PanelShape.Slim)
        {
            target.Insert(0, DockGroup.Of(id));
        }
        else if (target.LastOrDefault(group => Visible(group).Any()) is { } last && !IsSlim(last))
        {
            last.Tabs.Add(id);
            last.Active = id;
            last.Shut = false;
        }
        else
        {
            target.Add(DockGroup.Of(id));
        }

        Commit();
    }

    /// <summary>The group that takes up most of the window. Just after a change nothing has a size yet; the story's is the best guess then.</summary>
    private DockGroup? Largest() => _zones
        .Where(zone => zone.View.IsVisible)
        .SelectMany(zone => zone.Rows.SelectMany(row => row).SelectMany(column => column.Cells))
        .Where(cell => !cell.Group.Shut && Visible(cell.Group).Any() && !IsSlim(cell.Group))
        .OrderByDescending(cell => cell.View.Bounds.Width * cell.View.Bounds.Height)
        .ThenByDescending(cell => cell.Group.Tabs.Contains("story"))
        .FirstOrDefault().Group;

    /// <summary>
    /// A panel that comes and goes. It returns to where it was last time, or opens like any other, or in the middle
    /// over the game if it is to pop up.
    /// </summary>
    public void AddPanel(HudPanel panel, bool popUp = false)
    {
        _panels[panel.Id] = panel;
        if (_layout.Contains(panel.Id))
        {
            Commit();
            RestoreWindows();
        }
        else if (!popUp || !ShowPopUp(panel))
        {
            Dock(panel.Id);
        }
    }

    private bool ShowPopUp(HudPanel panel)
    {
        if (TopLevel.GetTopLevel(this) is not Window { IsVisible: true } game)
        {
            return false;
        }

        var now = panel.Content.Bounds.Size;
        var size = panel.PopUpSize ?? (now.Width > 0 ? new Size(now.Width, Math.Max(80, now.Height) + 24) : new Size(380, 400));
        var screen = game.Screens.ScreenFromWindow(game)?.WorkingArea;
        var most = screen is { } area ? area.Width / game.RenderScaling : 1400;
        var (width, height) = (Math.Clamp(size.Width, 220, Math.Max(220, Math.Min(1400, most))), Math.Clamp(size.Height, 0, 900));
        var middle = this.PointToScreen(new Point((Bounds.Width - width / _scale) / 2, Math.Max(0, (Bounds.Height - Math.Max(height, 300) / _scale) / 2)));
        if (screen is { } room)
        {
            // Wider than the game, it could start off the side of the screen.
            middle = middle.WithX(Math.Max(room.X, Math.Min(middle.X, room.Right - (int)(width * game.RenderScaling))));
        }

        _layout.Close(panel.Id);
        _layout.Floating[panel.Id] = new FloatBounds { X = middle.X, Y = middle.Y, Width = width, Height = height, PopUp = true };
        Commit();
        ShowWindow(panel, _layout.Floating[panel.Id]);
        return true;
    }

    /// <summary>Takes a panel out of the dock, or opens it, over the middle of the game.</summary>
    public void PopUp(string id)
    {
        if (id == "story")
        {
            Float(id, null);
        }
        else if (_panels.TryGetValue(id, out var panel) && !_windows.ContainsKey(id))
        {
            ShowPopUp(panel);
        }
    }

    /// <summary>Puts a panel in a dock, from wherever it is.</summary>
    public void DockAgain(string id)
    {
        if (_layout.Floating.TryGetValue(id, out var bounds) && _windows.TryGetValue(id, out var window))
        {
            bounds.PopUp = false;
            window.Close();
        }
        else
        {
            Dock(id);
        }
    }

    /// <summary>Its title may change all the time, so nothing is rebuilt for it.</summary>
    public void Retitle(string id, string title)
    {
        if (!_panels.TryGetValue(id, out var panel))
        {
            return;
        }

        panel.Title = title;
        if (_tabLabels.TryGetValue(id, out var label))
        {
            label.Text = TabText(panel);
        }

        if (_windows.TryGetValue(id, out var window))
        {
            window.Title = title;
        }
    }

    /// <summary>Takes the panel away but keeps its place.</summary>
    public void RemovePanel(string id)
    {
        if (_windows.Remove(id, out var window))
        {
            RememberBounds(id, window);
            window.Close();
        }

        if (_panels.TryGetValue(id, out var panel))
        {
            Detach(panel);
            _panels.Remove(id);
        }

        Commit();
    }

    /// <summary>Available from Panels even if the Story window is minimized or off screen.</summary>
    internal void ReturnStory()
    {
        if (_windows.Remove("story", out var floating))
        {
            floating.Close();
        }

        if (!_layout.Center.Any(group => group.Tabs.Contains("story")))
        {
            _layout.Remove("story");
            _layout.Closed.Remove("story");
        }

        Dock("story");
    }

    public void ToggleSide(bool left)
    {
        if (left)
        {
            _layout.HideLeft = !_layout.HideLeft;
        }
        else
        {
            _layout.HideRight = !_layout.HideRight;
        }

        if ((left ? _layout.HideLeft : _layout.HideRight) &&
            (left ? _layout.Left : _layout.Right).Any(group => group.Tabs.Contains("story")))
        {
            ReturnStory();
            return;
        }

        Commit();
    }

    public void AddUnread(string id)
    {
        if (!_panels.TryGetValue(id, out var panel) || IsShowing(id))
        {
            return;
        }

        panel.Unread++;
        if (_tabLabels.TryGetValue(id, out var label))
        {
            label.Text = TabText(panel);
        }
    }

    public void CloseWindows()
    {
        foreach (var (id, window) in _windows.ToList())
        {
            RememberBounds(id, window);
            _windows.Remove(id);
            window.Close();
        }
    }

    private void Commit()
    {
        Rebuild();
        _changed();
    }

    

    private IEnumerable<string> Visible(DockGroup group) => group.Tabs.Where(_panels.ContainsKey);

    /// <summary>A saved layout can name a script window that isn't open; skip to one that exists.</summary>
    private string Front(DockGroup group) => group.Tabs.Contains(group.Active) && _panels.ContainsKey(group.Active) ? group.Active : Visible(group).First();

    private bool IsSlim(DockGroup group) => Visible(group).Count() == 1 && _panels[Front(group)].Shape == PanelShape.Slim;

    private static string TabText(HudPanel panel) => panel.Unread > 0 ? $"{panel.Title} {Math.Min(panel.Unread, 999)}" : panel.Title;

    // ---- building -------------------------------------------------------------------------

    public void Rebuild()
    {
        if (_panels.ContainsKey("story"))
        {
            _layout.EnsureStory();
        }

        using var focus = new KeptFocus(this);
        using var hold = new Held(_panels.Values);
        foreach (var panel in _panels.Values)
        {
            if (!_windows.ContainsKey(panel.Id))
            {
                Detach(panel);
            }
        }

        Children.RemoveAll(Children.Where(child => child != _footer).ToList());
        ColumnDefinitions.Clear();
        _zones.Clear();
        _tabLabels.Clear();

        var left = !_layout.HideLeft && _layout.Left.Any(group => Visible(group).Any());
        var right = !_layout.HideRight && _layout.Right.Any(group => Visible(group).Any());
        if (left)
        {
            AddColumn(BuildZone("left", _layout.Left), new GridLength(_layout.LeftWidth));
            AddColumn(SideSplitter(left: true), new GridLength(Splitter));
        }

        AddColumn(BuildZone("center", _layout.Center), GridLength.Star, rows: 1);
        Grid.SetColumn(_footer, ColumnDefinitions.Count - 1);
        if (right)
        {
            AddColumn(SideSplitter(left: false), new GridLength(Splitter));
            AddColumn(BuildZone("right", _layout.Right), new GridLength(_layout.RightWidth));
        }

        // A web page behind another tab or in a hidden dock goes on running, out of sight.
        _parked.Children.Clear();
        foreach (var panel in _panels.Values.Where(panel => _layout.Contains(panel.Id) && !_layout.Floating.ContainsKey(panel.Id)))
        {
            if (panel.Content is WebPane { Parent: null } page)
            {
                _parked.Children.Add(page);
            }
        }

        Children.Add(_parked);
        Grid.SetColumnSpan(_overlay, ColumnDefinitions.Count);
        Grid.SetRowSpan(_overlay, 2);
        Children.Add(_overlay);
        FitSides();
    }

    // A small window (or a large UI) can leave no room for Story and the command box.
    // Constrain only the displayed columns so the saved widths return when there's room.
    private void FitSides()
    {
        if (Bounds.Width <= 0) return;
        var sides = _zones.Count - 1;
        var center = _zones[0].Zone == "left" ? 2 : 0;
        var middle = Bounds.Width - sides * Splitter;
        var space = Math.Max(150 * sides, middle - 196);
        if (_zones[0].Zone == "left")
        {
            ColumnDefinitions[0].MaxWidth = Math.Max(space / sides, space - _layout.RightWidth);
            middle -= _layout.LeftWidth;
        }

        if (_zones[^1].Zone == "right")
        {
            ColumnDefinitions[^1].MaxWidth = Math.Max(space / sides, space - _layout.LeftWidth);
            middle -= _layout.RightWidth;
        }

        // Below this width the compass crowds out the vitals and command line.
        var across = sides > 0 && middle < 430;
        Grid.SetColumn(_footer, across ? 0 : center);
        Grid.SetColumnSpan(_footer, across ? ColumnDefinitions.Count : 1);
        foreach (var child in Children)
        {
            if (child != _footer && child != _overlay && child != _parked && Grid.GetColumn(child) != center)
            {
                Grid.SetRowSpan(child, across ? 1 : 2);
            }
        }
    }

    private void AddColumn(Control view, GridLength width, int rows = 2)
    {
        Grid.SetRowSpan(view, rows);
        ColumnDefinitions.Add(new ColumnDefinition(width));
        Grid.SetColumn(view, ColumnDefinitions.Count - 1);
        Children.Add(view);
    }

    /// <summary>Lets web pages move without starting over, until it is disposed.</summary>
    private sealed class Held(IEnumerable<HudPanel> panels) : IDisposable
    {
        private readonly List<IDisposable> _pages = panels.Select(panel => panel.Content).OfType<WebPane>().Where(page => page.Parent is not null).Select(page => page.Hold()).ToList();

        public void Dispose() => _pages.ForEach(page => page.Dispose());
    }

    private static void Detach(HudPanel panel)
    {
        switch (panel.Content.Parent)
        {
            case Decorator decorator:
                decorator.Child = null;
                break;
            case ContentControl host:
                host.Content = null;
                break;
            case Panel parked:
                parked.Children.Remove(panel.Content);
                break;
        }
    }

    private Control BuildZone(string name, List<DockGroup> groups)
    {
        var stack = new ZoneStack { Background = Same(name, "center") ? HudTheme.Ground : HudTheme.Dock };
        var built = BuildColumns(groups);
        var previousThin = false;
        for (var i = 0; i < built.Count; i++)
        {
            var columns = built[i];
            var row = columns.SelectMany(column => column.Cells).Select(cell => cell.Group).ToList();
            var thin = row.All(IsThin);
            if (i > 0)
            {
                var rule = thin || previousThin;
                stack.Add(rule ? Rule() : RowSplitter(stack, built[i - 1][0].Head, columns[0].Head), ZoneRole.Divider, null, rule ? 3 : Splitter);
            }

            previousThin = thin;
            var role = row.All(group => group.Shut) ? ZoneRole.Shut
                : row.All(IsSlim) ? ZoneRole.Slim
                : row.Any(group => !group.Shut && _panels[Front(group)].Shape == PanelShape.Grow) ? ZoneRole.Grow
                : ZoneRole.Fit;
            stack.Add(columns.Count == 1 ? columns[0].View : BuildRow(columns), role, columns[0].Head, 22,
                row.Any(group => !group.Shut && _panels[Front(group)].Shape == PanelShape.Whole));
        }

        _zones.Add((name, stack, built));
        if (name == "center" && built.Count == 0 && _panels.ContainsKey("story"))
        {
            var restore = HudTheme.FlatButton("Return Story here", ReturnStory, "hud-choice");
            restore.HorizontalAlignment = HorizontalAlignment.Center;
            restore.VerticalAlignment = VerticalAlignment.Center;
            return new Grid { Children = { stack, restore } };
        }

        if (name != "center" && stack.HasWholePanels)
        {
            // A short side dock must still give access to every action button and panel.
            var scroll = new ScrollViewer { Content = stack };
            scroll.SizeChanged += (_, _) => stack.SetViewport(scroll.Bounds.Height);
            // Bringing each active tab into view horizontally must not scroll down the dock.
            stack.AddHandler(RequestBringIntoViewEvent, (_, e) =>
            {
                if (e.Source is Visual target && target.FindAncestorOfType<TabStrip>() is not null)
                {
                    e.Handled = true;
                }
            });
            return scroll;
        }

        return stack;
    }

    /// <summary>Read the flat layout in row, column, then top-to-bottom order. Keep missing scripts in their own columns.</summary>
    private List<List<DockColumn>> BuildColumns(List<DockGroup> groups)
    {
        var rows = new List<List<DockColumn>>();
        for (var i = 0; i < groups.Count;)
        {
            var head = groups[i];
            if (rows.Count == 0 || !head.Beside)
            {
                rows.Add([]);
            }

            var cells = new List<(DockGroup Group, Control View)>();
            do
            {
                var group = groups[i++];
                if (Visible(group).Any()) cells.Add((group, BuildGroup(group)));
            } while (i < groups.Count && groups[i].Below);

            if (cells.Count > 0)
            {
                rows[^1].Add(new DockColumn(head, cells.Count == 1 ? cells[0].View : BuildStack(cells), cells));
            }
        }

        rows.RemoveAll(row => row.Count == 0);
        return rows;
    }

    private Grid BuildStack(List<(DockGroup Group, Control View)> cells)
    {
        var grid = new Grid();
        for (var i = 0; i < cells.Count; i++)
        {
            var (group, view) = cells[i];
            if (i > 0)
            {
                var previous = cells[i - 1].Group;
                var fixedSize = previous.Shut || group.Shut || IsSlim(previous) || IsSlim(group);
                Put(fixedSize ? Rule() : CellSplitter(grid, previous, group, vertical: true), new GridLength(Splitter));
            }

            Put(view, group.Shut || IsSlim(group) ? GridLength.Auto : new GridLength(group.StackShare ?? 1, GridUnitType.Star));
        }

        return grid;

        void Put(Control part, GridLength height)
        {
            grid.RowDefinitions.Add(new RowDefinition(height));
            Grid.SetRow(part, grid.RowDefinitions.Count - 1);
            grid.Children.Add(part);
        }
    }

    private Grid BuildRow(List<DockColumn> views)
    {
        var grid = new Grid();
        for (var i = 0; i < views.Count; i++)
        {
            if (i > 0)
            {
                Put(CellSplitter(grid, views[i - 1].Head, views[i].Head, vertical: false), new GridLength(Splitter));
            }

            var (group, view, cells) = views[i];
            if (cells.All(cell => cell.Group.Shut || IsSlim(cell.Group)))
            {
                view.VerticalAlignment = VerticalAlignment.Top;
            }

            Put(view, new GridLength(group.Share, GridUnitType.Star));
        }

        return grid;

        void Put(Control part, GridLength width)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(width));
            Grid.SetColumn(part, grid.ColumnDefinitions.Count - 1);
            grid.Children.Add(part);
        }
    }

    private bool IsThin(DockGroup group) => IsSlim(group) || (Visible(group).Count() == 1 && Same(Front(group), "chips"));

    private static Control Rule() => new Border { Background = HudTheme.Down("#0A0C0F", "#6B5A36") };

    private Control BuildGroup(DockGroup group)
    {
        var tabs = Visible(group).ToList();
        var front = _panels[Front(group)];
        front.Unread = 0;
        if (IsSlim(group))
        {
            // The whole bar is the handle.
            var bar = new Border { Child = front.Content, Background = HudTheme.Clear, Cursor = new Cursor(StandardCursorType.SizeAll) };
            MakeHandle(bar, front.Id);
            return bar;
        }

        var body = new Border { Child = front.Content, ClipToBounds = true };
        if (tabs.Count == 1 && !front.NeedsStrip && !group.Shut)
        {
            var grip = new Border { Width = 5, Background = HudTheme.Grip, Cursor = new Cursor(StandardCursorType.SizeAll) };
            ToolTip.SetTip(grip, $"{front.Title}: drag to move, double-click to float");
            MakeHandle(grip, front.Id);
            var bare = new DockPanel();
            DockPanel.SetDock(grip, Avalonia.Controls.Dock.Left);
            bare.Children.AddRange([grip, body]);
            return bare;
        }

        var strip = tabs.Select(id => BuildTab(group, _panels[id], Same(id, front.Id))).ToList();
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Height = 21 };
        header.Children.Add(new TabStrip(strip, strip[tabs.IndexOf(front.Id)]));
        if (front.NeedsStrip && !group.Shut)
        {
            var tools = Tools(front);
            Grid.SetColumn(tools, 1);
            header.Children.Add(tools);
        }

        if (!tabs.Contains("story"))
        {
            var fold = HudTheme.FlatButton(group.Shut ? "+" : "–", () =>
            {
                group.Shut = !group.Shut;
                Commit();
            }, "hud-fold");
            ToolTip.SetTip(fold, group.Shut ? "Expand" : "Collapse");
            Grid.SetColumn(fold, 2);
            header.Children.Add(fold);
        }

        var frame = new DockPanel();
        var headerBox = new Border { Child = header, Background = HudTheme.Header, BorderBrush = HudTheme.BrassDark, BorderThickness = new Thickness(0, 0, 0, 1), Height = 22 };
        DockPanel.SetDock(headerBox, Avalonia.Controls.Dock.Top);
        frame.Children.Add(headerBox);
        if (!group.Shut)
        {
            frame.Children.Add(body);
        }

        return frame;
    }

    /// <summary>What a panel adds to its strip: what there is to read, then the menu button.</summary>
    private StackPanel Tools(HudPanel panel)
    {
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        if (panel.HeaderTools is not null)
        {
            tools.Children.Add(panel.HeaderTools());
        }

        if (panel.Menu is { } menu)
        {
            Button button = null!;
            button = HudTheme.MenuButton($"{panel.Title} options", () =>
            {
                var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
                foreach (var item in menu(button))
                {
                    flyout.Items.Add(item);
                }

                AddHelp(flyout.Items, panel);
                flyout.ShowAt(button);
            });
            tools.Children.Add(button);
        }

        return tools;
    }

    private Control BuildTab(DockGroup group, HudPanel panel, bool active)
    {
        var label = new TextBlock
        {
            Text = TabText(panel),
            FontFamily = HudTheme.Caps,
            FontWeight = FontWeight.Bold,
            FontSize = 15,
            Foreground = active ? HudTheme.Gold : HudTheme.Muted,
            VerticalAlignment = VerticalAlignment.Center
        };
        _tabLabels[panel.Id] = label;
        var tab = new Border
        {
            Child = label,
            Padding = new Thickness(5, 0),
            Background = active ? HudTheme.ActiveTab : HudTheme.Clear,
            BorderBrush = active ? HudTheme.Brass : HudTheme.Clear,
            BorderThickness = new Thickness(0, 0, 0, 2)
        };
        if (panel.Id == "story")
        {
            ToolTip.SetTip(tab, "Drag to move, double-click for a separate window, or right-click for options");
        }

        MakeHandle(tab, panel.Id, () =>
        {
            if (active && !group.Shut) return;
            group.Active = panel.Id;
            group.Shut = false;
            Commit();
        });
        return tab;
    }

    // ---- resizing -------------------------------------------------------------------------

    private Control SideSplitter(bool left)
    {
        var bar = MakeSplitter(StandardCursorType.SizeWestEast, HudTheme.Across("#0A0C0F", "#4A4029"));
        double from = 0, width = 0;
        bar.PointerPressed += (_, e) =>
        {
            from = e.GetPosition(this).X;
            width = (left ? ColumnDefinitions[0] : ColumnDefinitions[^1]).ActualWidth;
            e.Pointer.Capture(bar);
        };
        bar.PointerMoved += (_, e) =>
        {
            if (!ReferenceEquals(e.Pointer.Captured, bar))
            {
                return;
            }

            var change = (e.GetPosition(this).X - from) * (left ? 1 : -1);
            var limit = Math.Min(Bounds.Width * 0.45, (left ? ColumnDefinitions[0] : ColumnDefinitions[^1]).MaxWidth);
            if (limit <= 150) return;
            var next = Math.Round(Math.Clamp(width + change, 150, limit));
            var now = left ? _layout.LeftWidth : _layout.RightWidth;
            if (next == now)
            {
                return;
            }

            _guard.Step($"the {(left ? "left" : "right")} dock to {next} wide", () => GiveUp(e.Pointer, () => Set(now)));
            Set(next);
        };
        bar.PointerReleased += (_, e) => Release(e);
        return bar;

        void Set(double next)
        {
            if (left)
            {
                _layout.LeftWidth = next;
                ColumnDefinitions[0].Width = new GridLength(next);
            }
            else
            {
                _layout.RightWidth = next;
                ColumnDefinitions[^1].Width = new GridLength(next);
            }

            FitSides();
        }
    }

    private Control RowSplitter(ZoneStack stack, DockGroup above, DockGroup below)
    {
        var bar = MakeSplitter(StandardCursorType.SizeNorthSouth, HudTheme.Down("#0A0C0F", "#4A4029"));
        double from = 0, height = 0, partnerHeight = 0;
        DockGroup sized = above, partner = below;
        var direction = 1;
        var bothGrow = false;
        var resizeBoth = false;
        bar.PointerPressed += (_, e) =>
        {
            // Keep a lone flexible neighbour automatic so it still fills the dock when the window changes size.
            (sized, partner, direction) = stack.IsFilling(above) && !stack.IsFilling(below)
                ? (below, above, -1) : (above, below, 1);
            from = e.GetPosition(this).Y;
            height = stack.HeightOf(sized);
            partnerHeight = stack.HeightOf(partner);
            bothGrow = stack.CanGrow(above) && stack.CanGrow(below);

            // With another flexible row, changing just one size moves unrelated dividers too.
            resizeBoth = bothGrow && stack.HasOtherFiller(above, below);
            e.Pointer.Capture(bar);
        };
        bar.PointerMoved += (_, e) =>
        {
            if (!ReferenceEquals(e.Pointer.Captured, bar))
            {
                return;
            }

            var total = height + partnerHeight;
            var minimum = resizeBoth ? ZoneStack.Least : ZoneStack.LeastFill;
            var max = bothGrow ? total - minimum : stack.Bounds.Height * 0.8;
            var next = Math.Round(Math.Clamp(height + ((e.GetPosition(this).Y - from) * direction),
                Math.Min(height, ZoneStack.Least), Math.Max(max, height)));
            var (group, other) = (sized, partner);
            var (now, otherNow) = (group.Height, other.Height);
            if (next == (now ?? height))
            {
                return;
            }

            _guard.Step($"{string.Join(" + ", group.Tabs)} to {next} high",
                () => GiveUp(e.Pointer, () => Set(group, now, other, otherNow)));
            Set(group, next, other, resizeBoth ? total - next : otherNow);
        };
        bar.PointerReleased += (_, e) => Release(e);
        bar.DoubleTapped += (_, _) =>
        {
            sized.Height = null;
            if (bothGrow) partner.Height = null;
            stack.InvalidateMeasure();
            _changed();
        };
        ToolTip.SetTip(bar, "Drag to resize, double-click to fit");
        return bar;

        void Set(DockGroup group, double? next, DockGroup other, double? otherNext)
        {
            group.Height = next;
            other.Height = otherNext;
            stack.InvalidateMeasure();
        }
    }

    private Control CellSplitter(Grid grid, DockGroup first, DockGroup second, bool vertical)
    {
        var bar = vertical
            ? MakeSplitter(StandardCursorType.SizeNorthSouth, HudTheme.Down("#0A0C0F", "#4A4029"))
            : MakeSplitter(StandardCursorType.SizeWestEast, HudTheme.Across("#0A0C0F", "#4A4029"));
        double from = 0, size = 0, both = 0;
        double Weight(DockGroup group) => vertical ? group.StackShare ?? 1 : group.Share;
        double Position(PointerEventArgs e) => vertical ? e.GetPosition(this).Y : e.GetPosition(this).X;
        int Index() => vertical ? Grid.GetRow(bar) : Grid.GetColumn(bar);
        double SizeAt(int index) => vertical ? grid.RowDefinitions[index].ActualHeight : grid.ColumnDefinitions[index].ActualWidth;
        bar.PointerPressed += (_, e) =>
        {
            var at = Index();
            from = Position(e);
            size = SizeAt(at - 1);
            both = size + SizeAt(at + 1);
            e.Pointer.Capture(bar);
        };
        bar.PointerMoved += (_, e) =>
        {
            if (!ReferenceEquals(e.Pointer.Captured, bar) || both < 1)
            {
                return;
            }

            var least = Math.Min(vertical ? LeastDropped : LeastWidth, both / 2);
            var next = Math.Clamp(size + Position(e) - from, least, both - least);
            var share = (Weight(first) + Weight(second)) * next / both;
            var now = Weight(first);
            if (share == now)
            {
                return;
            }

            _guard.Step($"{string.Join(" + ", first.Tabs)} to {next:0} {(vertical ? "high" : "wide")}", () => GiveUp(e.Pointer, () => Share(now)));
            Share(share);
        };
        bar.PointerReleased += (_, e) => Release(e);
        bar.DoubleTapped += (_, _) =>
        {
            Share((Weight(first) + Weight(second)) / 2);
            _changed();
        };
        ToolTip.SetTip(bar, vertical ? "Drag to resize, double-click for equal heights" : "Drag to resize, double-click for equal widths");
        return bar;

        void Share(double part)
        {
            var at = Index();
            var rest = Weight(first) + Weight(second) - part;
            if (vertical)
            {
                (first.StackShare, second.StackShare) = (part, rest);
                grid.RowDefinitions[at - 1].Height = new GridLength(part, GridUnitType.Star);
                grid.RowDefinitions[at + 1].Height = new GridLength(rest, GridUnitType.Star);
            }
            else
            {
                (first.Share, second.Share) = (part, rest);
                grid.ColumnDefinitions[at - 1].Width = new GridLength(part, GridUnitType.Star);
                grid.ColumnDefinitions[at + 1].Width = new GridLength(rest, GridUnitType.Star);
            }
        }
    }

    /// <summary>Ends a drag at the last size that was fine.</summary>
    private void GiveUp(IPointer pointer, Action back)
    {
        pointer.Capture(null);
        back();
        _changed();
    }

    private void Release(PointerReleasedEventArgs e)
    {
        e.Pointer.Capture(null);
        _changed();
    }

    private static Border MakeSplitter(StandardCursorType cursor, IBrush brush) => new()
    {
        Background = brush,
        Cursor = new Cursor(cursor),
        Child = new Rectangle
        {
            Width = 5,
            Height = 5,
            Fill = HudTheme.Brass,
            RenderTransform = new RotateTransform(45),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        }
    };

    // ---- moving ---------------------------------------------------------------------------

    /// <summary>
    /// The panel's options and what can be done with the panel itself. The menu button is only there for the tab in
    /// front, and not for a folded panel; this is there for every tab and grip.
    /// </summary>
    private void ShowTabMenu(Control handle, HudPanel panel)
    {
        // Options may look at the contents.
        _ = panel.Content;
        var items = panel.Menu?.Invoke(handle).ToList() ?? [];
        items.AddRange(panel.SmallOptions?.Invoke() ?? []);
        if (items.Count > 0)
        {
            items.Add(new Separator());
        }

        items.Add(Item("Open in its own window", () => Float(panel.Id, null)));
        if (panel.Id != "story")
        {
            items.Add(Item("Close this panel", () => Close(panel.Id)));
        }
        else if (!_layout.Center.Any(group => group.Tabs.Contains("story")))
        {
            items.Add(Item("Return Story to center", ReturnStory));
        }

        AddHelp(items, panel);

        var flyout = new MenuFlyout { Placement = PlacementMode.Pointer };
        items.ForEach(item => flyout.Items.Add(item));
        flyout.ShowAt(handle, showAtPointer: true);

        static MenuItem Item(string text, Action action)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => action();
            return item;
        }
    }

    private void AddHelp(System.Collections.IList items, HudPanel panel)
    {
        if (HelpAsked is not { } help)
        {
            return;
        }

        if (items.Count > 0)
        {
            items.Add(new Separator());
        }

        var item = new MenuItem { Header = "Help" };
        item.Click += (_, _) => help(panel);
        items.Add(item);
    }

    private void MakeHandle(Control handle, string id, Action? click = null)
    {
        handle.ContextRequested += (_, e) =>
        {
            if (_panels.TryGetValue(id, out var panel))
            {
                e.Handled = true;
                ShowTabMenu(handle, panel);
            }
        };
        handle.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed)
            {
                return;
            }

            // After a drag the new tab can start at exactly the same screen position.
            if (e.ClickCount == 2 && !_dragMoved)
            {
                Float(id, null);
                e.Handled = true;
                return;
            }

            _dragging = id;
            _dragStart = e.GetPosition(this);
            _dragMoved = false;
            _drop = null;
            e.Pointer.Capture(handle);
            e.Handled = true;
        };
        handle.PointerMoved += (_, e) =>
        {
            if (_dragging != id || !ReferenceEquals(e.Pointer.Captured, handle))
            {
                return;
            }

            var at = e.GetPosition(this);
            if (!_dragMoved && Math.Abs(at.X - _dragStart.X) + Math.Abs(at.Y - _dragStart.Y) < 7)
            {
                return;
            }

            _dragMoved = true;
            _drop = FindDrop(at, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            ShowMark(_drop?.Mark);
        };
        handle.PointerReleased += (_, e) =>
        {
            if (_dragging != id)
            {
                return;
            }

            _dragging = null;
            ShowMark(null);
            var at = e.GetPosition(this);
            e.Pointer.Capture(null);
            if (!_dragMoved)
            {
                click?.Invoke();
            }
            else if (_drop is not null)
            {
                Place(id, _drop);
            }
            else if (!new Rect(Bounds.Size).Contains(at))
            {
                Float(id, this.PointToScreen(at));
            }
        };
        handle.PointerCaptureLost += (_, _) =>
        {
            if (_dragging == id)
            {
                _dragging = null;
                ShowMark(null);
            }
        };
    }

    private void ShowMark(Rect? mark)
    {
        _dropMark.IsVisible = mark is not null;
        foreach (var page in _panels.Values.Select(panel => panel.Content).OfType<OverlayPane>())
        {
            page.Masked = mark is not null;
        }

        if (mark is { } box)
        {
            Canvas.SetLeft(_dropMark, box.X);
            Canvas.SetTop(_dropMark, box.Y);
            _dropMark.Width = Math.Max(4, box.Width);
            _dropMark.Height = Math.Max(4, box.Height);
        }
    }

    private Rect Box(Control view) =>
        view.TranslatePoint(default, this) is { } corner ? new Rect(corner, view.Bounds.Size) : default;

    private Drop? FindDrop(Point at, bool wholeRow)
    {
        if (!new Rect(Bounds.Size).Contains(at))
        {
            return null;
        }

        // An empty or hidden dock opens when you drag to that edge.
        if (at.X < 48 && _zones.All(zone => zone.Zone != "left"))
        {
            return new Drop("left", _layout.Left.Count, false, new Rect(0, 0, _layout.LeftWidth, Bounds.Height));
        }

        if (at.X > Bounds.Width - 48 && _zones.All(zone => zone.Zone != "right"))
        {
            return new Drop("right", _layout.Right.Count, false, new Rect(Bounds.Width - _layout.RightWidth, 0, _layout.RightWidth, Bounds.Height));
        }

        foreach (var (name, view, rows) in _zones)
        {
            var zone = Box(view);
            if (at.X < zone.X || at.X > zone.Right)
            {
                continue;
            }

            if (rows.Count == 0)
            {
                return new Drop(name, 0, false, zone);
            }

            var list = ListFor(name);
            for (var i = 0; i < rows.Count; i++)
            {
                var line = rows[i].Aggregate(Box(rows[i][0].View), (all, cell) => all.Union(Box(cell.View)));
                if (at.Y > line.Bottom + Splitter && i < rows.Count - 1)
                {
                    continue;
                }

                var column = rows[i].LastOrDefault(col => at.X >= Box(col.View).X, rows[i][0]);
                var (group, groupView) = column.Cells.LastOrDefault(cell => at.Y >= Box(cell.View).Y, column.Cells[0]);
                var box = Box(groupView);
                if (rows[i].Count > 1 && column.Cells.Count == 1)
                {
                    // A folded or one-line panel is shorter than the row it is in.
                    box = new Rect(box.X, line.Y, box.Width, line.Height);
                }

                var index = list.IndexOf(group);
                var first = list.IndexOf(rows[i][0].Head);
                while (first > 0 && !list[first].StartsRow)
                {
                    first--;
                }

                var after = list.IndexOf(rows[i][^1].Head) + 1;
                while (after < list.Count && !list[after].StartsRow)
                {
                    after++;
                }

                var y = at.Y - box.Y;
                if (rows[i].Count == 1 && column.Cells.Count == 1 && IsSlim(group))
                {
                    var below = y > box.Height / 2;
                    return new Drop(name, below ? after : first, false, new Rect(box.X, (below ? box.Bottom : box.Y) - 3, box.Width, 6));
                }

                if (y > 22 && (Same(name, "center") || (!IsSlim(group) && box.Width >= 2 * LeastWidth + Splitter)))
                {
                    var across = (at.X - box.X) / Math.Max(1, box.Width);
                    var down = y / Math.Max(1, box.Height);
                    var edge = Math.Min(across, 1 - across);
                    if (edge < 0.22 && edge < Math.Min(down, 1 - down))
                    {
                        var leftward = across < 0.5;
                        var bounds = Box(column.View);
                        return new Drop(name, list.IndexOf(column.Head), false,
                            new Rect(leftward ? box.X : box.Center.X, bounds.Y, box.Width / 2, bounds.Height), leftward ? -1 : 1);
                    }
                }

                // A top or bottom drop stays in the target column. Shift keeps full-width rows available.
                if (!wholeRow && (rows[i].Count > 1 || column.Cells.Count > 1) && !group.Shut && !IsSlim(group)
                    && box.Height >= 2 * LeastDropped + Splitter && y > 22 && (y > box.Height * 0.7 || y < box.Height * 0.3))
                {
                    var below = y > box.Height / 2;
                    var height = Math.Max(LeastDropped, (box.Height - Splitter) * 0.3);
                    return new Drop(name, index, false, new Rect(box.X, below ? box.Bottom - height : box.Y, box.Width, height),
                        Vertical: below ? 1 : -1);
                }

                if (y > 22 && y > box.Height * 0.7)
                {
                    return new Drop(name, after, false, new Rect(line.X, line.Y + (line.Height * 0.7), line.Width, line.Height * 0.3));
                }

                if (y > 22 && y < box.Height * 0.3)
                {
                    return new Drop(name, first, false, line.WithHeight(line.Height * 0.3));
                }

                return new Drop(name, index, true, box);
            }
        }

        return null;
    }

    private List<DockGroup> ListFor(string zone) => zone switch { "left" => _layout.Left, "right" => _layout.Right, _ => _layout.Center };

    private void Place(string id, Drop drop)
    {
        var list = ListFor(drop.Zone);
        var target = drop.At < list.Count ? list[drop.At] : null;
        if (drop.Join && target is not null && target.Tabs.Contains(id))
        {
            return;
        }

        if ((drop.Side != 0 || drop.Vertical != 0) && (target is null || (target.Tabs.Count == 1 && target.Tabs[0] == id)))
        {
            return;
        }

        if (target is not null && (drop.Join || drop.Side != 0 || drop.Vertical != 0))
        {
            KeepHeight(id, target);
            if (drop.Vertical == 0)
            {
                KeepColumnWidths(id, target, drop.Side != 0);
            }
        }

        if (drop.Join && target is not null)
        {
            _layout.Remove(id);
            target.Tabs.Add(id);
            target.Active = id;
            target.Shut = false;
        }
        else
        {
            // Hold the place with a marker, since removing the panel can shift the list.
            var marker = DockGroup.Of(id + "\n");
            var insert = drop.At;
            if (drop.Vertical != 0)
            {
                SplitColumn(id, target!, marker, drop);
                if (drop.Vertical > 0) insert++;
            }
            else if (drop.Side != 0)
            {
                target!.Share = marker.Share = target.Share / 2;
                if (drop.Side > 0)
                {
                    marker.Beside = true;
                    // Insert after the entire column, including panels stacked below the target.
                    insert++;
                    while (insert < list.Count && list[insert].Below) insert++;
                }
                else
                {
                    if (!target.Beside)
                    {
                        (marker.Height, target.Height) = (target.Height, null);
                    }

                    (marker.Beside, target.Beside) = (target.Beside, true);
                }
            }

            list.Insert(Math.Min(insert, list.Count), marker);
            _layout.Remove(id);
            marker.Tabs[0] = marker.Active = id;
        }

        if (drop.Zone == "left")
        {
            _layout.HideLeft = false;
        }
        else if (drop.Zone == "right")
        {
            _layout.HideRight = false;
        }

        Commit();
    }

    private static bool InColumn(DockColumn column, DockGroup group) =>
        column.Head == group || column.Cells.Any(cell => cell.Group == group);

    private void SplitColumn(string id, DockGroup target, DockGroup marker, Drop drop)
    {
        var column = _zones.SelectMany(zone => zone.Rows).SelectMany(row => row).First(col => InColumn(col, target));
        var available = 0d;
        foreach (var (group, view) in column.Cells)
        {
            if (group.Shut || IsSlim(group)) continue;
            var height = view.Bounds.Height;
            if (group == target) available += height - Splitter;
            else if (Visible(group).SequenceEqual([id])) available += height + Splitter;
            else group.StackShare = Math.Max(1, height);
        }

        // Use measured sizes as weights so splitting one cell leaves its other neighbours alone.
        marker.StackShare = drop.Mark.Height;
        target.StackShare = Math.Max(1, available - drop.Mark.Height);
        marker.Share = column.Head.Share;
        marker.Below = true;
        if (drop.Vertical < 0 && !target.Below)
        {
            // The new top panel now owns this column's width and any explicit row height.
            marker.Below = false;
            (marker.Beside, target.Beside) = (target.Beside, false);
            (marker.Height, target.Height) = (target.Height, null);
            target.Below = true;
        }
    }

    /// <summary>Keep neighbouring columns at their measured widths when a cell splits or absorbs a column.</summary>
    private void KeepColumnWidths(string id, DockGroup target, bool split)
    {
        var row = _zones.SelectMany(zone => zone.Rows).First(columns => columns.Any(column => InColumn(column, target)));
        var destination = row.First(column => InColumn(column, target));
        var source = row.Find(column => column != destination && column.Cells.Count == 1 && Visible(column.Cells[0].Group).SequenceEqual([id]));
        if (!split && source is null)
        {
            return;
        }

        // A departing column frees its divider. A new column pays for its divider out of the target.
        var change = (source is null ? 0 : Splitter) - (split ? Splitter : 0);
        var available = row.Sum(cell => cell.View.Bounds.Width) + change;
        var width = destination.View.Bounds.Width + (source?.View.Bounds.Width ?? 0) + change;

        // Keep the row's weight stable across repeated moves. Bound the scale so even a minimum-width
        // column in a very wide dock still has a share above the saved layout's 0.01 lower limit.
        var unit = Math.Clamp(available / row.Sum(column => column.Head.Share), 2 * LeastWidth, 50 * LeastWidth);
        foreach (var column in row)
        {
            if (column != source)
            {
                column.Head.Share = Math.Max(0.025, (column == destination ? width : column.View.Bounds.Width) / unit);
            }
        }
    }

    /// <summary>
    /// A row as tall as its contents would grow to share the middle with the story once something that fills space is
    /// dropped in. It keeps the height it has, which is what the drop mark showed.
    /// </summary>
    private void KeepHeight(string id, DockGroup target)
    {
        if (!_panels.TryGetValue(id, out var panel) || panel.Shape != PanelShape.Grow)
        {
            return;
        }

        foreach (var (_, view, rows) in _zones)
        {
            if (view is ZoneStack stack && rows.Find(row => row.Any(column => InColumn(column, target))) is { } row &&
                row[0].Head is { Height: null } first && !row.SelectMany(column => column.Cells).All(cell => cell.Group.Shut) && !stack.IsFilling(first))
            {
                first.Height = Math.Max(LeastDropped, stack.HeightOf(first));
            }
        }
    }

    // ---- floating -------------------------------------------------------------------------

    internal void ScaleWindows(double factor)
    {
        _scale = factor;
        foreach (var window in _windows.Values)
        {
            if (window.Content is LayoutTransformControl zoom)
            {
                zoom.LayoutTransform = new ScaleTransform(factor, factor);
            }
        }
    }

    private void Float(string id, PixelPoint? at)
    {
        if (!_panels.TryGetValue(id, out var panel) || _windows.ContainsKey(id) || TopLevel.GetTopLevel(this) is not Window { IsVisible: true })
        {
            return;
        }

        using var hold = new Held([panel]);
        var size = panel.Content.Bounds.Size;
        var corner = at ?? this.PointToScreen(new Point(Bounds.Width / 3, Bounds.Height / 4));
        _layout.Close(id);
        _layout.Floating[id] = new FloatBounds
        {
            X = corner.X,
            Y = corner.Y,
            Width = Math.Clamp(size.Width, 220, 800),
            Height = Math.Clamp(size.Height, panel.Shape == PanelShape.Slim ? 24 : 80, 700)
        };
        Rebuild();
        ShowWindow(panel, _layout.Floating[id]);
        _changed();
    }

    private void RestoreWindows()
    {
        if (TopLevel.GetTopLevel(this) is not Window { IsVisible: true } owner)
        {
            if (TopLevel.GetTopLevel(this) is Window pending)
            {
                pending.Opened -= OnOwnerOpened;
                pending.Opened += OnOwnerOpened;
            }

            return;
        }

        foreach (var (id, bounds) in _layout.Floating.ToList())
        {
            if (_panels.TryGetValue(id, out var panel) && !_windows.ContainsKey(id))
            {
                // A monitor that is gone would leave the window out of reach.
                var point = new PixelPoint(bounds.X + 20, bounds.Y + 20);
                if (owner.Screens.All.Count > 0 && !owner.Screens.All.Any(screen => screen.WorkingArea.Contains(point)))
                {
                    (bounds.X, bounds.Y) = (owner.Position.X + 60, owner.Position.Y + 60);
                }

                ShowWindow(panel, bounds);
            }
        }
    }

    private void OnOwnerOpened(object? sender, EventArgs e) => RestoreWindows();

    private void ShowWindow(HudPanel panel, FloatBounds bounds)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        using var hold = new Held([panel]);
        Detach(panel);

        // Layout work still waiting here for something that is already in another window would be an error.
        UpdateLayout();
        panel.Unread = 0;

        // A window dragged to a screen edge, or saved on a larger monitor, must still have a reachable title bar.
        if (panel.Id == "story" && owner.Screens.ScreenFromPoint(new PixelPoint(bounds.X, bounds.Y)) is { } screen)
        {
            var area = screen.WorkingArea;
            bounds.Width = Math.Clamp(bounds.Width, 220, Math.Max(220, area.Width / screen.Scaling));
            bounds.Height = Math.Clamp(bounds.Height, 100, Math.Max(100, area.Height / screen.Scaling - 40));
            bounds.X = Math.Clamp(bounds.X, area.X, Math.Max(area.X, area.Right - (int)(bounds.Width * screen.Scaling)));
            bounds.Y = Math.Clamp(bounds.Y, area.Y, Math.Max(area.Y, area.Bottom - (int)((bounds.Height + 40) * screen.Scaling)));
        }

        var window = new Window
        {
            Title = panel.Title,
            Width = bounds.Width,
            MinWidth = panel.Id == "story" ? 220 : 120,
            MinHeight = panel.Id == "story" ? 100 : 24,
            Position = new PixelPoint(bounds.X, bounds.Y),
            WindowStartupLocation = WindowStartupLocation.Manual,
            ShowInTaskbar = false,
            Icon = owner.Icon,

            // It must not take the typing away in the middle of a fight.
            ShowActivated = !bounds.PopUp && panel.Id != "story"
        };
        var frame = new Border { Child = panel.Content, Background = HudTheme.Dock };
        window.Content = new LayoutTransformControl
        {
            LayoutTransform = new ScaleTransform(_scale, _scale),
            Child = bounds.PopUp || panel.NeedsStrip ? WithStrip(panel, frame, bounds.PopUp || panel.Id == "story") : frame
        };
        if (bounds.Height > 0)
        {
            window.Height = bounds.Height;
        }
        else
        {
            window.SizeToContent = SizeToContent.Height;
            window.MaxHeight = 900;
        }

        window.Closing += (_, e) =>
        {
            RememberBounds(panel.Id, window);
            using var moving = new Held([panel]);
            frame.Child = null;
            window.UpdateLayout();

            // Closing the panel's own window docks it again; closing the game keeps it floating for next time.
            if (e.CloseReason == WindowCloseReason.WindowClosing && _windows.Remove(panel.Id))
            {
                _layout.Floating.Remove(panel.Id);
                if (bounds.PopUp)
                {
                    Commit();
                    Dispatcher.UIThread.Post(() => panel.Closed?.Invoke());
                }
                else
                {
                    Dock(panel.Id);
                }
            }
        };
        _windows[panel.Id] = window;
        if (panel.Id == "story")
        {
            StoryWindowOpened?.Invoke(window);
        }

        window.Show(owner);
        window.PositionChanged += (_, _) => Moved();
        var guard = new SizeGuard(window);
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == TopLevel.ClientSizeProperty)
            {
                var before = e.GetOldValue<Size>();
                guard.Step($"the window of {panel.Id} to {window.ClientSize}", () =>
                {
                    Services.WindowDrag.LetGo();
                    (window.Width, window.Height) = (before.Width, before.Height);
                }, timed: false);
                Moved();
            }
        };

        void Moved()
        {
            if (_windows.GetValueOrDefault(panel.Id) == window && RememberBounds(panel.Id, window))
            {
                WindowMoved?.Invoke();
            }
        }
    }

    private DockPanel WithStrip(HudPanel panel, Control body, bool canDock)
    {
        var tools = Tools(panel);
        tools.HorizontalAlignment = HorizontalAlignment.Right;
        if (canDock)
        {
            var dock = HudTheme.FlatButton("Dock", () => DockAgain(panel.Id), "hud-flat");
            ToolTip.SetTip(dock, "Put this panel in the dock, and open it there from now on");
            tools.Children.Add(dock);
        }

        var strip = new Border { Child = tools, Background = HudTheme.Header, BorderBrush = HudTheme.BrassDark, BorderThickness = new Thickness(0, 0, 0, 1), Height = 24 };
        DockPanel.SetDock(strip, Avalonia.Controls.Dock.Top);
        return new DockPanel { Children = { strip, body } };
    }

    /// <summary>False if it is where it was, or minimized to nowhere.</summary>
    private bool RememberBounds(string id, Window window)
    {
        var now = (window.Position.X, window.Position.Y, window.ClientSize.Width, window.ClientSize.Height);
        if (window.WindowState != WindowState.Normal || !_layout.Floating.TryGetValue(id, out var bounds) || (bounds.X, bounds.Y, bounds.Width, bounds.Height) == now)
        {
            return false;
        }

        (bounds.X, bounds.Y, bounds.Width, bounds.Height) = now;
        return true;
    }
}

internal enum ZoneRole
{
    Divider,
    Slim,
    Shut,
    Fit,
    Grow
}

/// <summary>Stacks a dock's groups, giving spare height to the panels that grow and never overflowing.</summary>
internal sealed class ZoneStack : Panel
{
    internal const double Least = 40;
    internal const double LeastFill = Least * 2;

    private readonly List<Item> _items = [];
    private double _viewport = 800;

    public bool HasWholePanels => _items.Any(item => item.Whole);

    public void SetViewport(double height)
    {
        if (_viewport == height) return;
        _viewport = height;
        InvalidateMeasure();
    }

    private sealed class Item(Control view, ZoneRole role, DockGroup? group, double size, bool whole)
    {
        public Control View { get; } = view;

        public ZoneRole Role { get; } = role;

        public DockGroup? Group { get; } = group;

        public double Size { get; } = size;

        public bool Whole { get; } = whole;

        public double Height { get; set; }

        public bool Fills { get; set; }
    }

    public void Add(Control view, ZoneRole role, DockGroup? group, double size, bool whole = false)
    {
        _items.Add(new Item(view, role, group, size, whole));
        Children.Add(view);
    }

    public bool IsFilling(DockGroup group) => _items.Any(item => item.Group == group && item.Fills);

    public bool CanGrow(DockGroup group) => _items.Any(item => item.Group == group && item.Role == ZoneRole.Grow);

    public bool HasOtherFiller(DockGroup first, DockGroup second) =>
        _items.Any(item => item.Fills && item.Group != first && item.Group != second);

    public double HeightOf(DockGroup group) => _items.First(item => item.Group == group).Height;

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsFinite(available.Width) ? available.Width : 250;
        var total = double.IsFinite(available.Height) ? available.Height : _viewport;
        var free = new Size(width, double.PositiveInfinity);

        foreach (var item in _items)
        {
            item.Fills = item.Role == ZoneRole.Grow && item.Group!.Height is null;
        }

        // Something has to take the slack, or a gap opens at the bottom.
        if (_items.Count > 0 && !_items.Any(item => item.Fills))
        {
            var last = _items.LastOrDefault(item => item.Role is ZoneRole.Grow or ZoneRole.Fit);
            if (last is not null)
            {
                last.Fills = true;
            }
        }

        foreach (var item in _items)
        {
            switch (item.Role)
            {
                case ZoneRole.Divider or ZoneRole.Shut:
                    item.Height = item.Size;
                    break;
                case ZoneRole.Slim:
                    item.View.Measure(free);
                    item.Height = item.View.DesiredSize.Height;
                    break;
                default:
                    if (item.Fills)
                    {
                        item.Height = 0;
                    }
                    else if (item.Group!.Height is { } chosen)
                    {
                        item.Height = chosen;
                    }
                    else
                    {
                        item.View.Measure(free);
                        item.Height = item.View.DesiredSize.Height;
                    }

                    break;
            }
        }

        var fillers = _items.Where(item => item.Fills).ToList();
        var wanted = fillers.Count * LeastFill;
        if (double.IsInfinity(available.Height))
        {
            // Keep non-scrolling panels whole. The surrounding side dock scrolls only if necessary.
            total = Math.Max(total, wanted + _items.Sum(item => item.Whole ? item.Height : Math.Min(item.Height, Least)));
        }

        var spare = total - _items.Sum(item => item.Height);
        foreach (var whole in new[] { false, true })
        {
            if (spare >= wanted)
            {
                break;
            }

            // Too short for everything: take from the tallest panels first, and from those that can scroll before the rest.
            var shrinkable = _items.Where(item => item.Whole == whole && !item.Fills && item.Role is ZoneRole.Fit or ZoneRole.Grow && item.Height > Least).ToList();
            var room = shrinkable.Sum(item => item.Height - Least);
            var need = Math.Min(wanted - spare, room);
            if (room > 0)
            {
                foreach (var item in shrinkable)
                {
                    item.Height -= need * (item.Height - Least) / room;
                }

                spare += need;
            }
        }

        // Round cumulative boundaries so fixing two rows cannot shift a third by a rounding pixel.
        var allocated = 0d;
        for (var i = 0; i < fillers.Count; i++)
        {
            var end = Math.Round(Math.Max(0, spare) * (i + 1) / fillers.Count);
            fillers[i].Height = end - allocated;
            allocated = end;
        }

        foreach (var item in _items)
        {
            item.Height = Math.Round(item.Height);
            item.View.Measure(new Size(width, item.Height));
        }

        return new Size(width, total);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var y = 0d;
        foreach (var item in _items)
        {
            item.View.Arrange(new Rect(0, y, final.Width, item.Height));
            y += item.Height;
        }

        return final;
    }
}
