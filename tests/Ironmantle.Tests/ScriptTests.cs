using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Ironmantle.Scripting;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

/// <summary>Runs real scripts in a real host process.</summary>
public class ScriptTests
{
    private sealed class Host : IDisposable
    {
        private readonly ConcurrentQueue<FromHost> _heard = [];
        private readonly ScriptHostProcess _process;
        private int _last;

        public Host(string? lichData = null) => _process = new ScriptHostProcess(_heard.Enqueue, why => Ended = why, lichData);

        public string? Ended { get; private set; }

        public IEnumerable<string> Echoes => _heard.Where(message => message.Say == "echo").Select(message => message.Text);

        public int Sent => _heard.Count(message => message.Say == "send");

        public void Tell(ToHost message) => _process.Tell(message);

        public void Feed(Snapshot? state, params string[] lines) => Tell(new ToHost { Do = "feed", State = state, Lines = [.. lines], Raw = string.Concat(lines.Select(line => $"<b>{line}</b>\r\n")), Prompt = true });

        public int Start(string code, string name = "test", params string[] args)
        {
            Tell(new ToHost { Do = "start", Id = ++_last, Name = name, Code = code, Args = args });
            return _last;
        }

        public async Task<FromHost> HearAsync(Func<FromHost, bool> which, double seconds = 15)
        {
            for (var watch = Stopwatch.StartNew(); watch.Elapsed.TotalSeconds < seconds && Ended is null; await Task.Delay(20))
            {
                if (_heard.FirstOrDefault(which) is { } found)
                {
                    return found;
                }
            }

            throw new TimeoutException($"Not heard. Ended: {Ended ?? "no"}. Heard: {string.Join(" | ", _heard.Select(message => $"{message.Say} {message.Id} {message.Text}"))}");
        }

        public Task<FromHost> EndAsync(int script) => HearAsync(message => message.Say == "ended" && message.Id == script);

        public Task<FromHost> EchoAsync(string text) => HearAsync(message => message.Say == "echo" && message.Text == text);

        public async Task<string> RunAsync(string code)
        {
            var end = await EndAsync(Start(code));
            Assert.False(end.Failed, end.Text);
            return string.Join("\n", Echoes);
        }

        public void Dispose() => _process.Dispose();
    }

    private static Snapshot Here => new()
    {
        Character = "Ann",
        Vitals = new() { ["health"] = new(80, "120/150") },
        Conditions = ["KNEELING"],
        Right = new("1", "sword", "steel sword"),
        KnownSpells = [108],
        RoomId = "7120",
        RoomTitle = "Town Square",
        Creatures = [new("5", "big ugly kobold", "", 10, 40, ["hostile"], true, true), new("6", "grey wolf", "dead", 0, 0, [], true, false)],
        People = [new("-7", "Bob", ["STUNNED"])],
        Loot = [new("8", "ruby", "uncut ruby"), new("9", "stick", "plain stick")],
        Group = [new("Bob", 50, 100, "7120", ["STUNNED"])]
    };

    [Fact]
    public async Task Bundled_invdb_opens_without_a_personal_install_or_game_commands()
    {
        var file = Assert.Single(CSharpScripts.List(), item => item.Display == "#invdb");
        Assert.Equal(CSharpScripts.BundledInvDb, file.Path);
        Assert.Equal(file.Path, CSharpScripts.Find("InvDB"));
        using var host = new Host(Setup.Folder("empty-lich-data"));
        host.Feed(Here);
        var id = host.Start(File.ReadAllText(file.Path), "invdb", "katana");
        var opened = await host.HearAsync(m => m.Id == id && (m.Act == "open" || m.Say == "ended"));
        Assert.False(opened.Failed, opened.Text);
        Assert.Equal("InvDB", opened.Text);
        Assert.Equal(0, host.Sent);
    }

    [AvaloniaFact]
    public void Editing_invdb_makes_a_personal_override_and_deleting_it_restores_the_bundle()
    {
        using var vm = new MainWindowViewModel([]);
        vm.ShowTypedScriptsCommand.Execute(null);
        vm.SelectedTypedScript = Assert.Single(CSharpScripts.List(), item => item.Display == "#invdb");
        Assert.False(vm.CanDeleteTypedScript);
        var personal = CSharpScripts.PathFor("invdb");
        Assert.False(File.Exists(personal));
        string? edited = null;
        vm.EditorRequested += path => edited = path;
        try
        {
            vm.EditScriptCommand.Execute(null);
            Assert.Equal(personal, edited);
            Assert.Equal(File.ReadAllText(CSharpScripts.BundledInvDb), File.ReadAllText(personal));
            Assert.True(vm.CanDeleteTypedScript);
            Assert.Equal(personal, CSharpScripts.Find("invdb"));
            Assert.Equal(personal, Assert.Single(CSharpScripts.List(), item => item.Display == "#invdb").Path);
            vm.DeleteTypedScriptCommand.Execute(null);
            Assert.Equal(CSharpScripts.BundledInvDb, CSharpScripts.Find("invdb"));
        }
        finally
        {
            File.Delete(personal);
        }
    }

