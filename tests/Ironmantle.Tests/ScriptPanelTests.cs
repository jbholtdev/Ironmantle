using System.Text.Json;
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

public class ScriptPanelTests
{
    // Buttons and tick boxes leave the keyboard where it is, so typing does not end by itself when one is clicked.
    [AvaloniaTheory]
    [InlineData("done", "foes=shield-maiden", "done=")]
    [InlineData("tick", "foes=shield-maiden", "tick=True")]
    [InlineData("close", "foes=shield-maiden")]
    [InlineData("enter", "foes=shield-maiden")]
    public void What_you_typed_reaches_the_script_first(string how, params string[] expected)
    {
        var styles = Avalonia.Application.Current!.Styles;
        var theme = new Avalonia.Themes.Fluent.FluentTheme();
        styles.Add(theme);
        var told = new List<string>();
        var panel = new ScriptPanel("p", "Panel", "script", (id, value) => told.Add($"{id}={value}"));
        panel.Put("foes", new ScriptControl { Id = "foes", Type = "field", Text = "Foes", Value = JsonSerializer.SerializeToElement("") });
        panel.Put("tick", new ScriptControl { Id = "tick", Type = "toggle", Text = "Tick", Value = JsonSerializer.SerializeToElement(false) });
        panel.Put("done", new ScriptControl { Id = "done", Type = "button", Value = JsonSerializer.SerializeToElement("Done") });
        var window = new Window { Content = new ScriptPanelView(panel), Width = 400, Height = 200 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        void Click(Control on)
        {
            var at = on.TranslatePoint(on.Bounds.WithX(0).WithY(0).Center, window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        T Find<T>() where T : Control => window.GetVisualDescendants().OfType<T>().First(control => control.GetType() == typeof(T));
        Click(Find<TextBox>());
        window.KeyTextInput("shield-maiden");
        switch (how)
        {
            case "done": Click(Find<Button>()); break;
            case "tick": Click(Find<CheckBox>()); break;
            case "enter": window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null); break;
            default: window.Content = null; Dispatcher.UIThread.RunJobs(); break;
        }

        Assert.Equal(expected, told);
        window.Close();
        styles.Remove(theme);
        Assert.Equal(expected, told);
    }
}
