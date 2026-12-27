using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Ironmantle.Models;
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

    /// <summary>Saves once to learn where the file goes.</summary>
    private static string SettingsFileOf(string character)
    {
        new HudSettings { Notes = character }.Save(character);
        return Directory.GetFiles(Path.Combine(Setup.Home, "data"), "*.json", SearchOption.AllDirectories).Single(file => File.ReadAllText(file).Contains($"\"{character}\""));
    }
}
