using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Ironmantle.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Tests;

public class ButtonBarTests
{
    [AvaloniaFact]
    public void Buttons_from_before_there_were_two_bars_are_kept()
    {
        Setup.Write(Path.GetDirectoryName(SettingsFileOf("Old Timer"))!, Path.GetFileName(SettingsFileOf("Old Timer")), """{"Buttons":[{"Name":"Loot","Command":"loot"}]}""");

        var hud = HudSettings.Load("Old Timer");

        Assert.Equal("loot", hud.Bar.Buttons[0].Command);
        Assert.Equal(10, hud.Bar.Shown.Count());
        Assert.False(hud.Bar.Squares);
        Assert.True(hud.SecondBar.Squares);
        Assert.All(hud.SecondBar.Buttons, button => Assert.Equal(string.Empty, button.Command));
    }

    [AvaloniaFact]
    public void Keys_and_looks_come_back()
    {
        var hud = HudSettings.Load("Saver");
        hud.SecondBar.Count = 20;
        hud.SecondBar.Side = 68;
        hud.SecondBar.Buttons[19].Command = "hide";
        hud.SecondBar.Buttons[19].SetKey(Key.F5, KeyModifiers.Control | KeyModifiers.Shift);
        hud.Save("Saver");

        var again = HudSettings.Load("Saver");

        Assert.Equal((20, 68), (again.SecondBar.Count, again.SecondBar.Side));
        var button = again.SecondBar.Shown.Last();
        Assert.Equal(("hide", Key.F5, KeyModifiers.Control | KeyModifiers.Shift), (button.Command, button.Key, button.Modifiers));
    }

    [AvaloniaFact]
    public void A_damaged_bar_is_repaired()
    {
        Setup.Write(Path.GetDirectoryName(SettingsFileOf("Broken"))!, Path.GetFileName(SettingsFileOf("Broken")),
            """{"Buttons":[null,{"Name":null,"Command":null,"KeyName":"Banana"}],"SecondButtons":null,"Bar":{"Count":-4,"Side":9000},"SecondBar":null}""");

        var hud = HudSettings.Load("Broken");

        Assert.Equal(10, hud.Bar.Shown.Count());
        Assert.Equal(96, hud.Bar.Side);
        Assert.False(hud.Bar.Buttons[0].HasKey);
        Assert.Equal(10, hud.SecondBar.Shown.Count());
    }

    [AvaloniaTheory]
    [InlineData(Key.A, KeyModifiers.None, true)]
    [InlineData(Key.D1, KeyModifiers.Shift, true)]
    [InlineData(Key.OemComma, KeyModifiers.None, true)]
    [InlineData(Key.Enter, KeyModifiers.None, true)]
    [InlineData(Key.A, KeyModifiers.Alt, false)]
    [InlineData(Key.D1, KeyModifiers.Control, false)]
    [InlineData(Key.F5, KeyModifiers.None, false)]
    [InlineData(Key.NumPad5, KeyModifiers.None, false)]
    public void Keys_you_type_with_cannot_press_a_button(Key key, KeyModifiers modifiers, bool typing) => Assert.Equal(typing, HotkeyFormatter.IsTyping(key, modifiers));

    [Theory]
    [InlineData("hide", "hide")]
    [InlineData(@"stand\rhide", "stand|hide")]
    [InlineData(@"\xstand\r\xhide\r", "stand|hide")]
    [InlineData(@"stand \R  hide \r\r ", "stand|hide")]
    [InlineData(@"stow left\r;go2 bank\r!im @group sit", "stow left|;go2 bank|!im @group sit")]
    [InlineData("stand\r\nhide", "stand|hide")]
    [InlineData(@"\r", "")]
    public void A_button_can_send_several_commands(string text, string sent) => Assert.Equal(sent, string.Join('|', MainWindowViewModel.CommandsIn(text)));

    [Theory]
    [InlineData("bigshot", "bigshot")]
    [InlineData(" ;bigshot quick ", "bigshot quick")]
    [InlineData(".loot", ".loot")]
    [InlineData(" ; ", "")]
    public void A_script_is_named_without_the_semicolon(string typed, string name) => Assert.Equal(name, MainWindowViewModel.ScriptNamed(typed));

    [Theory]
    [InlineData("bigshot", "bigshot", "")]
    [InlineData("bigshot quick --loot", "bigshot", "quick --loot")]
    [InlineData(".loot all", ".loot", "all")]
    [InlineData("", "", "")]
    public void A_script_and_its_parameters_are_told_apart(string text, string name, string parameters) => Assert.Equal((name, parameters), MainWindowViewModel.SplitScript(text));

    [AvaloniaTheory]
    [InlineData("bigshot quick", "bigshot", "quick", "solo", "bigshot solo")]
    [InlineData("bigshot", "bigshot", "", " a  b ", "bigshot a  b")]
    [InlineData("bigshot quick", "bigshot", "quick", "", "bigshot")]
    public void Parameters_have_a_box_of_their_own(string before, string name, string parameters, string typed, string after)
    {
        using var vm = new MainWindowViewModel([]);
        var slot = vm.Hud.Bar.Buttons[0];
        (slot.Command, slot.IsScript) = (before, true);
        var pad = new ActionPad(vm, vm.Hud.Bar);
        var form = (StackPanel)pad.EditForm(slot).Content!;
        var boxes = form.GetLogicalDescendants().OfType<TextBox>().ToList();
        var script = boxes.Single(box => box.Watermark == "bigshot");
        var extra = boxes.Single(box => box.Watermark == "None");
        Assert.Equal((name, parameters), (script.Text, extra.Text));

        extra.Text = typed;
        form.GetLogicalDescendants().OfType<Button>().Single(button => button.Content is "Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.Equal(after, slot.Command);
        Assert.True(slot.IsScript);
    }

    [Fact]
    public void Lich_is_asked_to_toggle_a_script_with_its_name_quoted()
    {
        Assert.Contains(@"n='it\'s';", LichScripts.ToggleCommand("it's", string.Empty));
        Assert.Contains("Script.start(n) :", LichScripts.ToggleCommand("bigshot", string.Empty));
        Assert.Contains(@"Script.start(n, 'a\\b') :", LichScripts.ToggleCommand("bigshot", @"a\b"));
    }

    [AvaloniaFact]
    public void A_script_button_comes_back()
    {
        var hud = HudSettings.Load("Scripter");
        (hud.Bar.Buttons[9].Command, hud.Bar.Buttons[9].IsScript) = ("bigshot", true);
        hud.Save("Scripter");

        var button = HudSettings.Load("Scripter").Bar.Buttons[9];

        Assert.True(button.IsScript);
        Assert.Equal("bigshot", button.Label);
        button.Name = "Hunt";
        Assert.Equal("Hunt", button.Label);
    }

    /// <summary>Saves once to learn where the file goes.</summary>
    private static string SettingsFileOf(string character)
    {
        new HudSettings { Notes = character }.Save(character);
        return Directory.GetFiles(Path.Combine(Setup.Home, "data"), "*.json", SearchOption.AllDirectories).Single(file => File.ReadAllText(file).Contains($"\"{character}\""));
    }
}
