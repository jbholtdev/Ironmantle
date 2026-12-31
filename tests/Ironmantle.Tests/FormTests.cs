using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Scripting;
using Ironmantle.Services;

namespace Ironmantle.Tests;

/// <summary>Forms that are written in a script.</summary>
public class FormTests
{
    private const string Heal = """
        /* form heal "Group \"Heal\"" popup width=500
          tabs main
            tab "Heal"
              group people "Who to heal" columns=2 color=blue
                field who "Name" value="Alaric" width=2
                choice spell "Spell" choices="Heal | Cure \| all" value=Heal
              row
                button heal "Heal" width=2 hint="Heals *\/ now"
                button stop "Stop" disabled
            tab settings "Settings"
              toggle full "Heal scars too" on
              bar mana "Mana" value=40 max=80 color=purple
          list log rows=4
          table group columns="Name | Health"
          label "first\nsecond" hidden
        */
        """;

    private static List<FormPart> All(FormDesign form) => form.All().ToList();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_form_is_read_and_written_back_the_same(bool ruby)
    {
        var script = "Echo(1);\n" + (ruby ? Heal.Replace("/* form", "=begin form").Replace("\n*/", "\n=end") : Heal) + "\nEcho(2);\n";
        var (forms, problems) = FormText.Read(script, ruby);
        Assert.Empty(problems);
        var form = Assert.Single(forms);
        Assert.Equal(("heal", "Group \"Heal\"", true, 500), (form.Name, form.Title, form.PopUp, form.Width));
        Assert.Equal("tabs tab group field choice row button button tab toggle bar list table label", string.Join(' ', All(form).Select(part => part.Kind)));
        Assert.Equal(["Heal", "Cure | all"], All(form)[4].Items);
        Assert.Equal("Heals */ now", All(form)[6].Hint);
        Assert.Equal("first\nsecond", All(form)[^1].Text);

        // Only the form's own lines are touched, and writing it again changes nothing.
        var again = FormText.Put(script, form, ruby);
        Assert.StartsWith("Echo(1);\n", again);
        Assert.EndsWith("\nEcho(2);\n", again);
        var second = Assert.Single(FormText.Read(again, ruby).Forms);
        Assert.Equal(again, FormText.Put(again, second, ruby));
        Assert.Equal(
            form.Controls().Select(control => control with { Id = "", In = null, Choices = null, Columns = null, Value = null }),
            second.Controls().Select(control => control with { Id = "", In = null, Choices = null, Columns = null, Value = null }));

        var windows = FormText.Put(script.Replace("\n", "\r\n"), Crlf(), ruby);
        Assert.DoesNotContain("\n", windows.Replace("\r\n", ""));

        FormDesign Crlf() => FormText.Read(script.Replace("\n", "\r\n"), ruby).Forms[0];
    }

    [Theory]
    [InlineData("  slider x", 2, "There is no control called slider.")]
    [InlineData("  button \"Go\"", 2, "Give this button a name")]
    [InlineData("  label \"One\"\n    label \"Two\"", 3, "A label cannot hold anything.")]
    [InlineData("  tabs\n    label \"Two\"", 3, "Tabs hold only tabs.")]
    [InlineData("  tab \"Two\"", 2, "A tab goes inside tabs.")]
    [InlineData("  row\n    row", 3, "A row cannot be right inside a row.")]
    [InlineData("  field who \"Name", 2, "A quote is missing.")]
    [InlineData("  field who\n  field WHO", 3, "already a control called WHO")]
    [InlineData("  field who color=red", 2, "A field has no color.")]
    [InlineData("  bar hp value=lots", 2, "The value of a bar is a number.")]
    [InlineData("  group columns=0", 2, "The columns of a group")]
    [InlineData("  choice pick choices=one", 2, "Write the choices like this")]
    [InlineData("  toggle full Heal scars", 2, "Text goes in quotes.")]
    public void Mistakes_in_a_form_are_told_with_their_line(string body, int line, string message)
    {
        var problems = FormText.Read($"/* form f \"F\"\n{body}\n*/", false).Problems;
        Assert.Equal(line, problems[0].Line);
        Assert.Contains(message, problems[0].Message);
    }

