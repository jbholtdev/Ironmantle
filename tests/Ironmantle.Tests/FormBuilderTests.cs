using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Controls;
using Ironmantle.Scripting;
using Ironmantle.Views;

namespace Ironmantle.Tests;

/// <summary>Drawing a script's form with the mouse.</summary>
public class FormBuilderTests
{
    private const string Heal = """
        // Heals my group.
        /* form heal "Group Heal"
          group people "Who to heal"
            field who "Name"
            toggle full "Heal scars too"
          tabs main
            tab "Log"
              list log rows=4
            tab "More"
              label "Nothing yet"
          button heal "Heal"
          button stop "Stop"
        */
        var form = Form.Open("heal");
        Echo("on");
        """;

    private static string Shape(FormDesign form) => Shape(form.Parts);

    private static string Shape(List<FormPart> parts) => string.Join(' ', parts.Select(part => (part.Name.Length > 0 ? part.Name : part.Text ?? part.Kind) + (part.Parts.Count > 0 ? $"({Shape(part.Parts)})" : string.Empty)));

    private static (FormDesign Form, Func<string, FormPart> Find) Read(string script, bool ruby = false)
    {
        var (forms, problems) = FormText.Read(script, ruby);
        Assert.Empty(problems);
        return (forms[0], name => forms[0].All().First(part => part.Name == name || part.Text == name));
    }

    [Fact]
    public void Parts_move_and_share_rows()
    {
        var (form, find) = Read(Heal);
        Assert.Equal("people(who full) main(Log(log) More(Nothing yet)) heal stop", Shape(form));
        Assert.True(FormEdit.Beside(form, find("stop"), find("heal"), after: false));
        Assert.Equal("people(who full) main(Log(log) More(Nothing yet)) row(stop heal)", Shape(form));
        Assert.True(FormEdit.Move(form, find("full"), form.Parts[2], 1));
        Assert.Equal("people(who) main(Log(log) More(Nothing yet)) row(stop full heal)", Shape(form));

        // Back out of the row, which goes when it holds only one.
        Assert.True(FormEdit.Move(form, find("full"), find("people"), 0));
        Assert.True(FormEdit.Move(form, find("stop"), null, 0));
        Assert.Equal("stop people(full who) main(Log(log) More(Nothing yet)) heal", Shape(form));

        // Within its own list, and to its end.
        Assert.True(FormEdit.Move(form, find("stop"), null, 2));
        Assert.Equal("people(full who) stop main(Log(log) More(Nothing yet)) heal", Shape(form));
        Assert.True(FormEdit.Move(form, find("Log"), find("main"), 2));
        Assert.Equal("people(full who) stop main(More(Nothing yet) Log(log)) heal", Shape(form));

        // Not into itself, not a tab outside its tabs, nothing but tabs in tabs, nothing past a lock.
        Assert.False(FormEdit.Move(form, find("people"), find("people"), 0));
        Assert.False(FormEdit.Move(form, find("main"), find("Log"), 0));
        Assert.False(FormEdit.Move(form, find("Log"), null, 0));
        Assert.False(FormEdit.Move(form, find("heal"), find("main"), 0));
        find("people").Locked = true;
        Assert.False(FormEdit.Move(form, find("heal"), find("people"), 0));
        Assert.False(FormEdit.Move(form, find("who"), null, 0));
        Assert.False(FormEdit.Beside(form, find("heal"), find("who"), true));
        Assert.True(FormEdit.Move(form, find("who"), find("people"), 0));
        Assert.True(FormEdit.Move(form, find("people"), null, 9));
        Assert.Equal("stop main(More(Nothing yet) Log(log)) heal people(who full)", Shape(form));
    }

    [Theory]
    [InlineData(false, "using System.Text;\n// Mine\n\nEcho(1);\n", "using System.Text;\n// Mine\n\n/* form main \"My form\"\n  button button1 \"Button\"\n*/\n\nvar form = Form.Open(\"main\");\n\nEcho(1);\n")]
    [InlineData(false, "", "/* form main \"My form\"\n  button button1 \"Button\"\n*/\n\nvar form = Form.Open(\"main\");\n")]
    [InlineData(false, "var form = 1;\r\n", "/* form main \"My form\"\r\n  button button1 \"Button\"\r\n*/\r\n\r\nvar mainForm = Form.Open(\"main\");\r\n\r\nvar form = 1;\r\n")]
    [InlineData(true, "=begin\n  author: me\n=end\n# Hi\necho 1\n", "=begin\n  author: me\n=end\n# Hi\n\n=begin form main \"My form\"\n  button button1 \"Button\"\n=end\n\nScript.loadlib('ironmantle')\nform = Ironmantle.form('main')\n\necho 1\nform.wait\n")]
    public void A_new_form_goes_to_the_top_with_the_line_that_opens_it(bool ruby, string script, string expected)
    {
        var form = new FormDesign { Name = "main", Title = "My form" };
        form.Parts.Add(FormEdit.Make(form, "button"));
        var made = FormEdit.Put(script, form, ruby);
        Assert.Equal(expected, made);
        if (!ruby)
        {
            Assert.Empty(ScriptCompiler.Compile("made", made).Problems);
        }
    }

