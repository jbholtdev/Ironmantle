using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

public class LayoutTests
{
    private static DockLayout Reading() => new()
    {
        Left = [DockGroup.Sized(132, "map", "room"), DockGroup.Of("notes")],
        Center =
        [
            new DockGroup { Tabs = ["thoughts", "story", "script:away"], Active = "story", Share = 2 },
            new DockGroup { Tabs = ["xp"], Active = "xp", Beside = true, Shut = true }
        ],
        Right = [DockGroup.Of("bounty")],
        LeftWidth = 243, RightWidth = 333, HideRight = true,
        Floating = { ["script:absent"] = new FloatBounds { X = -450, Y = 82, Width = 305, Height = 231, PopUp = true } },
        Closed = { ["loot"] = new ClosedPlace { With = ["map", "room"], At = 1, Tab = 1, Height = 132, Leads = true } }
    };

    [Fact]
    public void A_layout_file_only_contains_its_snapshot_and_metadata_and_imports_as_an_independent_copy()
    {
        var folder = Setup.Folder("layouts");
        var library = new LayoutLibrary(folder);
        var path = Path.Combine(folder, "exchange.json");
        var original = Reading();
        var before = JsonSerializer.Serialize(original);
        library.Save("Reading", original);
        library.Export(path, "reading", original);
        var json = File.ReadAllText(path);
        var fields = JsonNode.Parse(json)!.AsObject();
        Assert.Equal(["Format", "Version", "Name", "Layout"], fields.Select(pair => pair.Key));
        Assert.Equal(before, JsonSerializer.Serialize(fields["Layout"]!.Deserialize<DockLayout>()));

        original.Center[0].Tabs.Clear();
        original.Floating.Clear();
        original.Closed["loot"].With.Clear();
        Assert.Equal("reading (2)", library.Import(path));
        Assert.Equal("reading (3)", library.Import(path));
        Assert.Equal(json, File.ReadAllText(path));
        var saved = library.Read();
        Assert.Equal(3, saved.Count);
        Assert.All(saved.Values, layout => Assert.Equal(before, JsonSerializer.Serialize(layout)));
        saved["Reading"].Closed["loot"].With.Clear();
        Assert.Equal(before, JsonSerializer.Serialize(saved["reading (2)"]));
        Assert.Throws<IOException>(() => library.Export(Path.Combine(folder, "layouts.json"), "Bad", Reading()));
        Assert.Throws<IOException>(() => library.Import(Path.Combine(folder, "layouts.json")));
        Assert.Equal(3, library.Read().Count);
    }

    [Fact]
    public void Saving_a_column_stack_keeps_the_library_readable_in_older_windows()
    {
        var folder = Setup.Folder("shared-stacks");
        var library = new LayoutLibrary(folder);
        var path = Path.Combine(folder, "layouts.json");
        var stack = Reading();
        stack.Center.Insert(1, new DockGroup { Tabs = ["battle"], Active = "battle", Below = true, StackShare = 240 });
        library.Save("Original", Reading());
        var old = File.ReadAllText(path);
        Assert.Equal("Original (2)", library.Save("Original", stack));
        Assert.Equal(old, File.ReadAllText(path));
        var exported = Path.Combine(folder, "stack.json");
        library.Export(exported, "Original", stack);
        Assert.Equal("Original (3)", library.Import(exported));
        Assert.Throws<IOException>(() => library.Export(Path.Combine(folder, "layouts-stacked.json"), "Invalid", stack));
        library.Save("Another", Reading());
        var layouts = library.Read();
        Assert.Equal(4, layouts.Count);
        Assert.True(layouts["Original (2)"].Center[1].Below);
        Assert.Equal(240, layouts["Original (3)"].Center[1].StackShare);
        Assert.DoesNotContain("StackShare", File.ReadAllText(path));
        stack.Center[1].StackShare = -4;
        Assert.Throws<InvalidDataException>(() => library.Save("Invalid", stack));
    }

    [Fact]
    public async Task Simultaneous_saves_preserve_every_window_including_name_conflicts()
    {
        var folder = Setup.Folder("layouts");
        var names = await Task.WhenAll(Enumerable.Range(1, 12).Select(i => Task.Run(() =>
        {
            var layout = Reading();
            layout.RightWidth = 250 + i;
            return new LayoutLibrary(folder).Save("Hunting", layout);
        })));

        var saved = new LayoutLibrary(folder).Read();
        Assert.Equal(12, saved.Count);
        for (var i = 0; i < names.Length; i++)
        {
            Assert.Equal(251 + i, saved[names[i]].RightWidth);
        }
    }