    [Theory]
    [InlineData("/* form up before you leave */")]
    [InlineData("/* form\n heal */")]
    [InlineData("// form heal \"Heal\"")]
    public void Other_comments_are_no_forms(string script) => Assert.Empty(FormText.Read(script, false).Forms);

    [Theory]
    [InlineData("var f = Form.Open(\"hael\");", "line 5: There is no form called hael")]
    [InlineData("var f = Form.Open(\"heal\"); f[\"whoo\"].Text = \"x\";", "line 5: Nothing in a form is called whoo.")]
    [InlineData("Form.Open(\"heal\")[\"go\"].Checked = true;", "line 5: \"go\" is a button, and that has no Checked.")]
    [InlineData("var f = Form.Open(\"heal\"); f[\"who\" + 1].Text = \"x\";", "line 5: There is nothing called \"who1\" in the form heal.")]
    public async Task Wrong_names_are_told_in_plain_words(string code, string expected)
    {
        using var host = new FormHost();
        var end = await host.HearAsync(host.Start("/* form heal \"Heal\"\n  field who\n  button go \"Go\"\n*/\n" + code), "ended");
        Assert.True(end.Failed);
        Assert.StartsWith(expected, end.Text);
    }

    private sealed class FormHost : IDisposable
    {
        private readonly ConcurrentQueue<FromHost> _heard = [];
        private readonly ScriptHostProcess _process;
        private int _last;

        public FormHost() => _process = new ScriptHostProcess(_heard.Enqueue, _ => { });

        public string Echoes => string.Join("|", _heard.Where(message => message.Say == "echo").Select(message => message.Text));

        public int Start(string code)
        {
            _process.Tell(new ToHost { Do = "start", Id = ++_last, Name = "form" + _last, Code = code });
            return _last;
        }

        public void Use(string control, object? value) => _process.Tell(new ToHost { Do = "form", Id = _last, At = 1, Name = control, Code = WireControl.Json(value) });

        public Task<FromHost> HearAsync(int script, string say, string act = "") => HearAsync(message => message.Id == script && message.Say == say && message.Act == act);

        public async Task<FromHost> HearAsync(Func<FromHost, bool> which)
        {
            for (var watch = Stopwatch.StartNew(); watch.Elapsed.TotalSeconds < 15; await Task.Delay(20))
            {
                if (_heard.FirstOrDefault(which) is { } found)
                {
                    return found;
                }
            }

            throw new TimeoutException(string.Join(" | ", _heard.Select(message => $"{message.Say} {message.Act} {message.Text}")));
        }

        public void Dispose() => _process.Dispose();
    }

    private const string Used = Heal + """

        var form = Form.Open("heal");
        form["heal"].Clicked += async () =>
        {
            Echo("healing " + form["who"].Text);
            await Pause(0.05);
            Echo($"{form["full"].Checked} {form["spell"].Selected} {form["main"].Selected}");
        };
        form["heal"].Clicked += () => Echo("quick");
        form["full"].Changed += Told;
        form["group"].Clicked += Row;
        form["group"].Add("Alaric", new Cell("54%", "red"));
        form["log"].Add("one");
        form["log"].Clear();
        form["log"].Add("two");
        form["mana"].Value = 70;
        form["main"].Selected = "settings";
        Echo("ready");
        void Told() => Echo("full " + form["full"].Checked);
        async Task Row() { await Pause(0); Echo("row " + form["group"].Row[0]); }
        """;