    [Fact]
    public async Task Scripts_see_the_character_the_room_and_the_objects_in_it()
    {
        using var host = new Host();
        host.Feed(Here);
        Assert.Equal(
            "Ann 120/150 True sword #1 True Town Square\nbig ugly kobold:kobold:10\nBob True True\nruby,stick False\n#8",
            await host.RunAsync("""
                Echo($"{Me.Name} {Me.Health}/{Me.MaxHealth} {Me.IsKneeling} {Me.RightHand.Noun} {GameObj.RightHand.Ref} {Me.Knows(108)} {Room.Title}");
                foreach (var foe in GameObj.Targets) Echo($"{foe}:{foe.Noun}:{foe.Health}");
                Echo($"{GameObj.Pcs[0]} {GameObj.Pcs[0].IsStunned} {Group.Find("bob").IsHere}");
                Echo(string.Join(",", Room.Loot.Select(item => item.Noun)) + " " + (Me.LeftHand != null));
                Echo(GameObj.Find("ruby").Ref);
                """));
    }

    [Fact]
    public async Task Scripts_send_and_wait_for_the_answer()
    {
        using var host = new Host();
        host.Feed(Here, "An old line about a sword.");
        var id = host.Start("""
            var answer = await Game.Ask("look", "sword");
            Echo("got " + answer);
            Echo("none " + (await Game.WaitFor("never", 0.2) == null));
            var match = await Game.WaitFor(new Regex(@"(\d+) coins"));
            Echo(match.Groups[1].Value + args[0]);
            Echo(await Game.NextXml());
            """, args: "!");
        await host.HearAsync(message => message is { Say: "send", Text: "look" });
        host.Feed(null, "You see a sword.");
        await host.EchoAsync("none True");
        host.Feed(null, "You have 25 coins.");
        await host.EchoAsync("25!");
        await Task.Delay(100);
        host.Feed(null, "Bold.");
        Assert.False((await host.EndAsync(id)).Failed);
        Assert.Equal(["got You see a sword.", "none True", "25!", "<b>Bold.</b>"], host.Echoes);
    }

    [Theory]
    [InlineData("while (true) { }", true)]
    [InlineData("await Pause(0.05); while (true) { }", true)]
    [InlineData("_ = Start(async () => { await Pause(0.05); while (true) { } }); await Pause(60);", true)]
    [InlineData("while (Me.Health < 1000) { }", false)]
    [InlineData("await Game.WaitFor(\"never\");", false)]
    [InlineData("while (true) { try { await Pause(1); } catch (Exception) { } }", true)]
    [InlineData("System.Threading.Thread.Sleep(60000);", true)]
    public async Task Any_script_can_be_stopped_and_the_others_go_on(string code, bool forced)
    {
        using var host = new Host();
        host.Feed(Here);
        var other = host.Start("while (true) { Echo(await Game.NextLine()); }", "other");
        var bad = host.Start(code, "bad");
        await host.HearAsync(message => message.Say == "started" && message.Id == bad);
        await host.HearAsync(message => message.Say == "started" && message.Id == other);
        await Task.Delay(300);
        host.Tell(new ToHost { Do = "stop", Id = bad });
        var end = await host.EndAsync(bad);
        Assert.False(end.Failed, end.Text);
        Assert.Equal(forced, end.Forced);
        host.Feed(null, "Still here.");
        await host.EchoAsync("Still here.");
    }

    [Fact]
    public async Task Breaking_off_a_script_after_it_waited_leaves_the_others_running()
    {
        using var host = new Host();
        var bad = host.Start("await Game.WaitFor(\"health\"); while (true) { }", "bad");
        host.Start("while (true) { Echo(await Game.NextLine()); }", "other");
        await host.HearAsync(message => message.Say == "started" && message.Id == bad);
        await Task.Delay(500);
        host.Feed(null, "Your health is fine.");
        await Task.Delay(300);
        host.Tell(new ToHost { Do = "stop", Id = bad });
        Assert.True((await host.EndAsync(bad)).Forced);

        await Task.Delay(1000);
        Assert.Null(host.Ended);
        host.Feed(null, "Still here.");
        await host.EchoAsync("Still here.");
    }