    [Fact]
    public void Invalid_files_leave_the_library_and_source_untouched()
    {
        var folder = Setup.Folder("layouts");
        var library = new LayoutLibrary(folder);
        library.Save("Reading", Reading());
        var path = Path.Combine(folder, "exchange.json");
        library.Export(path, "New", Reading());
        var good = File.ReadAllText(path);
        var index = Path.Combine(folder, "layouts.json");
        var before = File.ReadAllText(index);

        void Refuse(string bad)
        {
            File.WriteAllText(path, bad);
            var exception = Record.Exception(() => library.Import(path));
            Assert.True(exception is InvalidDataException or JsonException, exception?.Message ?? "Accepted a broken layout");
            Assert.Equal(before, File.ReadAllText(index));
            Assert.Equal(bad, File.ReadAllText(path));
        }

        Refuse("{");
        Refuse(JsonSerializer.Serialize(new HudSettings()));
        foreach (var change in new Action<JsonNode>[]
        {
            file => file["Version"] = 82,
            file => file["Name"] = "  ",
            file => file["Layout"] = null,
            file => file["Layout"]!["Center"] = null,
            file => file["Layout"]!["Center"]![0] = null,
            file => file["Layout"]!["Center"]![0]!["Tabs"] = new JsonArray("map", "story"),
            file => file["Layout"]!["Center"]![0]!["Share"] = 0,
            file => file["Layout"]!["LeftWidth"] = -130,
            file => file["Layout"]!["Right"]![0]!["Height"] = 1e40,
            file => file["Layout"]!["Closed"]!["loot"]!["With"] = null,
            file => file["Layout"]!["Floating"]!["script:absent"]!["Width"] = 0,
            file => file["Layout"]!["Floating"]!["story"] = file["Layout"]!["Floating"]!["script:absent"]!.DeepClone(),
            file => file["Layout"]!["Center"] = new JsonArray(),
            file => file["Layout"]!["Notes"] = "private"
        })
        {
            var file = JsonNode.Parse(good)!;
            change(file);
            Refuse(file.ToJsonString());
        }

        File.WriteAllText(index, "{");
        Assert.Throws<JsonException>(() => library.Save("Do not replace", Reading()));
        Assert.Equal("{", File.ReadAllText(index));
    }

    [Fact]
    public void A_legacy_HUD_keeps_its_layout_and_its_other_settings()
    {
        var path = HudSettings.PathFor("Merra");
        AppPaths.WriteWhole(path, """{"Layout":{"LeftWidth":299,"Center":[{"Tabs":["story","loot"],"Active":"loot"}]},"Notes":"Stone arch"}""");
        var hud = HudSettings.Load("Merra");
        Assert.Null(hud.LayoutName);
        Assert.Equal(299, hud.Layout.LeftWidth);
        Assert.Equal("loot", hud.Layout.Center.Single().Active);
        Assert.Equal("Stone arch", hud.Notes);
    }