    [Fact]
    public async Task A_script_opens_a_form_and_hears_what_you_do_with_it()
    {
        using var host = new FormHost();
        var script = host.Start(Used);
        var open = await host.HearAsync(script, "form", "open");
        Assert.Equal(("heal", "Group \"Heal\"", true, 500), (open.Name, open.Text, open.PopUp, open.Width));
        var people = open.Controls!.Single(control => control.Id == "people");
        Assert.Equal("people", open.Controls!.Single(control => control.Id == "who").In);
        Assert.Equal(open.Controls!.Single(control => control.Text == "Heal" && control.Type == "tab").Id, people.In);

        // Everything changed in one go comes in one go.
        var set = await host.HearAsync(script, "form", "set");
        Assert.Equal(["group", "log", "main", "mana"], set.Controls!.Select(control => control.Id).Order());
        Assert.True(set.Controls!.Single(control => control.Id == "group").Click);
        Assert.Equal("""[[{"Text":"two"}]]""", set.Controls!.Single(control => control.Id == "log").Value);
        Assert.Equal("70", set.Controls!.Single(control => control.Id == "mana").Value);

        host.Use("who", "Brielle");
        host.Use("full", false);
        host.Use("spell", "Cure | all");
        host.Use("heal", null);
        host.Use("group", new[] { "Alaric", "54%" });
        await host.HearAsync(message => message.Text == "False Cure | all Settings");
        await host.HearAsync(message => message.Text == "row Alaric");
        Assert.Contains("full False|healing Brielle|quick", host.Echoes);

        // The script stays for its form, and goes when you close it.
        host.Use(string.Empty, null);
        Assert.False((await host.HearAsync(script, "ended")).Failed);
    }

    [Theory]
    // Closed by the player: nothing it was still doing for the form keeps it.
    [InlineData("form[\"go\"].Clicked += async () => { Echo(\"on\"); while (true) await Pause(1); };", true, "on")]
    // Closed by the script: it finishes what it is doing.
    [InlineData("form[\"go\"].Clicked += async () => { form.Close(); await Pause(0.1); Echo(\"done\"); };", false, "done")]
    [InlineData("form[\"go\"].Clicked += () => form.Close(); await form.Closed; Echo(\"after \" + form.IsOpen);", false, "after False")]
    public async Task A_script_ends_with_its_last_form(string code, bool close, string echo)
    {
        using var host = new FormHost();
        var script = host.Start("/* form ask \"Ask\"\n  button go \"Go\"\n*/\nvar form = Form.Open(\"ask\");\n" + code);
        await host.HearAsync(script, "form", "open");
        host.Use("go", null);
        if (close)
        {
            await host.HearAsync(message => message.Text == echo);
            host.Use(string.Empty, null);
        }

        var end = await host.HearAsync(script, "ended");
        Assert.Equal((false, false, ""), (end.Failed, end.Forced, end.Text));
        Assert.Equal(echo, host.Echoes);
    }

    [Fact]
    public async Task What_goes_wrong_after_a_click_is_told_with_its_line()
    {
        using var host = new FormHost();
        var script = host.Start("/* form ask \"Ask\"\n  button go \"Go\"\n*/\nForm.Open(\"ask\")[\"go\"].Clicked += () =>\n    throw new Exception(\"oh\");");
        await host.HearAsync(script, "form", "open");
        host.Use("go", null);
        var end = await host.HearAsync(script, "ended");
        Assert.Equal((true, "line 5: oh"), (end.Failed, end.Text));
    }

    /// <summary>Just enough of Lich for the library to run without it.</summary>
    private const string Lich = """
        module XMLData; def self.name = 'Ann'; end
        class Script
          Running = Struct.new(:name, :file_name)
          def self.current = Running.new('heal', $PROGRAM_NAME)
        end
        def respond(text) = puts(text)
        $stdout.sync = true
        module Ironmantle; PORT = ARGV[0].to_i; end
        load ARGV[1]
        module Ironmantle
          def self.with_window(_name)
            connect { |socket| greet(socket); yield socket }
          end
        end

        """;

    private static async Task<string> RunRubyAsync(string script, Func<ScriptPanel, Func<string, Task>, Task>? play = null)
    {
        await using var door = new ScriptDoor();
        ScriptPanel? panel = null;
        var gone = false;
        door.PanelOpened += opened => panel = opened;
        door.PanelClosed += _ => gone = true;
        door.Start();
        var folder = Path.GetDirectoryName(typeof(FormTests).Assembly.Location)!;
        while (!File.Exists(Path.Combine(folder, "Lich", "libironmantle.lic")) || !File.Exists(Path.Combine(folder, "Ironmantle.csproj")))
        {
            folder = Path.GetDirectoryName(folder)!;
        }

        var file = Path.Combine(Setup.Folder("ruby" + Guid.NewGuid().ToString("N")), "heal.rb");
        File.WriteAllText(file, Lich + script);
        var start = new ProcessStartInfo("ruby") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in new[] { file, door.Port.ToString(), Path.Combine(folder, "Lich", "libironmantle.lic") })
        {
            start.ArgumentList.Add(argument);
        }