    [Fact]
    public async Task Endless_recursion_ends_the_host_and_says_why()
    {
        using var host = new Host();
        host.Start("int Down(int n) => Down(n + 1) + 1; Echo(Down(0));");
        for (var i = 0; i < 1500 && host.Ended is null; i++)
        {
            await Task.Delay(20);
        }

        Assert.Equal("a script called itself without end", host.Ended);
    }

    [Theory]
    [InlineData("var x = 1;\nEcho(y);", "line 2: The name 'y' does not exist in the current context")]
    [InlineData("Echo(1);\nPause(5);", "line 2: Write await in front of this: await Pause(5)")]
    [InlineData("Echo(1);\nint[] none = [];\nEcho(none[3]);", "line 3: Index was outside the bounds of the array.")]
    [InlineData("Start(async () =>\n{\n    await Pause(0.1);\n    throw new Exception(\"oh\");\n});\nawait Game.WaitFor(\"never\");", "line 4: oh")]
    public async Task Mistakes_are_told_with_their_line(string code, string problem)
    {
        using var host = new Host();
        host.Feed(Here);
        var end = await host.EndAsync(host.Start(code));
        Assert.True(end.Failed);
        Assert.Equal(problem, end.Text);
    }

    [Fact]
    public async Task Jobs_run_side_by_side_and_each_hears_every_line()
    {
        using var host = new Host();
        var id = host.Start("""
            Start(async () => { await Game.WaitFor("one"); Echo("job"); });
            await Game.WaitFor("one");
            Console.WriteLine("main");
            """);
        await host.HearAsync(message => message.Say == "started");
        await Task.Delay(300);
        host.Feed(null, "one");
        Assert.False((await host.EndAsync(id)).Failed);
        Assert.Equal(["job", "main"], host.Echoes.Order());
    }

    [Fact]
    public async Task A_runaway_script_cannot_flood_the_game()
    {
        using var host = new Host();
        var id = host.Start("for (var i = 0; i < 1000; i++) await Game.Send(\"look\");");
        await host.HearAsync(message => message.Say == "send");
        await Task.Delay(1000);
        host.Tell(new ToHost { Do = "stop", Id = id });
        await host.EndAsync(id);
        Assert.InRange(host.Sent, 10, 20);
    }

    [Fact]
    public async Task Objects_are_kept_between_runs_and_shared_between_processes()
    {
        const string types = "record Kill(string Name, int Level, DateTime At);\nenum Mood { Calm, Angry }\nclass Trip { public string To; public List<int> Rooms = []; public Mood Mood { get; set; } }\n";
        using var host = new Host();
        using var other = new Host();
        host.Feed(Here);
        other.Feed(Here with { Character = "Bob" });
        var name = "keep" + Guid.NewGuid().ToString("N");
        var first = host.Start($$"""
            Store.Mine.Save("trip", new Trip { To = "bank", Rooms = [1, 2], Mood = Mood.Angry });
            Store.Script.Add("kills", new Kill("kobold", 1, DateTime.UtcNow));
            Store.Script.Add("kills", new Kill("orc", 9, DateTime.UtcNow));
            JsonFile.Save("{{name}}", new Kill("rat", 2, DateTime.UtcNow));
            for (var i = 0; i < 50; i++) Store.Script.Update("count", 0, count => count + 1);
            """ + "\n" + types, name);
        var second = other.Start("for (var i = 0; i < 50; i++) Store.Script.Update(\"count\", 0, count => count + 1);", name);
        Assert.Equal("", (await host.EndAsync(first)).Text);
        Assert.Equal("", (await other.EndAsync(second)).Text);

        var again = host.Start($$"""
            var trip = Store.Mine.Load<Trip>("trip");
            Echo($"{trip.To} {trip.Rooms.Count} {trip.Mood} {Store.Script.Load<int>("count")}");
            Echo(string.Join(",", Store.Script.All<Kill>("kills").Select(kill => kill.Name + kill.Level)) + " " + Store.Script.Last<Kill>("kills", 1)[0].Name);
            Echo($"{JsonFile.Load<Kill>("{{name}}").Name} {JsonFile.Load<Kill>("none") == null} {Store.Mine.Has("trip")} {Store.Script.Has("trip")}");
            """ + "\n" + types, name);
        Assert.Equal("", (await host.EndAsync(again)).Text);
        Assert.Equal(["bank 2 Angry 100", "kobold1,orc9 orc", "rat True True False"], host.Echoes);
    }

