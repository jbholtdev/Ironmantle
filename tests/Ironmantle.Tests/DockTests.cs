using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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
}
