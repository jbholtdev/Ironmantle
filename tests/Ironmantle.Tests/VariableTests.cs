using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Models;
using Ironmantle.Views;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Tests;

public class VariableTests
{
    [AvaloniaFact]
    public void The_compact_profile_has_room_for_both_labels_and_the_variable_list()
    {
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Rillven");
        vm.OpenProfileVariablesCommand.Execute(null);
        var profile = new ProfileView { DataContext = vm };
        var window = new Window { Width = 760, Height = 560, Content = profile };
        if (Pictures.Folder is null) window.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var controls = profile.GetVisualDescendants().ToList();
            var page = controls.OfType<VariablesPage>().Single();
            Assert.True(page.IsEffectivelyVisible);
            var list = page.GetVisualDescendants().OfType<ListBox>().Single();
            Assert.True(list.Bounds.Height > 30);
            var longValue = new string('a', 500);
            vm.VariableKey = "$longvalue";
            vm.VariableValue = longValue;
            vm.SaveVariableCommand.Execute(null);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(longValue, CommandVariables.Expand("Rillven", "$longvalue"));
            Assert.True(list.Bounds.Height > 30, $"After saving: {list.Bounds}");
            foreach (var title in new[] { "Aliases", "Variables" })
            {
                var button = controls.OfType<ToggleButton>().Single(item => Equals(item.Content, title));
                var label = button.GetVisualDescendants().OfType<TextBlock>().Single();
                Assert.True(label.Bounds.Width > 0 && label.TextLayout.Width <= label.Bounds.Width + 1);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void Only_whole_tokens_expand_once_and_script_lines_keep_their_dollars()
    {
        CommandVariables.Change("Fenara", "$bag", "Blue Sack");
        CommandVariables.Change("Fenara", "$bag_2", "$bag");
        Assert.Equal("say (Blue Sack), Blue Sack! $bag $bags $bag3 x$bag $bag $23.40 $",
            CommandVariables.Expand("fenara", "say ($BAG), $bag! $bag_2 $bags $bag3 x$bag $$bag $23.40 $$"));
        foreach (var line in new[] { ";e echo $bag", ".sort $bag", "#sort $bag" })
        {
            Assert.Equal(line, CommandVariables.Expand("Fenara", line));
        }
    }

    [Fact]
    public void Concurrent_edits_merge_and_damaged_files_are_not_overwritten()
    {
        const string character = "Glenrin";
        Parallel.For(0, 16, i => CommandVariables.Change(character, $"$key{i}", i.ToString()));
        Assert.Equal(16, CommandVariables.Read(character).Count);
        const string broken = """{"$key":"oops\n;go2 bank"}""";
        var path = CommandVariables.PathFor(character);
        File.WriteAllText(path, broken);
        Assert.Throws<InvalidDataException>(() => CommandVariables.Expand(character, "say $key"));
        Assert.Throws<InvalidDataException>(() => CommandVariables.Change(character, "$key", "replacement"));
        Assert.Equal(broken, File.ReadAllText(path));
    }

    [AvaloniaFact]
    public async Task Editor_and_commands_share_scopes_and_refresh_on_switch()
    {
        using var vm = new MainWindowViewModel([]);
        await vm.SubmitAsync("!im variable $parcel=pack");
        Assert.Contains("Choose a character", Story(vm));
        Assert.False(CommandVariables.Read(null).ContainsKey("$parcel"));
        await vm.SubmitAsync("!IM VARIABLE --GLOBAL $parcel=leather cloak");
        await vm.SubmitAsync("!im variable remove $parcel");
        Assert.Equal("leather cloak", CommandVariables.Expand(null, "$parcel"));

        vm.ActivateCharacter("Irlan");
        vm.OpenProfileVariablesCommand.Execute(null);
        Assert.Equal("Irlan", vm.VariableScope);
        vm.VariableKey = "bad key";
        vm.VariableValue = "first";
        vm.SaveVariableCommand.Execute(null);
        Assert.Contains("name", vm.VariableNote);
        vm.VariableKey = "parcel";
        vm.VariableValue = "first\nsecond";
        vm.SaveVariableCommand.Execute(null);
        Assert.Contains("one line", vm.VariableNote);
        vm.VariableValue = "blue backpack";
        vm.SaveVariableCommand.Execute(null);
        Assert.Equal("Overrides shared", Assert.Single(vm.VariableRows).Note);
        Assert.Equal("blue backpack", CommandVariables.Expand("Irlan", "$parcel"));
        vm.VariableScope = MainWindowViewModel.AllCharacters;
        Assert.Contains("Irlan", vm.VariableRows.Single(row => row.Name == "$parcel").Note);
        vm.VariableScope = "Irlan";
        vm.SelectedVariable = vm.VariableRows.Single();
        vm.RemoveVariableCommand.Execute(null);
        Assert.Equal("leather cloak", CommandVariables.Expand("Irlan", "$parcel"));
        await vm.SubmitAsync("!im variable $PARCEL=blue backpack = large");
        await vm.SubmitAsync("!im variable list");
        Assert.Contains("blue backpack = large", Story(vm));
        Assert.Contains("Overrides shared", Story(vm));
        vm.ActivateCharacter("Jorlen");
        Assert.Equal("Jorlen", vm.VariableScope);
        Assert.Empty(vm.VariableRows);
        Assert.False(vm.HasSelectedVariable);
        Assert.Equal("leather cloak", CommandVariables.Expand("Jorlen", "$parcel"));
        await vm.SubmitAsync("!im variable remove --global $parcel");
        Assert.Equal("$parcel", CommandVariables.Expand("Jorlen", "$parcel"));
        Assert.Equal("blue backpack = large", CommandVariables.Expand("Irlan", "$parcel"));
        await vm.SubmitAsync("!im help");
        Assert.Contains("!im variable", Story(vm));
    }

    [AvaloniaFact]
    public async Task Player_lines_and_aliases_expand_after_routing_but_script_output_does_not()
    {
        using var vm = new MainWindowViewModel([]);
        var link = new GameLink();
        await vm.UseLinkAsync(link, "Merolin", "test", 0);
        await vm.SubmitAsync("!im variable $satchel=teal pack");
        await vm.SubmitAsync(@"!im alias add stowit=put \? in my $satchel\r;e echo $satchel");
        await vm.SubmitAsync("!im variable $satchel=green pack");
        await vm.SubmitAsync("stowit stone");
        await vm.SubmitAsync(";e echo $satchel");
        await ((IScriptHost)vm).SendAsync("look in $satchel");
        await vm.SubmitAsync("!im variable $again=stowit");
        await vm.SubmitAsync("$again stone");
        await vm.SubmitAsync("!im variable $next=$satchel");
        await vm.PressAsync("look in $next");
        foreach (var danger in new[] { ";go2 bank", "!im all stand", ".sort", "#sort" })
        {
            await vm.SubmitAsync("!im variable $danger=" + danger);
            await vm.SubmitAsync("$danger");
        }

        Assert.Equal(["put stone in my green pack", ";e echo $satchel", ";e echo $satchel", "look in $satchel",
            "stowit stone", "look in $satchel"], link.Sent);
    }

    [Fact]
    public void Older_group_messages_are_player_commands()
    {
        const string legacy = """{"Command":{"From":"Oruna","To":["guest"],"Text":"say $packet"}}""";
        Assert.True(JsonSerializer.Deserialize<GroupMessage>(legacy)!.Command!.PlayerCommand);
    }

    [AvaloniaFact]
    public async Task Typed_and_CSharp_script_output_stays_literal_when_routed_to_self()
    {
        using var vm = new MainWindowViewModel([]);
        var link = new GameLink();
        await vm.UseLinkAsync(link, "Vellira", "test", 0);
        await vm.SubmitAsync("!im variable $packet=redbag");
        var wasOn = vm.CSharpScriptsOn;
        try
        {
            TypedScripts.Save("literalroute", "", "PUT say $packet\nPUT !im Vellira say $packet");
            await vm.SubmitAsync(".literalroute");
            await UntilAsync(() => !vm.HasTypedScript);
            vm.CSharpScriptsOn = true;
            AppPaths.WriteWhole(CSharpScripts.PathFor("literalroute"),
                """await Game.Send("say $packet"); await Game.Send("!im Vellira say $packet");""");
            await vm.SubmitAsync("#literalroute");
            await UntilAsync(() => link.Sent.Count >= 4);
            await vm.SubmitAsync("!im Vellira say $packet");
            Assert.Equal(["say $packet", "say $packet", "say $packet", "say $packet", "say redbag"], link.Sent);
        }
        finally
        {
            vm.CSharpScriptsOn = wasOn;
            File.Delete(TypedScripts.PathFor("literalroute"));
            File.Delete(CSharpScripts.PathFor("literalroute"));
        }
    }

    [AvaloniaFact]
    public async Task Each_window_expands_the_original_group_template_and_its_own_alias()
    {
        using var leader = new MainWindowViewModel([]);
        using var other = new MainWindowViewModel([]);
        var here = new GameLink();
        var there = new GameLink();
        await leader.UseLinkAsync(here, "Yariel", "test", 0);
        await other.UseLinkAsync(there, "Torvin", "test", 0);
        await UntilAsync(() => leader.GroupMembers.Any(member => member.Name == "Torvin"));
        leader.ReceiveText("<prompt>&gt;</prompt>\n");
        here.Sent.Clear(); // Initial look and info.
        await leader.SubmitAsync("!IM VARIABLE --global $container=cloak");
        await leader.SubmitAsync("!im variable $container=blue backpack");
        await leader.SubmitAsync("!im group join gatherers");
        await leader.SubmitAsync("!im group join gatherers Torvin");
        await leader.SubmitAsync("!im @gatherers put item in my $container");
        await UntilAsync(() => there.Sent.Count > 0);
        Assert.Equal("put item in my blue backpack", Assert.Single(here.Sent));
        Assert.Equal("put item in my cloak", Assert.Single(there.Sent));
        Assert.Contains("from Yariel: put item in my $container", Story(other));

        await other.SubmitAsync("!im variable $container=red pack");
        await leader.SubmitAsync("!im alias add storeall=!im all stowgem $container");
        await leader.SubmitAsync(@"!im alias add stowgem=put gem in \?");
        await other.SubmitAsync(@"!im alias add stowgem=drop gem in \?");
        await leader.SubmitAsync("storeall");
        await leader.SubmitAsync("!im others close $container");
        await leader.SubmitAsync("!im Torvin open $container");
        await leader.SubmitAsync("!im current search $container");
        leader.ReceiveText("You are leading Torvin.\n<prompt>&gt;</prompt>\n");
        await other.SubmitAsync("!im alias add bounce=!im all look");
        await leader.SubmitAsync("!im Torvin bounce");
        await UntilAsync(() => Story(other).Contains("cannot itself be an !im"));
        Assert.Equal(["put item in my blue backpack", "put gem in blue backpack", "group"], here.Sent);
        Assert.Equal(["put item in my cloak", "drop gem in red pack", "close red pack", "open red pack", "search red pack"], there.Sent);
        // Both kinds of input wait for the same GROUP answer. Each keeps its own origin.
        here.Sent.Clear();
        there.Sent.Clear();
        var script = (IScriptHost)leader;
        await script.SendAsync("!im @gatherers stowgem $container");
        await script.SendAsync("!im Torvin open $container");
        await script.SendAsync("!im currentall check $container");
        await leader.SubmitAsync("!im currentall inspect $container");
        leader.ReceiveText("You are leading Torvin.\n<prompt>&gt;</prompt>\n");
        await UntilAsync(() => there.Sent.Count >= 4);
        Assert.Equal(["put gem in $container", "group", "check $container", "inspect blue backpack"], here.Sent);
        Assert.Equal(["drop gem in $container", "open $container", "check $container", "inspect red pack"], there.Sent);

        await other.SubmitAsync("!im variable remove $container");
        Assert.Equal("cloak", CommandVariables.Expand("Torvin", "$container"));
        await leader.SubmitAsync("!im variable --global remove $container");
    }

    private static string Story(MainWindowViewModel vm) =>
        string.Join('\n', vm.FeedLines.SelectMany(line => line.Segments).Select(segment => segment.Text));

    private static async Task UntilAsync(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(50);
        Assert.True(done());
    }

    private sealed class GameLink : IGameLink
    {
        public bool IsConnected => true;
        public List<string> Sent { get; } = [];
        public event Action<string>? ChunkReceived { add { } remove { } }
        public event Action<string>? StatusChanged { add { } remove { } }
        public event Action? Disconnected { add { } remove { } }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task SendCommandAsync(string command, CancellationToken cancellationToken = default)
        {
            Sent.Add(command);
            return Task.CompletedTask;
        }
    }
}