    [Fact]
    public async Task Lich_tells_what_things_are_and_answers_questions()
    {
        var data = Setup.Folder("lich-data");
        Setup.Write(data, "gameobj-data.xml", "<data><type name=\"gem\"><name>\\b(?:ruby|opal)$</name><exclude>glass</exclude></type><sellable name=\"gemshop\"><noun>^ruby$</noun></sellable></data>");
        Setup.Write(data, "gameobj-custom/gameobj-data.xml", "<data><type name=\"junk\"><noun>^stick$</noun></type></data>");
        using var host = new Host(data);
        host.Feed(Here);
        var id = host.Start("""
            Echo(string.Join(",", Room.Loot.Select(item => string.Join("+", item.Types.Concat(item.Sellable)))));
            Echo((await Lich.Inventory())[0].Name);
            try { await Lich.Eval("nope"); } catch (Exception ex) { Echo(ex.Message); }
            """);
        var asked = await host.HearAsync(message => message is { Say: "lich", Text: "GameObj.inv" });
        host.Tell(new ToHost { Do = "answer", Id = id, At = asked.Start, Code = "{\"ok\":[{\"id\":\"3\",\"noun\":\"cloak\",\"name\":\"grey cloak\"}]}" });
        asked = await host.HearAsync(message => message is { Say: "lich", Text: "nope" });
        host.Tell(new ToHost { Do = "answer", Id = id, At = asked.Start, Code = "{\"error\":\"undefined\"}" });
        await host.EndAsync(id);
        Assert.Equal(["gem+gemshop,junk", "grey cloak", "Lich: undefined"], host.Echoes);
    }

    [Fact]
    public void Lichs_reply_is_read()
    {
        Assert.Equal((12, "{\"ok\":1}"), Lich.ReadReply("--- Lich: ironmantle-answer 12 " + Convert.ToBase64String("{\"ok\":1}"u8)));
        Assert.Null(Lich.ReadReply("--- Lich: go2 has exited."));
        Assert.DoesNotContain('\n', Lich.Command(1, "a\nb"));
    }

    [Fact]
    public async Task The_editor_gets_completions_descriptions_and_problems()
    {
        using var host = new Host();
        async Task<FromHost> CompleteAsync(int id, string code)
        {
            host.Tell(new ToHost { Do = "complete", Id = id, Code = code, At = code.Length, Typed = code[^1..] });
            return await host.HearAsync(message => message.Say == "items" && message.Id == id);
        }

        var things = await CompleteAsync(1, "GameObj.");
        Assert.Contains(things.Items!, item => item.Text == "Loot");
        Assert.DoesNotContain(things.Items!, item => item.Text is "ScriptRun" or "Now");
        host.Tell(new ToHost { Do = "describe", Id = 2, At = things.Items!.FindIndex(item => item.Text == "Targets") });
        Assert.Contains("living creatures", (await host.HearAsync(message => message.Say == "about")).Text);
        var member = await CompleteAsync(3, "foreach (var foe in GameObj.Targets) { foe.");
        Assert.Contains(member.Items!, item => item.Text == "IsStunned");
        var word = await CompleteAsync(4, "G");
        Assert.Equal(0, word.Start);
        Assert.Contains(word.Items!, item => item.Text == "Game");
        host.Tell(new ToHost { Do = "check", Id = 5, Code = "Echo(1);\nEcho(nope);" });
        Assert.Equal(2, Assert.Single((await host.HearAsync(message => message.Say == "problems")).Problems!).Line);
    }

    [Theory]
    [InlineData("Echo(GameObj.Target.Name);", "GameObj.Target can be null here. Use ?. or check it first.")]
    [InlineData("var foe = GameObj.Target;\nEcho(foe.Name);", "foe can be null here. Use ?. or check it first.")]
    [InlineData("Echo(GameObj.Target?.Name);", null)]
    [InlineData("if (GameObj.Target is not null)\n{\n    Echo(GameObj.Target.Name);\n}", null)]
    [InlineData("foreach (var foe in GameObj.Npcs)\n{\n    Echo(foe.Name);\n}", null)]
    public void What_can_be_null_is_pointed_out_but_still_runs(string code, string? hint)
    {
        var script = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(code, ScriptCompiler.Reading);
        var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("hints", [script, Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(ScriptCompiler.Usings, ScriptCompiler.Reading)], ScriptCompiler.References.Value, ScriptCompiler.Options);
        Assert.Equal(hint is null ? [] : [hint], ScriptCompiler.Hints(compilation, script).Select(found => found.Message));
        Assert.NotNull(ScriptCompiler.Compile("hints", code).Code);
    }

    [Fact]
    public void A_question_that_can_be_null_is_explained() =>
        Assert.Contains("Write == true", Assert.Single(ScriptCompiler.Compile("maybe", "if (GameObj.Npcs?.Any())\n{\n}").Problems).Message);

