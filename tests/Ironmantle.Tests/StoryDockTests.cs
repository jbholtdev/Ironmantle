using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

public class StoryDockTests
{
    [Fact]
    public void Damaged_and_legacy_layouts_keep_one_reachable_story()
    {
        var folded = DockGroup.Of("story", "speech");
        folded.Shut = true;
        folded.Height = 1;
        var layout = new DockLayout { Right = [folded], HideRight = true, RightWidth = 0 };
        var hud = new HudSettings { Layout = layout };
        hud.Repair();
        Assert.False(folded.Shut);
        Assert.False(layout.HideRight);
        Assert.True(layout.RightWidth >= 150);
        Assert.Null(folded.Height);

        layout.Floating["story"] = new FloatBounds { Width = 450, Height = 300 };
        layout.Left.Add(DockGroup.Of("story", "story", "notes"));
        hud.Repair();
        Assert.Empty(layout.Floating);
        Assert.Equal(["notes"], layout.Left.Single().Tabs);
        Assert.Equal(["speech"], layout.Right.Single().Tabs);
        Assert.Equal("story", layout.Center.Single().Active);

        layout.Center.Clear();
        layout.Floating["story"] = new FloatBounds { PopUp = true };
        hud.Repair();
        Assert.Empty(layout.Floating);
        Assert.Equal("story", layout.Center.Single().Active);
    }

