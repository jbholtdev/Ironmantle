using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

public class StreamPanelTests
{
    // HudView queues a save on construction. Give each test a fresh profile so disposal cannot change the shared defaults.
    private static MainWindowViewModel FreshCharacter(string name)
    {
        new HudSettings().Save(name);
        var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter(name);
        return vm;
    }

    private static string Text(FeedLineViewModel line) => string.Concat(line.Segments.Select(segment => segment.Text));

    [AvaloniaTheory]
    [InlineData("<pushStream id='thoughts'/>", "<popStream/>")]
    [InlineData("<stream id='thoughts'>", "</stream>")]
    public void Help_and_General_follow_the_thought_stream(string start, string end)
    {
        using var vm = FreshCharacter("Merallis");
        vm.Hud.Layout = new DockLayout { Center = [DockGroup.Of("story")], Right = [DockGroup.Of("thoughts", "notes")] };
        var dock = new HudView(vm).Dock;
        vm.FeedLines.Clear();
        void Send(string channel) => vm.ReceiveText($"{start}<preset id='thought'>[{channel}] Marra thinks, \"Hello.\"</preset>{end}\n");

        Send("Help");
        Send("General");
        Assert.Empty(vm.FeedLines);
        dock.Open("notes");
        Send("Help");
        Send("General");
        dock.Open("thoughts");
        string[] lines = ["[Help] Marra thinks, \"Hello.\"", "[General] Marra thinks, \"Hello.\""];
        Assert.Equal(lines, vm.FeedLines.Select(Text));
        Assert.Equal(lines.Concat(lines), vm.StreamLines("thoughts").Select(Text));
    }

    [AvaloniaFact]
    public void Mentioning_Help_in_ordinary_text_does_not_change_its_destination()
    {
        using var vm = FreshCharacter("Ondris");
        vm.Hud.Layout = new DockLayout { Center = [DockGroup.Of("story")], Right = [DockGroup.Of("thoughts"), DockGroup.Of("speech")] };
        _ = new HudView(vm);
        vm.FeedLines.Clear();
        vm.ReceiveText("[Help] A guide to commands\n<stream id='speech'>Ask on [Help].</stream>\n");
        Assert.Equal("[Help] A guide to commands", Text(Assert.Single(vm.FeedLines)));
        Assert.Equal("Ask on [Help].", Text(Assert.Single(vm.StreamLines("speech"))));
        Assert.Empty(vm.StreamLines("thoughts"));
    }

    private static MenuItem Timestamp(HudView view, string id) =>
        view.Panels.Single(panel => panel.Id == id).SmallOptions!().OfType<MenuItem>().Single(item => item.Header is "Timestamps");

    [AvaloniaTheory]
    [InlineData("thoughts", "thoughts", false)]
    [InlineData("logons", "arrivals", true)]
    [InlineData("death", "deaths", true)]
    public void The_menu_changes_only_new_lines_in_that_panel(string stream, string panel, bool startsOn)
    {
        var defaults = HudSettings.Load(null).TimestampedPanels;
        CheckTimestampToggle(stream, panel, startsOn);
        Assert.Equal(defaults.Order(), HudSettings.Load(null).TimestampedPanels.Order());
    }

    private static void CheckTimestampToggle(string stream, string panel, bool startsOn)
    {
        using var vm = FreshCharacter("Livren");
        vm.Hud.Layout = new DockLayout { Center = [DockGroup.Of("story", "unified", panel)] };
        var view = new HudView(vm);
        vm.FeedLines.Clear();
        vm.StreamLines("unified").Clear();
        var history = vm.StreamLines(panel);
        void Receive() => vm.ReceiveText($"<pushStream id='{stream}'/><preset id='thought'>Message </preset><a exist='7' noun='gate'>gate</a><popStream/>\n");
        Receive();
        var first = Assert.Single(history);
        var menu = Timestamp(view, panel);
        Assert.Equal(MenuItemToggleType.CheckBox, menu.ToggleType);
        Assert.Equal(startsOn, menu.IsChecked);
        menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(!startsOn, Timestamp(view, panel).IsChecked);
        Receive();
        Assert.Same(first, history[0]);
        Assert.Equal(2, history.Count);
        Assert.Equal(["Message gate", "Message gate"], vm.FeedLines.Select(Text));
        Assert.Equal(vm.FeedLines.Select(Text), vm.StreamLines("unified").Select(Text));
        var timed = history[startsOn ? 0 : 1];
        var plain = history[startsOn ? 1 : 0];
        Assert.Equal("Message gate", Text(plain));
        Assert.EndsWith("  Message gate", Text(timed));
        Assert.True(DateTime.TryParse(timed.Segments[0].Text, out _));
        Assert.Equal(vm.FeedLines[startsOn ? 0 : 1].Segments, timed.Segments.Skip(1));
        Assert.Equal("7", Assert.IsType<FeedLinkSegmentViewModel>(timed.Segments[^1]).ObjectId);
        Assert.Same(FeedColors.Link, timed.Segments[1].Foreground);
    }