    [Fact]
    public void Its_code_is_found_or_added()
    {
        var (form, find) = Read(Heal);
        var (script, at) = FormEdit.Handler(Heal, form, find("heal"), false)!.Value;
        Assert.Contains("Form.Open(\"heal\");\nform[\"heal\"].Clicked += async () =>\n{\n    \n};\nEcho(\"on\");", script.ReplaceLineEndings("\n"));
        Assert.EndsWith("{\n    ", script[..at].ReplaceLineEndings("\n"));
        Assert.Empty(ScriptCompiler.Compile("made", script).Problems);

        // Once it is there, the same place is found again.
        var again = FormEdit.Handler(script, form, find("heal"), false)!.Value;
        Assert.Equal(script, again.Script);
        Assert.EndsWith("Clicked += async () =>", script[..again.At]);
        Assert.Contains("form[\"who\"].Changed += ", FormEdit.Handler(script, form, find("who"), false)!.Value.Script);
        Assert.Null(FormEdit.Handler(script, form, find("people"), false));
        Assert.Null(FormEdit.Handler("Echo(1);", form, find("heal"), false));

        var (ruby, place) = FormEdit.Handler("form = Ironmantle.form('heal')\nform.wait\n", form, find("heal"), true)!.Value;
        Assert.Equal("form = Ironmantle.form('heal')\nform.on(:heal) do\n  \nend\nform.wait\n", ruby);
        Assert.Equal("form.on(:heal) do", ruby.Split('\n')[1]);
        Assert.Equal(ruby, FormEdit.Handler(ruby, form, find("heal"), true)!.Value.Script);
        Assert.Equal("  ", ruby[..place].Split('\n')[^1]);
    }