        using var ruby = Process.Start(start)!;
        var said = new System.Text.StringBuilder();
        ruby.OutputDataReceived += (_, e) => Hear(e.Data);
        ruby.ErrorDataReceived += (_, e) => Hear(e.Data);
        ruby.BeginOutputReadLine();
        ruby.BeginErrorReadLine();
        try
        {
            if (play is not null)
            {
                await UntilAsync(() => panel is not null);
                await play(panel!, text => UntilAsync(() => Said().Contains(text)));
                await UntilAsync(() => gone);
            }

            await ruby.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            return Said();
        }
        finally
        {
            if (!ruby.HasExited)
            {
                ruby.Kill();
            }
        }

        void Hear(string? line)
        {
            lock (said)
            {
                said.Append(line).Append('\n');
            }
        }

        string Said()
        {
            lock (said)
            {
                return said.ToString();
            }
        }

        async Task UntilAsync(Func<bool> done)
        {
            for (var watch = Stopwatch.StartNew(); !done(); await Task.Delay(20))
            {
                Assert.True(watch.Elapsed.TotalSeconds < 15, Said());
            }
        }
    }

    [Fact]
    public async Task Lich_popups_can_choose_their_initial_width()
    {
        await RunRubyAsync("""
            panel = Ironmantle.panel('bag', popup: true, width: 640)
            panel.button(:done, 'Done') { panel.close }
            panel.wait
            """,
            (panel, _) =>
            {
                Assert.True(panel.PopUp);
                Assert.Equal(640, panel.Width);
                panel.Tell("done", null);
                return Task.CompletedTask;
            });
    }

    [Fact]
    public async Task A_Lich_script_shows_a_form_of_its_own()
    {
        var controls = new Dictionary<string, ScriptControl>();
        var form = Heal.Replace("/* form", "=begin form").Replace("\n*/", "\n=end");
        var said = await RunRubyAsync(
            form + """

            form = Ironmantle.form('heal', popup: false)
            form.on(:heal) { puts "healing #{form[:who]} #{form[:full]} #{form[:main]}" }
            form.on(:main) { |tab| puts "tab #{tab}" }
            form.on(:group) { |row| puts "row #{row.first}" }
            form.add(:log, 'one').clear(:log)
            form.add(:log, 'two')
            form.add(:group, 'Alaric', { text: '54%', color: :red })
            form[:main] = 'settings'
            form.set(:people, hidden: true)
            begin
              form[:whoo] = 1
            rescue ArgumentError => e
              puts e.message
            end
            form.wait
            puts "over #{form.open?}"
            """,
            async (panel, hear) =>
            {
                Assert.Equal(("script:heal/heal", "Group \"Heal\"", false, 500), (panel.Id, panel.Title, panel.PopUp, panel.Width));
                await hear("there is no :whoo in this form");
                for (var i = 0; i < 100 && !(controls.TryGetValue("people", out var people) && people.Hidden && controls["log"].Rows().Count == 1); i++)
                {
                    await Task.Delay(50);
                    panel.Collect().ForEach(news => controls[news.Id] = news.Control!);
                }

                Assert.Equal("people", controls["who"].In);
                Assert.Equal("two", controls["log"].Rows()[0][0].Text);
                Assert.Equal(new ScriptCell("54%", "red"), controls["group"].Rows()[0][1]);
                Assert.True(controls["group"].Click);
                Assert.Equal(("settings", 2, 2), (controls["main"].ValueText, controls["people"].Across, controls["heal"].Width));
                panel.Tell("who", "Brielle");
                panel.Tell("full", false);
                panel.Tell("heal", null);
                await hear("healing Brielle false Settings");
                panel.Tell("main", controls["people"].In);
                panel.Tell("group", new[] { "Alaric", "54%" });
                await hear("tab Heal\nrow Alaric");
                panel.ClosedByPlayer!();
            });
        Assert.Contains("over false", said);
    }

    [Fact]
    public async Task A_Lich_script_hears_what_is_wrong_with_its_form()
    {
        var lines = Lich.Count(letter => letter == '\n');
        var said = await RunRubyAsync("=begin form bad \"Bad\"\n  slider x\n=end\n%w[bad none].each { |name| Ironmantle.form(name) rescue puts($!.message) }");
        Assert.Contains($"line {lines + 2}: There is no control called slider.", said);
        Assert.Contains("there is no form called none in this script", said);
    }

    /// <summary>A window with the form of a script in it.</summary>
    private static (Window Window, ScriptPanel Panel, List<string> Told) Show(string script, double width = 420, double height = 420)
    {
        var told = new List<string>();
        var panel = new ScriptPanel("p", "Panel", "#script", (id, value) => told.Add($"{id}={value}"));
        var (forms, problems) = FormText.Read(script, false);
        Assert.Empty(problems);
        forms[0].Controls().ForEach(control => panel.Put(control.Id, ScriptControl.From(control)));
        var window = new Window { Content = new ScriptPanelView(panel), Width = width, Height = height, Background = HudTheme.Dock };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, panel, told);
    }

    [AvaloniaFact]
    public void Groups_rows_and_tabs_are_laid_out()
    {
        var styles = Application.Current!.Styles;
        var theme = new Avalonia.Themes.Fluent.FluentTheme();
        if (Pictures.Folder is null)
        {
            styles.Add(theme);
        }

        var (window, panel, told) = Show(Heal);
        T One<T>(Func<T, bool> which) where T : Control => window.GetVisualDescendants().OfType<T>().Single(which);
        Rect At(Control control) => new(control.TranslatePoint(default, window)!.Value, control.Bounds.Size);
        var who = At(One<TextBox>(box => box.Text == "Alaric"));
        var heal = At(One<Button>(button => Equals(button.Content, "Heal")));
        var stop = One<Button>(button => Equals(button.Content, "Stop"));
        Assert.InRange(At(One<ComboBox>(_ => true)).Right, 100, 210);
        Assert.True(who.Right > 380);
        Assert.InRange(heal.Width / At(stop).Width, 1.9, 2.1);
        Assert.Equal(heal.Y, At(stop).Y);
        Assert.False(stop.IsEffectivelyEnabled);
        Assert.False(One<CheckBox>(_ => true).IsEffectivelyVisible);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text?.StartsWith("first") == true);
        if (Pictures.Folder is { } folder)
        {
            window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "form.png"));
        }

        // A click on a tab opens it and tells the script.
        var settings = At(One<TextBlock>(text => text.Text == "Settings")).Center;
        window.MouseDown(settings, MouseButton.Left);
        window.MouseUp(settings, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["main=settings"], told);
        Assert.True(One<CheckBox>(_ => true).IsEffectivelyVisible);
        Assert.False(stop.IsEffectivelyVisible);

        // The script goes back, hides a group with what is in it, and shows it again with what you typed.
        var controls = FormText.Read(Heal, false).Forms[0].Controls();
        void Put(string id, Func<WireControl, WireControl> change)
        {
            // The ids of nameless ones differ each time it is read.
            var now = Find(id);
            panel.Put(id, ScriptControl.From(change(now) with { In = null }));
            Dispatcher.UIThread.RunJobs();
        }

        WireControl Find(string id) => controls.Single(control => control.Id == id);
        One<TextBox>(box => box.Text == "Alaric").Text = "Brielle";
        Put("people", group => group with { Hidden = true });
        Assert.DoesNotContain(window.GetVisualDescendants(), control => control is TextBox);
        Put("people", group => group);
        Assert.True(One<TextBox>(box => box.Text == "Brielle").IsEffectivelyVisible);
        Put("people", group => group with { Disabled = true });
        Assert.False(One<TextBox>(box => box.Text == "Brielle").IsEffectivelyEnabled);
        window.Close();
        styles.Remove(theme);
    }
}