    [AvaloniaFact]
    public void Each_character_remembers_independent_timestamp_choices()
    {
        using var vm = FreshCharacter("Velna");
        new HudSettings().Save("Adris");
        var view = new HudView(vm);
        foreach (var id in new[] { "speech", "story", "unified", "announce" })
        {
            Assert.DoesNotContain(view.Panels.Single(panel => panel.Id == id).SmallOptions!().OfType<MenuItem>(),
                item => item.Header is "Timestamps");
        }

        Timestamp(view, "thoughts").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Timestamp(view, "deaths").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        vm.ActivateCharacter("Adris");
        Assert.False(Timestamp(view, "thoughts").IsChecked);
        Assert.True(Timestamp(view, "deaths").IsChecked);
        vm.ActivateCharacter("Velna");
        Assert.True(Timestamp(view, "thoughts").IsChecked);
        Assert.True(Timestamp(view, "arrivals").IsChecked);
        Assert.False(Timestamp(view, "deaths").IsChecked);
    }

    [AvaloniaFact]
    public void Turning_on_panel_times_does_not_add_blank_lines_or_change_log_choices()
    {
        var previous = LogSettings.Load();
        try
        {
            var folder = Setup.Folder("stream-times");
            new LogSettings { Folder = folder, On = true, Times = false, Thoughts = false, ThoughtsFile = true }.Save();
            using var vm = FreshCharacter("Vethrin");
            vm.Hud.Layout = new DockLayout { Center = [DockGroup.Of("story", "thoughts", "arrivals")] };
            var view = new HudView(vm);
            Timestamp(view, "thoughts").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            vm.ReceiveText("<pushStream id='thoughts'/>   \n\n[Help] Hello.\n<popStream/>\n<stream id='logons'>Someone arrived.</stream>\n");

            Assert.EndsWith("  [Help] Hello.", Text(Assert.Single(vm.StreamLines("thoughts"))));
            vm.FlushLogs();
            string[] Log(string name) => File.ReadAllLines(StoryLog.PathFor(folder, "Vethrin", name, DateTime.Now, false));
            Assert.DoesNotContain(Log(""), line => line.Contains("[Help] Hello."));
            Assert.Equal("Someone arrived.", Assert.Single(Log(""), line => line.Contains("Someone arrived.")));
            Assert.Equal("[Help] Hello.", Assert.Single(Log("thoughts"), line => line.Contains("[Help] Hello.")));
        }
        finally
        {
            previous.Save();
        }
    }

    [AvaloniaFact]
    public void Old_profiles_get_the_defaults_and_partial_imports_keep_existing_choices()
    {
        AppPaths.WriteWhole(HudSettings.PathFor("Alvina"), """{"StorySize":15}""");
        Assert.Equal(["arrivals", "deaths"], HudSettings.Load("Alvina").TimestampedPanels.Order());
        void Import(object part) => SettingsParts.Apply(
            [new SettingsEntry("layout", "Velwyn", "layout", JsonSerializer.SerializeToElement(part))], "Alvina", null);

        Import(new { TimestampedPanels = new[] { "thoughts", "speech" } });
        Import(new { StorySize = 17 });
        var hud = HudSettings.Load("Alvina");
        Assert.Equal(17, hud.StorySize);
        Assert.Equal(["thoughts"], hud.TimestampedPanels);
        Import(new { TimestampedPanels = Array.Empty<string>() });
        Assert.Empty(HudSettings.Load("Alvina").TimestampedPanels);
    }
}