    [Fact]
    public async Task What_the_guide_shows_compiles()
    {
        var examples = HelpLibrary.Topics.SelectMany(topic => Ironmantle.Controls.MarkdownPage.Read(topic.Text)).OfType<Ironmantle.Controls.MarkdownPage.Code>()
            .Where(code => code.Language == "csharp").Select(code => code.Text).ToList();
        Assert.True(examples.Count > 5);
        using var host = new Host();
        for (var id = 1; id <= examples.Count; id++)
        {
            host.Tell(new ToHost { Do = "check", Id = id, Code = examples[id - 1] });
            var answer = await host.HearAsync(message => message.Say == "problems" && message.Id == id);
            Assert.True(answer.Problems is null or [], examples[id - 1] + answer.Problems?.FirstOrDefault()?.Message);
            Assert.True(answer.Hints is null or [], examples[id - 1] + answer.Hints?.FirstOrDefault()?.Message);
        }
    }

    private static async Task UntilAsync(Func<bool> done, string what)
    {
        for (var turn = 0; turn < 600 && !done(); turn++)
        {
            await Task.Delay(50);
        }

        Assert.True(done(), what);
    }

    private static string Story(MainWindowViewModel vm) => Text(vm.FeedLines);

    private static string Log(MainWindowViewModel vm) => Text(vm.StatusLines);

    private static string Text(IEnumerable<FeedLineViewModel> lines) => string.Join("\n", lines.Select(line => string.Concat(line.Segments.Select(segment => segment.Text))));

    [AvaloniaFact]
    public async Task The_window_feeds_scripts_shows_them_and_ends_them()
    {
        using var vm = new MainWindowViewModel([]);
        vm.ReceiveText("<nav rm='7120'/>\n<component id='room objs'>You also see a <a exist=\"8\" noun=\"ruby\">uncut ruby</a>.</component>\n<right exist=\"1\" noun=\"sword\">steel sword</right>\n<prompt time=\"1\">&gt;</prompt>\n");
        var path = Path.Combine(Setup.Folder("scripts"), "try.cs");
        File.WriteAllText(path, "Echo($\"{Me.RightHand} {Room.Id} {Room.Loot[0].Ref}\");\nEcho(\"heard \" + await Game.WaitFor(\"coins\"));\nwhile (true) { }");
        // Off until you turn it on.
        Assert.False(vm.CSharpScriptsOn);
        Assert.False(vm.NewScriptIsCSharp);
        vm.LaunchCSharp("try", string.Empty, path);
        Assert.Null(vm.ScriptHostId);
        await vm.SubmitAsync("#nosuch thing");
        Assert.DoesNotContain("no #nosuch script", Story(vm));

        vm.CSharpScriptsOn = true;
        Assert.True(vm.NewScriptIsCSharp);
        vm.AddCSharpScriptCommand.Execute(null);
        Assert.True(vm is { IsScriptsSectionVisible: true, ShowTypedScripts: true, IsAddingScript: true });
        await vm.SubmitAsync("#nosuch thing");
        Assert.Contains("no #nosuch script", Story(vm));
        vm.LaunchCSharp("try", string.Empty, path);
        await UntilAsync(() => Story(vm).Contains("steel sword 7120 #8"), Story(vm));
        Assert.Contains(vm.RunningScripts, script => script.Display == "#try");
        vm.ReceiveText("You have 5 coins.\n<prompt time=\"2\">&gt;</prompt>\n");
        await UntilAsync(() => Story(vm).Contains("heard You have 5 coins."), Story(vm));
        await vm.SubmitAsync("#kill try");
        await UntilAsync(() => Log(vm).Contains("[#try was broken off.]"), Log(vm));
        Assert.Contains("[#try started.", Log(vm));
        Assert.DoesNotContain("[#try", Story(vm));
        Assert.Empty(vm.RunningScripts);
        Assert.Null(vm.ScriptHostId);

        // Turned off, nothing is started.
        vm.CSharpScriptsOn = false;
        vm.LaunchCSharp("try", string.Empty, path);
        Assert.Null(vm.ScriptHostId);
        vm.CSharpScriptsOn = true;
        vm.LaunchCSharp("try", string.Empty, path);
        Assert.NotNull(vm.ScriptHostId);
        vm.CSharpScriptsOn = false;
        Assert.Null(vm.ScriptHostId);
        Assert.Contains("turned off. Ended: #try", Story(vm));
    }

