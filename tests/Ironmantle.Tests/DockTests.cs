using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.Tests;

public class DockTests
{
    private readonly TextBox _command = new();
    private readonly TextBox _notes = new();
    private readonly HudDock _dock;
    private readonly Window _window;
    private int _moves;

    public DockTests()
    {
        var panels = new Dictionary<string, HudPanel>
        {
            ["story"] = new("story", "Story", "", "", PanelShape.Grow, () => new Border()),
            ["notes"] = new("notes", "Notes", "", "", PanelShape.Grow, () => _notes)
        };
        var layout = new DockLayout { Center = [DockGroup.Of("story")], Left = [DockGroup.Of("notes")] };
        _dock = new HudDock(panels, layout, new Border { Child = _command, Height = 30 }, () => { }) { WindowMoved = () => _moves++ };
        _window = new Window { Content = _dock, Width = 900, Height = 600 };
        _window.Show();
        Settle();
    }

    private static void Settle() => Dispatcher.UIThread.RunJobs();

    private static HudPanel Script(string id) => new(id, id, "", "", PanelShape.Slim, () => new Border { Height = 20 });

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_form_hears_that_you_closed_it_but_not_that_you_docked_it(bool popUp)
    {
        var closed = 0;
        _dock.AddPanel(new HudPanel("form", "Form", "", "", PanelShape.Fit, () => new Border { Height = 20 }) { Closed = () => closed++ }, popUp);
        Settle();
        if (popUp)
        {
            Assert.Single(_window.OwnedWindows);
            _dock.DockAgain("form");
            Settle();
            Assert.Equal(0, closed);
            _dock.PopUp("form");
            Settle();
            _window.OwnedWindows[0].Close();
        }
        else
        {
            _dock.PopUp("form");
            Settle();
            _dock.DockAgain("form");
            Settle();
            Assert.Equal(0, closed);
            _dock.Close("form");
        }

        Settle();
        Assert.Equal(1, closed);

        // The script takes it away: that is no news to it.
        _dock.Open("form");
        _dock.RemovePanel("form");
        Settle();
        Assert.Equal(1, closed);
    }

    [AvaloniaFact]
    public void The_command_box_keeps_the_keyboard_when_a_script_opens_and_closes_a_panel()
    {
        _command.Text = "attack kobold";
        _command.Focus();
        (_command.SelectionStart, _command.SelectionEnd) = (7, 13);
        var lost = 0;
        _command.LostFocus += (_, _) => lost++;

        _dock.AddPanel(Script("one"));
        Settle();
        _dock.RemovePanel("one");
        Settle();

        Assert.True(_command.IsFocused);
        Assert.Equal("kobold", _command.SelectedText);
        Assert.Equal(0, lost);
    }

    [AvaloniaFact]
    public void Notes_keep_the_keyboard_and_the_caret()
    {
        _notes.Text = "sell the gem";
        _notes.Focus();
        _notes.CaretIndex = 5;

        _dock.AddPanel(Script("one"));
        Settle();

        Assert.True(_notes.IsFocused);
        Assert.Equal(5, _notes.CaretIndex);
    }

    [AvaloniaFact]
    public void Nothing_takes_the_keyboard_that_did_not_have_it()
    {
        _command.Focus();
        _dock.TypeAgain();
        _dock.ToggleSide(left: true);
        _dock.ToggleSide(left: true);
        Settle();

        Assert.True(_command.IsFocused);
        Assert.False(_notes.IsFocused);
    }

    [AvaloniaFact]
    public void The_command_box_stays_under_the_middle_whichever_docks_are_open()
    {
        var left = _command.TranslatePoint(default, _dock)!.Value;
        Assert.True(left.X > 200);
        Assert.Equal(570, left.Y);

        _dock.ToggleSide(left: true);
        Settle();
        Assert.Equal(new Point(0, 570), _command.TranslatePoint(default, _dock));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_panel_with_options_has_a_menu_docked_or_in_its_own_window(bool popUp)
    {
        var panel = new HudPanel("map", "Map", "", "", PanelShape.Grow, () => new Border())
        {
            Menu = _ => []
        };
        _dock.AddPanel(panel, popUp);
        Settle();

        var button = TopLevel.GetTopLevel(panel.Content)!.GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("hud-menu"));
        Assert.Equal("Map options", Avalonia.Automation.AutomationProperties.GetName(button));
    }

