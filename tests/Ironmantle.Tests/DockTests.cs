using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Controls;
using Ironmantle.Models;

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
        var later = System.Text.Json.JsonSerializer.Deserialize<DockLayout>(System.Text.Json.JsonSerializer.Serialize(layout))!;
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