    [AvaloniaFact]
    public async Task Forms_are_panels_and_go_with_their_script()
    {
        using var vm = new MainWindowViewModel([]);
        var path = Path.Combine(Setup.Folder("scripts"), "ask.cs");
        File.WriteAllText(path, "/* form ask \"Ask\" popup width=450\n  field who \"Who\"\n  button go \"Go\"\n*/\nvar form = Form.Open(\"ask\");\nform[\"go\"].Clicked += () => Echo(\"hello \" + form[\"who\"].Text);");
        vm.CSharpScriptsOn = true;
        try
        {
            vm.LaunchCSharp("ask", string.Empty, path);
            await UntilAsync(() => vm.ScriptPanels.Count == 1, Story(vm));
            var panel = vm.ScriptPanels[0];
            Assert.Equal(("script:#ask/ask", "Ask", "#ask", true, 450), (panel.Id, panel.Title, panel.Script, panel.PopUp, panel.Width));
            panel.Tell("who", "Alaric");
            panel.Tell("go", null);
            await UntilAsync(() => Story(vm).Contains("hello Alaric"), Story(vm));

            // Closed by you: the script ends too.
            panel.ClosedByPlayer!();
            Assert.Empty(vm.ScriptPanels);
            await UntilAsync(() => Log(vm).Contains("[#ask ended.]"), Log(vm));

            // Killed: the form goes as well.
            vm.LaunchCSharp("ask", string.Empty, path);
            await UntilAsync(() => vm.ScriptPanels.Count == 1, Story(vm));
            await vm.SubmitAsync("#kill ask");
            await UntilAsync(() => vm.ScriptPanels.Count == 0, Log(vm));

            // Turned off with a form open.
            vm.LaunchCSharp("ask", string.Empty, path);
            await UntilAsync(() => vm.ScriptPanels.Count == 1, Story(vm));
        }
        finally
        {
            vm.CSharpScriptsOn = false;
        }

        Assert.Empty(vm.ScriptPanels);
    }

    [Fact]
    public async Task Scripts_see_the_wounds_of_other_characters_and_who_is_grouped()
    {
        using var host = new Host();
        host.Feed(Here with
        {
            Group = [new("Bob", 80, 100, "7120", ["OVEREXERTED"]) { HealthText = "120/150", Wounds = [new("nsys", 2, false), new("head", 1, true)] }, new("Cid", 0, 0, "9", [])],
            Grouped = ["Bob", "Dee"]
        });
        Assert.Equal(
            "120/150 nsys 2 False,head 1 True True True\n0/0 0 False False\nBob,Dee True False",
            await host.RunAsync("""
                foreach (var mate in Group.Members)
                {
                    var wounds = string.Join(",", mate.Wounds.Select(wound => $"{wound.Area} {wound.Rank} {wound.IsScar}"));
                    Echo($"{mate.Health}/{mate.MaxHealth} {(wounds.Length > 0 ? wounds : "0")} {mate.IsOverexerted} {mate.IsGrouped}");
                }

                Echo($"{string.Join(",", Group.Names)} {Group.Has("dee")} {Group.Has("Cid")}");
                """));
    }

    [AvaloniaFact]
    public void Who_is_grouped_comes_from_the_game()
    {
        using var vm = new MainWindowViewModel([]);
        vm.ReceiveText("You are leading Bob and Great Lord Cid.\n<prompt time=\"1\">&gt;</prompt>\n");
        Assert.Equal(["Bob", "Cid"], vm.TakeSnapshot().Grouped);
        // Out of sight they were left behind, and a group no more.
        vm.ReceiveText("You are leading Cid.\n<prompt time=\"2\">&gt;</prompt>\n");
        Assert.Equal(["Cid"], vm.TakeSnapshot().Grouped);
    }

    [Theory]
    [InlineData("players", "-7", "Bob", "Bob", "Person Bob #-7 True True")]
    [InlineData("players", "", "Bob", "Bob", "Person Bob #-7 True True")]
    [InlineData("players", "", "Cid", "Cid", "Person Cid Cid True False")]
    [InlineData("players", "-9", "Dee", "Dee", "Person Dee #-9 False False")]
    [InlineData("creatures", "5", "kobold", "big ugly kobold", "Creature big ugly kobold #5 10 True")]
    [InlineData("creatures", "77", "troll", "troll", "Creature troll #77 0 False")]
    [InlineData("items", "8", "ruby", "uncut ruby", "GameObj uncut ruby #8 ruby True")]
    [InlineData("items", "88", "box", "iron box", "GameObj iron box #88 box False")]
    public async Task A_script_knows_what_was_right_clicked(string menu, string id, string noun, string name, string expected)
    {
        using var host = new Host();
        host.Feed(Here with { Group = [new("Cid", 50, 100, "9", ["STUNNED"])] });
        host.Tell(new ToHost { Do = "start", Id = 1, Name = "test", Clicked = new WireClicked(menu, id, noun, name), Args = name.Split(' '), Code = """
            var more = Clicked switch { Person who => $"{who.IsStunned}", Creature foe => $"{foe.Health}", _ => Clicked.Noun };
            Echo($"{Clicked.GetType().Name} {string.Join(" ", args)} {Clicked.Ref} {more} {Clicked.IsHere}");
            """ });
        Assert.False((await host.EndAsync(1)).Failed);
        Assert.Equal(expected, Assert.Single(host.Echoes));
    }