    [AvaloniaFact]
    public void Saved_layout_with_missing_tab_ids_rebuilds_with_story_and_its_neighbors()
    {
        var layout = new DockLayout
        {
            Center = [null!, new DockGroup { Tabs = null! }, DockGroup.Of("story", null!, "speech")],
            Left = [DockGroup.Of(" ", null!, "notes")],
            Right = [DockGroup.Of("", " ", null!)]
        };
        new HudSettings { Layout = layout }.Save("Valira");
        var restored = HudSettings.Load("Valira").Layout;
        using var vm = new MainWindowViewModel([]);
        var dock = new HudView(vm).Dock;
        dock.SetLayout(restored);

        Assert.Equal(["story", "speech"], restored.Center.Single().Tabs);
        Assert.True(dock.IsShowing("story"));
        Assert.Equal(["notes"], restored.Left.Single().Tabs);
        Assert.True(dock.IsShowing("notes"));
        Assert.Empty(restored.Right);
        dock.Open("speech");
        Assert.True(dock.IsShowing("speech"));
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public void The_only_center_tab_can_move_to_either_dock_back_to_empty_center_and_outside()
    {
        var theme = new Avalonia.Themes.Fluent.FluentTheme();
        Application.Current!.Styles.Add(theme);
        var story = new Border();
        var layout = new DockLayout { Center = [DockGroup.Of("story")] };
        var command = new TextBox { Text = "look gate" };
        var dock = new HudDock(new() { ["story"] = new("story", "Story", "", "", PanelShape.Grow, () => story) }, layout, command, () => { });
        var window = new Window { Width = 950, Height = 620, Content = dock };
        void Drag(int x)
        {
            var label = window.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Story");
            var from = label.TranslatePoint(new Point(5, 5), window)!.Value;
            var to = new Point(x, 200);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(from + new Point(0, 30));
            window.MouseMove(to);
            window.MouseUp(to, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        try
        {
            window.Show();
            command.Focus();
            Dispatcher.UIThread.RunJobs();
            Drag(10);
            Assert.Empty(layout.Center);
            Assert.Equal("story", layout.Left.Single().Active);
            Drag(475);
            Assert.Empty(layout.Left);
            Assert.Equal("story", layout.Center.Single().Active);
            Drag(940);
            Assert.Equal("story", layout.Right.Single().Active);
            Drag(990);
            var floating = Assert.Single(window.OwnedWindows);
            Assert.Same(floating, TopLevel.GetTopLevel(story));
            Assert.True(floating.CanResize);
            Assert.False(layout.Floating["story"].PopUp);
            floating.Close();
            Assert.Same(window, TopLevel.GetTopLevel(story));
            Assert.Equal("story", layout.Right.Single().Active);
            dock.ToggleSide(left: false);
            Assert.True(layout.HideRight);
            Assert.Equal("story", layout.Center.Single().Active);
            Assert.Equal("look gate", command.Text);
        }
        finally
        {
            window.Close();
            Application.Current.Styles.Remove(theme);
        }
    }

    [AvaloniaFact]
    public void Floating_story_survives_restart_named_layout_switch_and_reset_without_becoming_a_popup()
    {
        var layout = new DockLayout { Center = [DockGroup.Of("story", "speech")] };
        layout.Close("story");
        layout.Floating["story"] = new FloatBounds { X = -80000, Y = 400, Width = 546, Height = 320, PopUp = true };
        new HudSettings { Layout = layout }.Save("Tavryn");
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Tavryn");
        var view = new HudView(vm);
        var dock = view.Dock;
        var story = Assert.IsType<StoryView>(view.Panels.Single(panel => panel.Id == "story").Content);
        var window = new Window { Content = view, Width = 960, Height = 670 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var floating = Assert.Single(window.OwnedWindows);
            Assert.Same(floating, TopLevel.GetTopLevel(story));
            Assert.False(dock.Layout.Floating["story"].PopUp);
            Assert.NotEqual(-80000, floating.Position.X);
            floating.Width = 610;
            Dispatcher.UIThread.RunJobs();
            var library = new LayoutLibrary(Setup.Folder("story-layouts"));
            library.Save("Watching", dock.Layout);
            dock.SetLayout(DockLayout.Preset("rightdock"));
            Assert.Empty(window.OwnedWindows);
            Assert.Same(window, TopLevel.GetTopLevel(story));
            dock.SetLayout(library.Read()["Watching"]);
            Dispatcher.UIThread.RunJobs();
            floating = Assert.Single(window.OwnedWindows);
            Assert.Equal(610, floating.Width);
            Assert.Same(floating, TopLevel.GetTopLevel(story));
            Click(floating.GetLogicalDescendants().OfType<Button>().Single(button => button.Content is "Dock"));
            Assert.Empty(window.OwnedWindows);
            Assert.Equal(["story", "speech"], dock.Layout.Center.Single().Tabs);
            Assert.True(dock.IsShowing("story"));
            Assert.Same(window, TopLevel.GetTopLevel(story));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Detached_story_keeps_commands_links_and_preferences_and_can_be_recovered_from_panels()
    {
        var theme = new Avalonia.Themes.Fluent.FluentTheme();
        Application.Current!.Styles.Add(theme);
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Ildira");
        vm.Hud.Layout = new DockLayout { Center = [DockGroup.Of("story")] };
        vm.Hud.NewestArrows.Remove("story");
        var window = new MainWindow { DataContext = vm, Width = 950, Height = 700 };
        try
        {
            window.Show();
            vm.CloseLoginOverlayCommand.Execute(null);
            var hud = window.Hud!;
            var story = Assert.IsType<StoryView>(hud.Panels.Single(panel => panel.Id == "story").Content);
            var size = story.TextSize;
            var link = new FeedLinkSegmentViewModel("gate", FeedColors.Text, null, null, "look gate");
            vm.FeedLines.Add(new FeedLineViewModel(string.Empty, [link], FeedColors.Text));
            hud.CommandBox.Text = "loo";
            hud.CommandBox.CaretIndex = 3;
            Dispatcher.UIThread.RunJobs();
            var tab = window.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Story");
            var at = tab.TranslatePoint(new Point(3, 4), window)!.Value;
            for (var i = 0; i < 2; i++)
            {
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
            }

            Dispatcher.UIThread.RunJobs();
            var floating = Assert.Single(window.OwnedWindows);
            Assert.Same(floating, TopLevel.GetTopLevel(story));
            Assert.False(story.HasArrow);
            Assert.Equal(size, story.TextSize);
            floating.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "k" });
            Assert.Equal("look", hud.CommandBox.Text);
            var page = floating.GetVisualDescendants().OfType<StoryPage>().Single();
            var point = page.TranslatePoint(new Point(3, page.Bounds.Height - 6), floating)!.Value;
            floating.MouseDown(point, MouseButton.Right);
            floating.MouseUp(point, MouseButton.Right);
            var menu = Assert.IsType<MenuFlyout>(FlyoutBase.GetAttachedFlyout(floating));
            Assert.Contains(menu.Items.OfType<MenuItem>(), item => item.Header is "look gate");
            menu.Hide();

            void Press(Key key) => floating.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
            Press(Key.Enter);
            Assert.True(string.IsNullOrEmpty(hud.CommandBox.Text));
            Press(Key.Up);
            Assert.Equal("look", hud.CommandBox.Text);
            hud.Dock.Open("unified");
            Assert.True(hud.Dock.IsShowing("unified"));
            hud.Dock.Close("story");
            Assert.Same(floating, TopLevel.GetTopLevel(story));
            Click(hud.GetLogicalDescendants().OfType<Button>().Single(button => button.Content is "Panels"));
            Click(hud.GetLogicalDescendants().OfType<TextBlock>().Single(text => text.Text == "Return to center").FindLogicalAncestorOfType<Button>()!);
            Assert.Empty(window.OwnedWindows);
            Assert.True(hud.Dock.IsShowing("story"));
            Assert.True(hud.Dock.IsOpen("unified"));
            Assert.Same(window, TopLevel.GetTopLevel(story));
            Assert.Equal("look", hud.CommandBox.Text);
        }
        finally
        {
            window.Close();
            Application.Current.Styles.Remove(theme);
        }
    }
}