    [AvaloniaFact]
    public void A_full_settings_transfer_replaces_the_arrangement_but_keeps_the_local_library()
    {
        var hud = new HudSettings { Layout = Reading(), Notes = "Remember the tower" };
        hud.LayoutName = LayoutLibrary.Shared.Save("Tower", hud.Layout);
        hud.Save("Dalya");
        var incoming = new { Layout = DockLayout.Preset("twodocks"), StorySize = 19, LayoutName = "Foreign" };
        SettingsParts.Apply([new SettingsEntry("layout", "Marven", "layout", JsonSerializer.SerializeToElement(incoming))], "Dalya", null);
        var loaded = HudSettings.Load("Dalya");
        Assert.Null(loaded.LayoutName);
        Assert.Equal(19, loaded.StorySize);
        Assert.Equal("Remember the tower", loaded.Notes);
        Assert.Equal(JsonSerializer.Serialize(incoming.Layout), JsonSerializer.Serialize(loaded.Layout));
        Assert.Equal(JsonSerializer.Serialize(Reading()), JsonSerializer.Serialize(LayoutLibrary.Shared.Read()["Tower"]));
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static MenuItem Option(HudView view, string name)
    {
        var button = view.GetLogicalDescendants().OfType<Button>().Single(button => button.Content is string label && label.StartsWith("Layout  "));
        return Assert.IsType<MenuFlyout>(button.Flyout).Items.OfType<MenuItem>().Single(item => item.Header as string == name);
    }

    [AvaloniaFact]
    public void Panels_refreshes_names_and_switches_A_B_A_while_each_character_keeps_their_own_changes()
    {
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Ravelle");
        vm.Hud.Notes = "Find the moon gate";
        vm.Hud.StorySize = 18;
        vm.Hud.Layout = Reading();
        vm.Hud.LayoutName = LayoutLibrary.Shared.Save("Library", vm.Hud.Layout);
        var view = new HudView(vm);
        var panels = view.GetLogicalDescendants().OfType<Button>().Single(b => b.Content is "Panels");
        Click(panels);
        Assert.True(Option(view, "Library").IsChecked);
        Assert.Contains(Option(view, "Export...").Items.OfType<MenuItem>(), item => item.Header is "Library");
        Click(panels);

        var other = new HudSettings { LayoutName = "Travelling", Layout = DockLayout.Preset("rightdock"), Notes = "Look north" };
        new LayoutLibrary(AppPaths.Root).Save(other.LayoutName, other.Layout);
        other.Save("Valden");
        Click(panels);
        Option(view, "Travelling").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal("Travelling", vm.Hud.LayoutName);
        Assert.Same(vm.Hud.Layout, view.Dock.Layout);
        Assert.Equal(JsonSerializer.Serialize(other.Layout), JsonSerializer.Serialize(view.Dock.Layout));
        Option(view, "Library").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal("Library", vm.Hud.LayoutName);
        Assert.Equal(JsonSerializer.Serialize(Reading()), JsonSerializer.Serialize(view.Dock.Layout));
        Assert.True(view.Dock.IsShowing("story"));
        Assert.False(view.Dock.IsOpen("script:away"));
        view.Dock.ToggleSide(left: true);
        vm.ActivateCharacter("Valden");
        Assert.Equal("Travelling", vm.Hud.LayoutName);
        Assert.Equal("Look north", vm.Hud.Notes);
        Assert.False(vm.Hud.Layout.HideLeft);
        var again = HudSettings.Load("Ravelle");
        Assert.Equal("Library", again.LayoutName);
        Assert.Equal("Find the moon gate", again.Notes);
        Assert.Equal(18, again.StorySize);
        Assert.True(again.Layout.HideLeft);
        Assert.False(LayoutLibrary.Shared.Read()["Library"].HideLeft);
    }

    [AvaloniaFact]
    public void Save_as_can_be_cancelled_and_a_successful_save_marks_the_menu_and_survives_relaunch()
    {
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Nerys");
        var view = new HudView(vm);
        var window = new Window { Content = view, Width = 900, Height = 700 };
        window.Show();
        try
        {
            Click(view.GetLogicalDescendants().OfType<Button>().Single(b => b.Content is "Panels"));
            void Name(string title, string action)
            {
                Option(view, "Save as...").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var dialog = Assert.Single(window.OwnedWindows);
                var save = dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content is "Save");
                Assert.False(save.IsEnabled);
                dialog.GetLogicalDescendants().OfType<TextBox>().Single().Text = title;
                Dispatcher.UIThread.RunJobs();
                Assert.True(save.IsEnabled);
                Click(dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == action));
                Dispatcher.UIThread.RunJobs();
            }

            Name("Cancelled", "Cancel");
            Assert.Null(vm.Hud.LayoutName);
            Assert.DoesNotContain("Cancelled", LayoutLibrary.Shared.Read().Keys);
            Name("  Exploring  ", "Save");
            Assert.True(Option(view, "Exploring").IsChecked);
            vm.ActivateCharacter("Mithry");
            Assert.Equal("Exploring", HudSettings.Load("Nerys").LayoutName);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Cancel_preserves_unsaved_changes_and_switching_keeps_a_live_script_panel()
    {
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Alvea");
        var script = new ScriptPanel("trail", "Trail", "scout", (_, _) => { });
        Assert.IsAssignableFrom<ICollection<ScriptPanel>>(vm.ScriptPanels).Add(script);
        var view = new HudView(vm);
        var window = new Window { Content = view, Width = 1000, Height = 750 };
        window.Show();
        try
        {
            var target = LayoutLibrary.Shared.Save("Camping", Reading());
            Click(view.GetLogicalDescendants().OfType<Button>().Single(b => b.Content is "Panels"));
            var before = JsonSerializer.Serialize(vm.Hud.Layout);
            Option(view, target).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.IsType<Question>(Assert.Single(window.OwnedWindows)).Close(false);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(vm.Hud.LayoutName);
            Assert.Equal(before, JsonSerializer.Serialize(vm.Hud.Layout));
            Option(view, target).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.IsType<Question>(Assert.Single(window.OwnedWindows)).Close(true);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(target, vm.Hud.LayoutName);
            Assert.True(view.Dock.IsOpen(script.Id));
            Assert.False(LayoutLibrary.Shared.Read()[target].Contains(script.Id));
        }
        finally
        {
            window.Close();
        }
    }
}