    [Theory]
    [InlineData("Menus.Players.Add(\"\", \"heal\");", "characters long")]
    [InlineData("Menus.All.Add(new string('x', 41), \"heal\");", "characters long")]
    [InlineData("Menus.Items.Add(\"Heal\", \"heal now\");", "not the name of a script")]
    [InlineData("Menus.Creatures.Remove(null);", "characters long")]
    public async Task A_menu_item_needs_a_text_and_a_script(string code, string why)
    {
        using var host = new Host();
        var end = await host.EndAsync(host.Start(code));
        Assert.True(end.Failed);
        Assert.Contains(why, end.Text);
    }

    [AvaloniaFact]
    public void Characters_creatures_and_scenery_are_told_apart()
    {
        using var vm = new MainWindowViewModel([]);
        vm.ReceiveText("<nav rm='7120'/>\n<component id='room objs'>You also see <pushBold/>a <a exist=\"31\" noun=\"troll\">forest troll</a><popBold/> and a <a exist=\"-48\" noun=\"wastebin\">bark wastebin</a>.</component>\n<component id='room players'>Also here: <a exist=\"-7\" noun=\"Bob\">Bob</a></component>\n<prompt time=\"1\">&gt;</prompt>\n");
        Assert.Equal(new WireClicked("players", "-7", "Bob", "Bob"), vm.WhatIs("-7", "Bob", "his"));
        Assert.Equal(new WireClicked("creatures", "31", "troll", "forest troll"), vm.WhatIs("31", "troll", "it"));
        Assert.Equal(new WireClicked("items", "-48", "wastebin", "bark wastebin"), vm.WhatIs("-48", "wastebin", "bark wastebin"));
        Assert.Equal(new WireClicked("players", "-7", "bob", "bob"), vm.WhoIs("bob"));
        Assert.Equal(new WireClicked("players", "", "Eve", "Eve"), vm.WhoIs("Eve"));
    }

    [AvaloniaFact]
    public async Task Scripts_add_to_the_right_click_menus()
    {
        using var vm = new MainWindowViewModel([]);
        var bob = vm.WhoIs("Bob");
        var folder = Setup.Folder("scripts");
        var path = Path.Combine(folder, "adds.cs");
        File.WriteAllText(path, "Menus.Players.Add(\"Heal\", \"wrong\");\nMenus.Players.Add(\"heal\", \"#heal\");\nMenus.All.Add(\"Look\", \"look2\");\nMenus.Items.Add(\"Sell\", \"sell\");\nMenus.Creatures.Add(\"Old\", \"old\");\nMenus.Creatures.Remove(\"OLD\");\nfor (var i = 0; i < 30; i++) Menus.Creatures.Add($\"Item {i}\", \"many\");");
        vm.CSharpScriptsOn = true;
        try
        {
            vm.LaunchCSharp("adds", string.Empty, path);
            await UntilAsync(() => Log(vm).Contains("[#adds ended.]"), Story(vm));
            Assert.Equal([new("players", "heal", "heal"), new("all", "Look", "look2")], vm.MenuItemsFor(bob));
            Assert.Equal(["Look", "Sell"], vm.MenuItemsFor(vm.WhatIs("8", "ruby", "ruby")).Select(item => item.Text));
            Assert.Equal(MainWindowViewModel.MostMenuItems, vm.Hud.MenuItems.Count(item => item.Menu == "creatures"));
            Assert.Contains("already 20 items", Story(vm));

            // What it starts knows who it was for.
            path = Path.Combine(folder, "who.cs");
            File.WriteAllText(path, "Echo($\"{args[0]} is {Clicked?.Name}\");");
            vm.LaunchCSharp("who", bob.Name, path, bob);
            await UntilAsync(() => Story(vm).Contains("Bob is Bob"), Story(vm));

            // Kept with the character's settings, without what is broken.
            var kept = System.Text.Json.JsonSerializer.Deserialize<Ironmantle.Models.HudSettings>(System.Text.Json.JsonSerializer.Serialize(vm.Hud).Replace("\"look2\"", "null"))!.Repair();
            Assert.Equal(vm.Hud.MenuItems.Where(item => item.Text != "Look"), kept.MenuItems);
        }
        finally
        {
            vm.CSharpScriptsOn = false;
        }

        // Turned off, they are not shown.
        Assert.Empty(vm.MenuItemsFor(bob));
    }