    private static void Themed(Action test)
    {
        var styles = Application.Current!.Styles;
        var theme = new Avalonia.Themes.Fluent.FluentTheme();
        if (Pictures.Folder is null)
        {
            styles.Add(theme);
        }

        try
        {
            test();
        }
        finally
        {
            styles.Remove(theme);
        }
    }

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseMove(from);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from + ((to - from) / 2));
        window.MouseMove(to);
        Dispatcher.UIThread.RunJobs();
        window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void A_form_is_drawn_with_the_mouse() => Themed(() =>
    {
        var window = new FormBuilderWindow(Heal, false);
        string? saved = null;
        int? at = null;
        window.Saved += (script, place) => (saved, at) = (script, place);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        FormPart Find(string name) => window.Form.All().First(part => part.Name == name || part.Text == name);
        Rect Where(string name) => window.Where(Find(name));
        Point Kit(string kind) => window.GetVisualDescendants().OfType<Border>().Single(piece => piece.Tag is string tag && tag == kind) is var piece ? piece.TranslatePoint(piece.Bounds.WithX(0).WithY(0).Center, window)!.Value : default;
        void Press(Key key, RawInputModifiers with = RawInputModifiers.None)
        {
            window.KeyPress(key, with, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
        }

        void Type(string caption, string text)
        {
            window.About.GetVisualDescendants().OfType<TextBox>().Single(box => Equals(box.Tag, caption)).Text = text;
            Dispatcher.UIThread.RunJobs();
        }

        // Stop goes to the right end of Heal: the two share a row.
        Drag(window, Where("stop").Center, new Point(Where("heal").Right - 10, Where("heal").Center.Y));
        Assert.Equal("people(who full) main(Log(log) More(Nothing yet)) row(heal stop)", Shape(window.Form));
        Assert.Equal(Where("heal").Y, Where("stop").Y);
        Assert.Equal("stop", window.Chosen?.Name);

        // From the list on the left into the group, between the two that are there.
        Drag(window, Kit("choice"), new Point(Where("full").Center.X, Where("full").Y + 3));
        Assert.Equal("people(who choice1 full) main(Log(log) More(Nothing yet)) row(heal stop)", Shape(window.Form));

        // Dropped beside the form, nothing happens.
        Drag(window, Kit("bar"), new Point(300, 700));
        Assert.DoesNotContain(window.Form.All(), part => part.Kind == "bar");

        // The other tab opens with a click, and takes what is dropped on its page. Then the tabs change places.
        Drag(window, Where("More").Center, Where("More").Center);
        Assert.True(Where("Nothing yet").Width > 0);
        Drag(window, Kit("bar"), Where("Nothing yet").Center + new Point(0, 6));
        Assert.Equal("people(who choice1 full) main(Log(log) More(Nothing yet bar1)) row(heal stop)", Shape(window.Form));
        Drag(window, Where("More").Center, new Point(Where("Log").X + 3, Where("Log").Center.Y));
        Assert.Equal("people(who choice1 full) main(More(Nothing yet bar1) Log(log)) row(heal stop)", Shape(window.Form));
        if (Pictures.Folder is { } folder)
        {
            window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "form-builder.png"));
        }

        // Its words change as you type, and that is one step back.
        Drag(window, Where("heal").Center, Where("heal").Center);
        Type("Text", "Heal n");
        Type("Text", "Heal now");
        Type("Name", "stop");
        Assert.Contains("already something called stop", window.Note);
        Assert.Equal("heal", window.Chosen?.Name);
        Assert.Contains(window.GetVisualDescendants().OfType<Button>(), button => Equals(button.Content, "Heal now"));
        window.About.GetVisualDescendants().OfType<TextBox>().First().Focus();
        Drag(window, Where("who").Center, Where("who").Center);
        Press(Key.Z, RawInputModifiers.Control);
        Assert.Equal("Heal", Find("heal").Text);
        Press(Key.Y, RawInputModifiers.Control);
        Assert.Equal("Heal now", Find("heal").Text);

        // Delete, with the row that is not needed any more.
        Drag(window, Where("stop").Center, Where("stop").Center);
        Press(Key.Delete);
        Assert.Equal("people(who choice1 full) main(More(Nothing yet bar1) Log(log)) heal", Shape(window.Form));

        // A double click saves, and goes to its code. The window is gone before the button is up again.
        var heal = Where("heal").Center;
        window.MouseDown(heal, MouseButton.Left);
        window.MouseUp(heal, MouseButton.Left);
        window.MouseDown(heal, MouseButton.Left);

        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(saved);
        Assert.Contains("  button heal \"Heal now\"", saved);
        Assert.Contains("form[\"heal\"].Clicked += async () =>", saved);
        Assert.NotNull(at);
        Assert.StartsWith("// Heals my group.", saved);
        Assert.Empty(ScriptCompiler.Compile("drawn", saved!).Problems);
        Assert.False(window.IsVisible);
    });

    [AvaloniaFact]
    public void The_editor_puts_the_form_in_the_script() => Themed(() =>
    {
        var path = Path.Combine(Setup.Folder("form-editor"), "heal.lic");
        File.WriteAllText(path, "echo 1\r\n");
        var editor = new ScriptEditorWindow(path);
        editor.Show();
        Dispatcher.UIThread.RunJobs();
        _ = editor.BuildFormAsync();
        Dispatcher.UIThread.RunJobs();
        var builder = editor.Builder!;
        var button = builder.GetVisualDescendants().OfType<Border>().Single(piece => Equals(piece.Tag, "button"));
        var at = button.TranslatePoint(button.Bounds.WithX(0).WithY(0).Center, builder)!.Value;

        // A click without dragging adds it too.
        Drag(builder, at, at);
        Assert.Equal("button1", Shape(builder.Form));
        builder.KeyPress(Key.S, RawInputModifiers.Control, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(editor.Builder);
        Assert.StartsWith("=begin form main \"My form\"\r\n  button button1 \"Button\"\r\n=end\r\n", editor.Editor.Text);
        Assert.EndsWith("echo 1\r\nform.wait\r\n", editor.Editor.Text);
        editor.Editor.Undo();
        Assert.Equal("echo 1\r\n", editor.Editor.Text);

        // One that can't be read is not opened, so nothing in it is lost.
        editor.Editor.Text = "=begin form main \"My form\"\n  slider x\n=end\n";
        _ = editor.BuildFormAsync();
        Assert.Null(editor.Builder);
        Assert.Contains("Line 2: There is no control called slider.", editor.Note);
        editor.Editor.IsModified = false;
        editor.Close();
    });
}
