using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

public class UiScaleTests
{
    [Theory]
    [InlineData("{}", 100)]
    [InlineData("""{"UiScale":0}""", 75)]
    [InlineData("""{"UiScale":2147483647}""", 150)]
    [InlineData("""{"UiScale":119}""", 120)]
    [InlineData("""{"UiScale":null}""", 100)]
    [InlineData("""{"UiScale":"bad"}""", 100)]
    [InlineData("""{"UiScale":{},"Notes":"kept"}""", 100)]
    public void Old_or_bad_settings_are_safe(string json, int expected)
    {
        var hud = JsonSerializer.Deserialize<HudSettings>(json)!.Repair();
        Assert.Equal(expected, hud.UiScale);
        if (json.Contains("Notes")) Assert.Equal("kept", hud.Notes);
        Assert.DoesNotContain("UiScale", JsonSerializer.Serialize(hud.Layout));
    }

    private static Button ButtonIn(Control parent, string label) =>
        parent.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == label);

    private static UiScaleControl ScaleIn(Control parent) => parent.GetLogicalDescendants().OfType<UiScaleControl>().Single();

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public void Controls_follow_the_character_and_never_edit_the_shared_default()
    {
        using var vm = new MainWindowViewModel([]);
        var view = new HudView(vm);
        var page = new GameSettingsPage { DataContext = vm };
        var overlay = new Border { Child = page, Background = Ironmantle.Controls.HudTheme.Ground, Padding = new Thickness(18) };
        var window = new Window { Content = new Panel { Children = { view, overlay } }, Width = 760, Height = 560 };
        window.Show();
        try
        {
            var game = ScaleIn(page);
            Assert.All(game.Children.OfType<Button>(), button => Assert.False(button.IsEnabled));
            vm.SetUiScale(130);
            Assert.Equal(100, vm.Hud.UiScale);
            vm.ActivateCharacter("Faelith");
            vm.Hud.StorySize = 18;
            Click(ButtonIn(view, "Panels"));
            Click(ButtonIn(ScaleIn(view), "+"));
            Assert.Contains(game.Children.OfType<TextBlock>(), t => t.Text == "105%");
            Click(ButtonIn(game, "+"));
            Assert.Contains(ScaleIn(view).Children.OfType<TextBlock>(), t => t.Text == "110%");
            Assert.Equal("For Faelith only", vm.UiScaleScope);
            if (Pictures.Folder is { } review)
            {
                Dispatcher.UIThread.RunJobs();
                window.CaptureRenderedFrame()!.Save(Path.Combine(review, "settings.png"));
            }
            vm.ActivateCharacter("Bromlin");
            Assert.Equal(100, vm.UiScale);
            Click(ButtonIn(game, "−"));
            Assert.Equal(95, vm.Hud.UiScale);
            vm.ActivateCharacter("Faelith");
            Assert.Equal(110, vm.UiScale);
            Assert.Equal(18, vm.Hud.StorySize);
            using var other = new MainWindowViewModel(["--character", "Bromlin"]);
            Assert.Equal(95, other.UiScale);
            vm.SetUiScale(200);
            Assert.False(ButtonIn(game, "+").IsEnabled);
            Click(ButtonIn(game, "100%"));
            Assert.Equal(100, vm.UiScale);
            vm.SetUiScale(50);
            Assert.False(ButtonIn(ScaleIn(view), "−").IsEnabled);
            Assert.Equal(95, other.UiScale);
            vm.ActivateCharacter("Bromlin");
            using var reopened = new MainWindowViewModel(["--character", "Faelith"]);
            Assert.Equal(75, reopened.UiScale);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Switching_layouts_on_a_small_screen_keeps_both_the_saved_widths_and_the_character_scale()
    {
        using var vm = new MainWindowViewModel(["--character", "Thimble"]);
        vm.SetUiScale(150);
        vm.Hud.LayoutName = LayoutLibrary.Shared.Save("Camp", vm.Hud.Layout);
        var layout = DockLayout.Preset("twodocks");
        layout.RightWidth = 380;
        var name = LayoutLibrary.Shared.Save("Mountain", layout);
        var view = new HudView(vm);
        var window = new Window { Content = view, Width = 760, Height = 560 };
        window.Show();
        try
        {
            Click(ButtonIn(view, "Panels"));
            var options = view.GetLogicalDescendants().OfType<Button>().Single(button => button.Content is string label && label.StartsWith("Layout  "));
            var flyout = Assert.IsType<MenuFlyout>(options.Flyout);
            flyout.Items.OfType<MenuItem>().Single(item => item.Header as string == name).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(name, vm.Hud.LayoutName);
            Assert.Equal(150, vm.UiScale);
            Assert.Equal(JsonSerializer.Serialize(layout), JsonSerializer.Serialize(vm.Hud.Layout));
            Assert.True(view.Dock.ColumnDefinitions[^1].ActualWidth < layout.RightWidth);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(760, 560, 1)]
    [InlineData(1200, 1000, 1)]
    [InlineData(950, 700, 1.25)]
    public void Scaling_preserves_geometry_and_pointer_targets(int width, int height, double hostScale)
    {
        var theme = Pictures.Folder is null ? new Avalonia.Themes.Fluent.FluentTheme() : null;
        if (theme is not null) Application.Current!.Styles.Add(theme);
        using var vm = new MainWindowViewModel(["--character", "Thistledawn" + width]);
        vm.Hud.Layout = DockLayout.Preset("twodocks");
        var view = new HudView(vm);
        // Headless runs at 96 DPI. Exercise an additional fractional transform around the HUD.
        var host = new LayoutTransformControl { Child = view, LayoutTransform = new ScaleTransform(hostScale, hostScale) };
        var window = new Window { Content = host, Width = width, Height = height };
        window.Show();
        void Press(Button button)
        {
            var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
            Assert.True(new Rect(window.ClientSize).Contains(point), $"{button.Content} at {point}");
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        try
        {
            view.Dock.PopUp("notes");
            Dispatcher.UIThread.RunJobs();
            var floating = Assert.Single(window.OwnedWindows);
            var geometry = (window.ClientSize, floating.ClientSize, floating.Position);
            var before = JsonSerializer.Serialize(vm.Hud.Layout);
            vm.SetUiScale(150);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(geometry, (window.ClientSize, floating.ClientSize, floating.Position));
            Assert.Equal(before, JsonSerializer.Serialize(vm.Hud.Layout));
            var frame = Assert.IsType<LayoutTransformControl>(floating.Content);
            Assert.Equal(1.5, Assert.IsType<ScaleTransform>(frame.LayoutTransform).ScaleX);
            Assert.InRange(view.Dock.Bounds.Width, width / hostScale / 1.5 - 1, width / hostScale / 1.5 + 1);
            Assert.True(view.CommandBox.Bounds.Width > 300, $"Command width {view.CommandBox.Bounds.Width}");
            Assert.All(view.Dock.Children.OfType<ScrollViewer>(), side => Assert.Equal(0, side.Offset.Y));
            Assert.InRange(ButtonIn(view, "Menu").TranslatePoint(default, window)!.Value.X, 0, width - 20);
            if (Pictures.Folder is { } folder)
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                window.CaptureRenderedFrame()!.Save(Path.Combine(folder, $"hud-{width}.png"));
            }
            Press(ButtonIn(view, "Panels"));
            if (Pictures.Folder is { } shots) window.CaptureRenderedFrame()!.Save(Path.Combine(shots, $"picker-{width}.png"));
            Press(ButtonIn(ScaleIn(view), "−"));
            Assert.Equal(145, vm.UiScale);
            Press(ButtonIn(ScaleIn(view), "100%"));
            Assert.Equal(100, vm.UiScale);
            Assert.Equal(width / hostScale, view.Dock.Bounds.Width);
            Assert.Equal(before, JsonSerializer.Serialize(vm.Hud.Layout));
            Assert.Equal(vm.Hud.Layout.LeftWidth, view.Dock.ColumnDefinitions[0].ActualWidth);
        }
        finally
        {
            view.Dock.CloseWindows();
            window.Close();
            if (theme is not null) Application.Current!.Styles.Remove(theme);
        }
    }
}