    [Fact]
    public async Task A_compiled_script_is_kept_until_its_source_changes()
    {
        var file = Path.Combine(CSharpScripts.DataFolder, "compiled", "kept.bin");
        async Task<string> RunAsync(string code)
        {
            using var host = new Host();
            var id = host.Start(code, "Kept");
            Assert.False((await host.EndAsync(id)).Failed);
            return Assert.Single(host.Echoes);
        }

        Assert.Equal("one", await RunAsync("Echo(\"one\");"));
        var first = File.ReadAllBytes(file);
        var written = File.GetLastWriteTimeUtc(file);
        Assert.Equal("one", await RunAsync("Echo(\"one\");"));
        Assert.Equal(written, File.GetLastWriteTimeUtc(file));

        Assert.Equal("two", await RunAsync("Echo(\"two\");"));
        Assert.NotEqual(first, File.ReadAllBytes(file));

        // A damaged one is made again, and one with mistakes is not kept.
        var bytes = File.ReadAllBytes(file);
        bytes[^1] ^= 1;
        File.WriteAllBytes(file, bytes);
        Assert.Equal("two", await RunAsync("Echo(\"two\");"));
        var good = File.ReadAllBytes(file);
        using var last = new Host();
        Assert.True((await last.EndAsync(last.Start("Echo(three);", "Kept"))).Failed);
        Assert.Equal(good, File.ReadAllBytes(file));
    }

    [AvaloniaFact]
    public async Task Compile_lists_every_mistake_and_runs_nothing()
    {
        CSharpScripts.Set(true);
        var path = Path.Combine(Setup.Folder("scripts"), "compile.cs");
        File.WriteAllText(path, "Echo(one);\nEcho(1);\nEcho(two);");
        var window = new ScriptEditorWindow(path);
        window.Show();
        void Press() => window.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.B, KeyModifiers = Avalonia.Input.KeyModifiers.Control });
        List<Avalonia.Controls.Button> Rows() => window.Mistakes is { IsVisible: true, Child: Avalonia.Controls.ScrollViewer { Content: Avalonia.Controls.StackPanel rows } } ? rows.Children.OfType<Avalonia.Controls.Button>().ToList() : [];
        Press();
        await UntilAsync(() => Rows().Count == 2, "no list: " + window.Note);
        Rows()[1].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Assert.Equal(3, window.Editor.TextArea.Caret.Line);

        // The list follows what you type, and goes when nothing is wrong.
        window.Editor.Text = "Echo(1);\nEcho(two);";
        await UntilAsync(() => Rows().Count == 1, "not followed");
        window.Editor.Text = "while (true) { }";
        await UntilAsync(() => Rows().Count == 0, "still listed");
        Press();
        await UntilAsync(() => window.Note!.StartsWith("No errors"), window.Note!);
        Assert.Contains("Save it", window.Note);

        CSharpScripts.Set(false);
        window.Editor.IsModified = false;
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_editor_offers_words_while_typing()
    {
        // The test program has no styles, and without them the list has no parts.
        var styles = Avalonia.Application.Current!.Styles;
        var before = styles.Count;
        styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude((Uri?)null) { Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml") });
        var path = Path.Combine(Setup.Folder("scripts"), "edit.cs");
        File.WriteAllText(path, string.Empty);
        CSharpScripts.Set(true);
        var window = new ScriptEditorWindow(path);
        window.Show();
        var area = window.Editor.TextArea;
        area.PerformTextInput("Me");
        area.PerformTextInput(".");
        await UntilAsync(() => window.Assist!.List is not null, "no list");
        area.PerformTextInput("H");
        area.PerformTextInput("e");
        area.PerformTextInput("a");
        await UntilAsync(() => window.Assist!.List?.CompletionList.SelectedItem is not null, "nothing marked");
        Assert.StartsWith("Health", window.Assist!.List!.CompletionList.SelectedItem!.Text);
        window.Assist.List.CompletionList.RequestInsertion(EventArgs.Empty);
        Assert.StartsWith("Me.Health", window.Editor.Text);

        // A word on its own.
        area.PerformTextInput(";");
        area.PerformTextInput("G");
        await UntilAsync(() => window.Assist.List?.CompletionList.SelectedItem?.Text.StartsWith('G') == true, "no list for a word");
        window.Assist.List!.Close();
        await UntilAsync(() => window.Assist.Problems.Count > 0, "no problems");
        CSharpScripts.Set(false);
        window.Editor.IsModified = false;
        window.Close();
        while (styles.Count > before)
        {
            styles.RemoveAt(styles.Count - 1);
        }
    }
}