    [AvaloniaFact]
    public void A_panel_without_options_has_no_menu() =>
        Assert.DoesNotContain(_window.GetVisualDescendants().OfType<Button>(), button => button.Classes.Contains("hud-menu"));

    [AvaloniaFact]
    public void A_moved_or_resized_panel_window_is_remembered_at_once()
    {
        _dock.PopUp("notes");
        Settle();
        var floating = Assert.IsAssignableFrom<Window>(TopLevel.GetTopLevel(_notes));
        Assert.NotSame(_window, floating);
        _moves = 0;

        floating.Position = new PixelPoint(321, 123);
        Settle();
        Assert.True(_moves > 0);
        Assert.Equal((321, 123), (_dock.Layout.Floating["notes"].X, _dock.Layout.Floating["notes"].Y));

        _moves = 0;
        floating.Width = 444;
        Settle();
        Assert.True(_moves > 0);
        Assert.Equal(444, _dock.Layout.Floating["notes"].Width);
    }

    [AvaloniaTheory]
    [InlineData("tab", 90, 112)]
    [InlineData("left", 90, 112)]
    [InlineData("right", 90, 112)]
    [InlineData("right", 20, 80)]
    public void Text_dropped_into_a_row_does_not_make_it_grow(string where, double content, double height)
    {
        Border story = new();
        var panels = new Dictionary<string, HudPanel>
        {
            ["story"] = new("story", "Story", "", "", PanelShape.Grow, () => story) { Menu = _ => [] },
            ["group"] = new("group", "Group", "", "", PanelShape.Fit, () => new Border { Height = content }) { Menu = _ => [] },
            ["thoughts"] = new("thoughts", "Thoughts", "", "", PanelShape.Grow, () => new Border()) { Menu = _ => [] },
            ["xp"] = new("xp", "Exp", "", "", PanelShape.Fit, () => new Border()) { Menu = _ => [] }
        };
        var layout = new DockLayout { Center = [DockGroup.Of("group"), DockGroup.Of("story")], Left = [DockGroup.Of("xp")], Right = [DockGroup.Of("thoughts")] };
        var dock = new HudDock(panels, layout, new Border { Height = 30 }, () => { });
        var window = new Window { Content = dock, Width = 1200, Height = 800 };
        window.Show();
        Settle();
        Point Find(string title) => window.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == title).TranslatePoint(new Point(3, 5), window)!.Value;
        var from = Find("Thoughts");
        var row = Find("Group");
        var end = Find("Thoughts").X;
        var to = where == "tab" ? row + new Point(100, 0) : new Point(where == "left" ? row.X + 6 : end - 25, 22 + (content / 2));

        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from + new Point(-20, 20));
        window.MouseMove(to);
        window.MouseUp(to, MouseButton.Left);
        Settle();

        Assert.Empty(layout.Right);
        Assert.Equal(where == "tab" ? 2 : 3, layout.Center.Count);
        Assert.Equal(height, layout.Center[0].Height);
        Assert.Equal(800 - 30 - 5 - height - 22, story.Bounds.Height);
    }

    private void ShowSide(bool left, double width, params DockGroup[] groups)
    {
        _dock.AddPanel(new HudPanel("map", "Map", "", "", PanelShape.Grow, () => new Border()) { Menu = _ => [] });
        _dock.AddPanel(new HudPanel("xp", "Exp", "", "", PanelShape.Grow, () => new Border()) { Menu = _ => [] });
        var layout = new DockLayout { Center = [DockGroup.Of("story", "xp")], LeftWidth = width, RightWidth = width };
        (left ? layout.Left : layout.Right).AddRange(groups);
        _dock.SetLayout(layout);
        Settle();
    }

    private Rect DragExp(Point to) => DragTab("Exp", to);

    private Rect DragTab(string name, Point to, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var tab = _window.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == name);
        var from = tab.TranslatePoint(new Point(3, 5), _window)!.Value;
        _window.MouseDown(from, MouseButton.Left);
        _window.MouseMove(from + new Point(0, 25));
        _window.MouseMove(to, modifiers);
        var mark = _dock.Children.OfType<Canvas>().Single().Children.Single();
        Assert.True(mark.IsVisible);
        var preview = new Rect(Canvas.GetLeft(mark), Canvas.GetTop(mark), mark.Width, mark.Height);
        _window.MouseUp(to, MouseButton.Left);
        Settle();
        return preview;
    }

    private Rect Frame(string label)
    {
        var text = _window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == label);
        var frame = text.GetVisualAncestors().OfType<DockPanel>().First();
        return new Rect(frame.TranslatePoint(default, _window)!.Value, frame.Bounds.Size);
    }

    private void ShowBattle()
    {
        void Add(string id, string title, PanelShape shape) =>
            _dock.AddPanel(new HudPanel(id, title, "", "", shape, () => new Border()) { Menu = _ => [] });
        Add("group", "Group", PanelShape.Fit);
        Add("battle", "Battlefield", PanelShape.Grow);
        Add("unified", "Unified Story", PanelShape.Grow);
        _dock.SetLayout(new DockLayout
        {
            Center = [new DockGroup { Tabs = ["group"], Active = "group", Share = 0.04 },
                new DockGroup { Tabs = ["battle"], Active = "battle", Share = 0.19, Beside = true },
                DockGroup.Of("script:absent")],
            Right = [new DockGroup { Tabs = ["story", "notes", "unified"], Active = "unified" }],
            RightWidth = 240
        });
        Settle();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Story_can_share_only_the_Battlefield_column_and_keep_its_height(bool above)
    {
        ShowBattle();
        var group = Frame("Group");
        var right = Frame("Unified Story");
        var battle = Frame("Battlefield");
        var preview = DragTab("Story", new Point(battle.Center.X, above ? battle.Y + 40 : battle.Bottom - 40));
        Assert.Equal(battle.X, preview.X);
        Assert.Equal(battle.Width, preview.Width);
        Assert.Equal(group, Frame("Group"));
        Assert.Equal(right, Frame("Unified Story"));
        Assert.Equal(battle.Width, Frame("Story").Width);
        Assert.Equal(battle.X, Frame("Story").X);
        Assert.InRange(Math.Abs(Frame("Story").Height - preview.Height), 0, 1);
        var top = above ? "Story" : "Battlefield";
        var bottom = above ? "Battlefield" : "Story";
        Assert.Equal(Frame(top).Bottom + 5, Frame(bottom).Y);
        Assert.Equal(battle.Bottom, Frame(bottom).Bottom);
        Assert.True(_dock.IsShowing("unified"));
        Assert.True(_dock.IsShowing("story"));

        var from = new Point(battle.Center.X, Frame(top).Bottom + 2);
        var to = from + new Point(0, 35);
        var oldHeight = Frame(top).Height;
        _window.MouseDown(from, MouseButton.Left);
        _window.MouseMove(to);
        _window.MouseUp(to, MouseButton.Left);
        Settle();
        Assert.Equal(oldHeight + 35, Frame(top).Height);
        Assert.Equal(group, Frame("Group"));
        var story = Frame("Story");
        var library = new LayoutLibrary(Setup.Folder("stacked"));
        library.Save("Battle", _dock.Layout);
        _dock.SetLayout(library.Read()["Battle"]);
        Settle();
        Assert.Equal(story, Frame("Story"));
        _dock.Close("battle");
        Settle();
        Assert.Equal(battle, Frame("Story"));
        _dock.Open("battle");
        Settle();
        Assert.Equal(story, Frame("Story"));
        Assert.Equal(group, Frame("Group"));
        Assert.Equal(right, Frame("Unified Story"));

        DragTab("Story", right.Center);
        Assert.Equal(battle, Frame("Battlefield"));
        Assert.Equal(group, Frame("Group"));
        Assert.Equal(right, Frame("Story"));
        Assert.False(_dock.IsShowing("unified"));
    }

    [AvaloniaTheory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void A_full_row_divider_only_trades_height_with_its_two_neighbours(bool upper, bool autoMiddle)
    {
        ShowBattle();
        _dock.AddPanel(new HudPanel("thoughts", "Thoughts", "", "", PanelShape.Grow, () => new Border()) { Menu = _ => [] });
        _dock.AddPanel(new HudPanel("effects", "Effects", "", "", PanelShape.Fit, () => new Border()) { Menu = _ => [] });
        _dock.SetLayout(new DockLayout
        {
            Center = [
                DockGroup.Of("group"),
                new DockGroup { Tabs = ["effects"], Active = "effects", Below = true },
                new DockGroup { Tabs = ["battle"], Active = "battle", Beside = true, Share = 3 },
                autoMiddle ? DockGroup.Of("thoughts") : DockGroup.Sized(90, "thoughts"),
                DockGroup.Of("unified", "story")
            ]
        });
        Settle();

        void Drag(bool first, int delta)
        {
            var battle = Frame("Battlefield");
            var middle = Frame("Thoughts");
            var story = Frame("Unified Story");
            var start = new Point(middle.Center.X, (first ? middle.Y : story.Y) - 3);
            _window.MouseDown(start, MouseButton.Left);
            foreach (var dy in new[] { delta / 2, delta })
            {
                _window.MouseMove(start + new Point(0, dy));
                Settle();
                Assert.Equal(battle.Bottom + (first ? dy : 0), Frame("Battlefield").Bottom);
                Assert.Equal(middle.Height + (first ? -dy : dy), Frame("Thoughts").Height);
                Assert.Equal(story.Y + (first ? 0 : dy), Frame("Unified Story").Y);
                Assert.Equal(story.Bottom, Frame("Unified Story").Bottom);
            }
            _window.MouseUp(start + new Point(0, delta), MouseButton.Left);
            Settle();
        }

        Drag(upper, upper ? -50 : 50);
        Drag(!upper, upper ? 20 : -20);
        Drag(upper, upper ? 30 : -30);
        var frames = new[] { "Group", "Effects", "Battlefield", "Thoughts", "Unified Story" };
        var before = frames.Select(Frame).ToArray();
        _dock.SetLayout(JsonSerializer.Deserialize<DockLayout>(JsonSerializer.Serialize(_dock.Layout))!);
        Settle();
        Assert.Equal(before, frames.Select(Frame));
    }

    [AvaloniaFact]
    public void A_row_drag_stops_at_the_neighbour_and_double_click_restores_automatic_sizing()
    {
        ShowBattle();
        _dock.SetLayout(new DockLayout { Center = [DockGroup.Of("battle"), DockGroup.Of("story"), DockGroup.Of("unified")] });
        Settle();
        var battle = Frame("Battlefield");
        var story = Frame("Story");
        var unified = Frame("Unified Story");
        var start = new Point(story.Center.X, story.Y - 3);
        var end = start + new Point(0, story.Height + 20);
        _window.MouseDown(start, MouseButton.Left);
        _window.MouseMove(end);
        _window.MouseUp(end, MouseButton.Left);
        Settle();
        Assert.Equal(40, Frame("Story").Height);
        Assert.Equal(unified, Frame("Unified Story"));

        var bar = new Point(start.X, Frame("Story").Y - 3);
        for (var i = 0; i < 2; i++)
        {
            _window.MouseDown(bar, MouseButton.Left);
            _window.MouseUp(bar, MouseButton.Left);
        }
        Settle();
        Assert.Equal(battle, Frame("Battlefield"));
        Assert.Equal(story, Frame("Story"));
        Assert.Equal(unified, Frame("Unified Story"));
    }

    [AvaloniaFact]
    public void A_nested_panel_can_float_return_and_receive_a_tab()
    {
        ShowBattle();
        var group = Frame("Group");
        var battle = Frame("Battlefield");
        DragTab("Story", new Point(battle.Center.X, battle.Bottom - 45));
        var story = Frame("Story");
        _dock.PopUp("story");
        Settle();
        Assert.Single(_window.OwnedWindows);
        Assert.Equal(battle, Frame("Battlefield"));
        _dock.DockAgain("story");
        Settle();
        Assert.Equal(story, Frame("Story"));
        DragTab("Notes", story.Center);
        Assert.True(_dock.IsShowing("notes"));
        Assert.False(_dock.IsShowing("story"));
        Assert.Equal(story, Frame("Notes"));
        Assert.Equal(group, Frame("Group"));
        Assert.Equal(["story", "notes"], _dock.Layout.Center[2].Tabs);
        _dock.Open("story");
        Settle();
        Assert.Equal(story, Frame("Story"));
    }

    [AvaloniaFact]
    public void A_vertical_split_in_a_side_dock_keeps_its_neighbour_full_height()
    {
        var notes = DockGroup.Of("notes");
        notes.Beside = true;
        ShowSide(false, 500, DockGroup.Of("map"), notes);
        var before = _notes.Bounds.Size;
        var map = Frame("Map");
        var preview = DragExp(new Point(map.Center.X, map.Bottom - 45));
        Assert.Equal(map.Width, preview.Width);
        Assert.Equal(before, _notes.Bounds.Size);
        Assert.Equal(Frame("Map").Bottom + 5, Frame("Exp").Y);
        var bar = new Point(map.Center.X, Frame("Map").Bottom + 2);
        for (var i = 0; i < 2; i++)
        {
            _window.MouseDown(bar, MouseButton.Left);
            _window.MouseUp(bar, MouseButton.Left);
        }
        Settle();
        Assert.InRange(Math.Abs(Frame("Map").Height - Frame("Exp").Height), 0, 1);
        Assert.Equal(before, _notes.Bounds.Size);
    }

    [AvaloniaFact]
    public void Shift_drag_still_inserts_a_whole_row_below_shared_panels()
    {
        ShowBattle();
        var group = Frame("Group");
        var battle = Frame("Battlefield");
        var preview = DragTab("Story", new Point(battle.Center.X, battle.Bottom - 35), RawInputModifiers.Shift);
        Assert.Equal(group.X, preview.X);
        Assert.Equal(battle.Right, preview.Right);
        Assert.Equal(preview.Width, Frame("Story").Width);
        Assert.True(Frame("Group").Bottom < Frame("Story").Y);
    }

    [AvaloniaTheory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_side_dock_splits_only_the_target_row_and_remembers_the_divider(bool leftDock, bool before)
    {
        const int width = 365;
        ShowSide(leftDock, width, DockGroup.Sized(200, "map"), DockGroup.Of("notes"));
        var x = leftDock ? 0 : _window.Bounds.Width - width;
        var notes = _notes.TranslatePoint(default, _window);
        var preview = DragExp(new Point(x + (before ? 10 : width - 10), 100));

        List<DockGroup> Side() => leftDock ? _dock.Layout.Left : _dock.Layout.Right;
        Assert.Equal(new Rect(x + (before ? 0 : width / 2.0), 0, width / 2.0, 200), preview);
        string[] order = before ? ["xp", "map", "notes"] : ["map", "xp", "notes"];
        Assert.Equal(order, Side().Select(group => group.Active));
        Assert.Equal([false, true, false], Side().Select(group => group.Beside));
        Assert.Equal(200, Side()[0].Height);
        Assert.Equal(notes, _notes.TranslatePoint(default, _window));
        Assert.Equal(width, leftDock ? _dock.Layout.LeftWidth : _dock.Layout.RightWidth);

        var middle = new Point(x + width / 2.0, 100);
        var moved = middle + new Point(30, 0);
        _window.MouseDown(middle, MouseButton.Left);
        _window.MouseMove(moved);
        _window.MouseUp(moved, MouseButton.Left);
        Settle();
        Assert.Equal(210.0 / 360, Side()[0].Share, 6);

        _dock.Close("xp");
        var saved = JsonSerializer.Serialize(_dock.Layout);
        _dock.SetLayout(JsonSerializer.Deserialize<DockLayout>(saved)!);
        _dock.Open("xp");
        Settle();
        Assert.Equal("xp", Side()[before ? 0 : 1].Active);
        Assert.True(Side()[1].Beside);
        Assert.Equal(210.0 / 360, Side()[0].Share, 6);
        Assert.Equal(notes, _notes.TranslatePoint(default, _window));

        for (var i = 0; i < 2; i++)
        {
            _window.MouseDown(moved, MouseButton.Left);
            _window.MouseUp(moved, MouseButton.Left);
        }

        Settle();
        Assert.Equal(Side()[0].Share, Side()[1].Share);
    }

    [AvaloniaFact]
    public void A_narrow_cell_in_a_wide_dock_still_accepts_tabs_at_its_edge()
    {
        var notes = DockGroup.Of("notes");
        notes.Beside = true;
        ShowSide(false, 453, DockGroup.Of("map"), notes);
        var x = _window.Bounds.Width - 453;
        var preview = DragExp(new Point(x + 10, 300));

        Assert.Equal(new Rect(x, 0, 224, 600), preview);
        Assert.Equal(2, _dock.Layout.Right.Count);
        Assert.Equal(["map", "xp"], _dock.Layout.Right[0].Tabs);
        Assert.Same(notes, _dock.Layout.Right[1]);
    }

    [AvaloniaFact]
    public void A_cell_just_wide_enough_for_two_columns_can_split_again()
    {
        var notes = DockGroup.Of("notes");
        notes.Beside = true;
        ShowSide(false, 455, DockGroup.Of("map"), notes);
        var x = _window.Bounds.Width - 455;
        var preview = DragExp(new Point(x + 215, 300));

        Assert.Equal(new Rect(x + 112.5, 0, 112.5, 600), preview);
        Assert.Equal(["map", "xp", "notes"], _dock.Layout.Right.Select(group => group.Active));
        Assert.Equal(225, _notes.GetVisualAncestors().OfType<DockPanel>().First().Bounds.Width);
        Assert.Equal([false, true, true], _dock.Layout.Right.Select(group => group.Beside));
    }

    [AvaloniaTheory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void Repeatedly_moving_a_panel_or_returning_it_to_a_tab_keeps_a_shareable_layout(bool left, bool join)
    {
        const int width = 465;
        ShowSide(left, width, DockGroup.Sized(200, "map"), DockGroup.Of("notes"));
        var x = left ? 0 : _window.Bounds.Width - width;
        var side = left ? _dock.Layout.Left : _dock.Layout.Right;
        for (var i = 0; i < 8; i++)
        {
            var before = i % 2 == 1;
            if (join && i > 0)
            {
                DragExp(new Point(x + (before ? 115 : 350), 100));
                Assert.Equal(["map", "xp"], side[0].Tabs);
            }

            DragExp(new Point(x + (before ? 10 : width - 10), 100));
            Assert.Equal("xp", side[before ? 0 : 1].Active);
            Assert.Equal("map", side[before ? 1 : 0].Active);
            Assert.Equal([false, true, false], side.Select(group => group.Beside));
            Assert.Equal(200, side[0].Height);
        }

        var folder = Setup.Folder("docks");
        var library = new LayoutLibrary(folder);
        var file = Path.Combine(folder, "export.json");
        library.Save("Saved", _dock.Layout);
        library.Export(file, "Exported", _dock.Layout);
        library.Import(file);
        var saved = library.Read();
        var expected = JsonSerializer.Serialize(_dock.Layout);
        Assert.Equal(expected, JsonSerializer.Serialize(saved["Saved"]));
        Assert.Equal(expected, JsonSerializer.Serialize(saved["Exported"]));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_new_divider_takes_its_width_only_from_the_split_cell(bool left)
    {
        var notes = DockGroup.Of("notes");
        notes.Beside = true;
        notes.Share = 110.0 / 225;
        ShowSide(left, 340, DockGroup.Of("map"), notes);
        var x = left ? 0 : _window.Bounds.Width - 340;
        double NotesWidth() => _notes.GetVisualAncestors().OfType<DockPanel>().First().Bounds.Width;

        Assert.Equal(110, NotesWidth());
        for (var i = 0; i < 3; i++)
        {
            DragExp(new Point(x + 10, 300));
            var side = left ? _dock.Layout.Left : _dock.Layout.Right;
            Assert.Equal(["xp", "map", "notes"], side.Select(group => group.Active));
            Assert.Equal(110, NotesWidth());
            DragExp(new Point(x + 170, 300));
            Assert.Equal(["map", "xp"], side[0].Tabs);
            Assert.Equal(110, NotesWidth());
        }
    }

    private static string Look(DockLayout layout) => string.Join(" / ", layout.Zones.Select(zone => string.Join(" ", zone.Select(group => $"{(group.Beside ? "+" : "")}{string.Join(",", group.Tabs)}:{group.Height}"))));

    [AvaloniaTheory]
    [InlineData("map")]
    [InlineData("loot")]
    [InlineData("board")]
    [InlineData("speech")]
    [InlineData("one")]
    [InlineData("two")]
    [InlineData("notes")]
    public void A_panel_opens_again_where_it_was_closed(string id)
    {
        var layout = new DockLayout
        {
            Left = [DockGroup.Sized(200, "board"), DockGroup.Sized(190, "map", "loot", "xp")],
            Center = [DockGroup.Sized(150, "one"), DockGroup.Of("two"), DockGroup.Of("story", "speech")],
            Right = [DockGroup.Of("notes")],
            HideRight = true
        };
        layout.Center[1].Beside = true;
        var before = Look(layout);
        layout.Close(id);
        Assert.False(layout.Contains(id));

        // It has to outlast the window.
        var later = JsonSerializer.Deserialize<DockLayout>(JsonSerializer.Serialize(layout))!;
        Assert.True(later.Reopen(id));
        Assert.Equal(before, Look(later));
        Assert.False(later.Reopen("never"));
        Assert.Equal(id != "notes", later.HideRight);
    }

    [AvaloniaFact]
    public void A_panel_goes_with_its_old_neighbors_if_they_have_moved()
    {
        var layout = new DockLayout { Left = [DockGroup.Of("map", "loot")], Center = [DockGroup.Of("story")] };
        layout.Close("loot");
        layout.Remove("map");
        layout.Left.Add(DockGroup.Of("board"));
        layout.Left.Add(DockGroup.Of("map"));
        Assert.True(layout.Reopen("loot"));
        Assert.Equal(["map", "loot"], layout.Left[1].Tabs);
        Assert.Equal("loot", layout.Left[1].Active);
    }

    [AvaloniaTheory]
    [InlineData("")]
    [InlineData("largest")]
    [InlineData("popup")]
    public void New_panels_open_where_you_want_them(string place)
    {
        _dock.NewPanels = () => place;
        _dock.AddPanel(new HudPanel("other", "Other", "", "", PanelShape.Grow, () => new Border()));
        // Scripts have a choice of their own, and never pop up by this one.
        Assert.Empty(_dock.Layout.Floating);
        _dock.Layout.Remove("other");
        Settle();
        _dock.Open("other");
        Settle();
        Assert.Equal(place == "popup", _dock.Layout.Floating.ContainsKey("other"));
        Assert.Equal(place == "largest", _dock.Layout.Center[0].Tabs.Contains("other"));
        Assert.Equal(place.Length == 0, _dock.Layout.Left[0].Tabs.Contains("other"));
        if (place == "popup")
        {
            _dock.DockAgain("other");
            Settle();
            Assert.Empty(_dock.Layout.Floating);
        }

        // What has a place goes back to it.
        _dock.Toggle("notes");
        _dock.Toggle("notes");
        Assert.Contains("notes", _dock.Layout.Left[0].Tabs);
    }

    [AvaloniaFact]
    public void Closing_and_opening_brings_a_panel_back_to_its_dock()
    {
        _dock.AddPanel(Script("own"));
        var before = Look(_dock.Layout);
        _dock.Toggle("notes");
        _dock.Toggle("notes");
        Settle();
        Assert.Equal(before, Look(_dock.Layout));
        _dock.PopUp("notes");
        Settle();
        _dock.DockAgain("notes");
        Settle();
        Assert.Equal(before, Look(_dock.Layout));
    }
}
