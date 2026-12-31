using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Ironmantle.Controls;
using Ironmantle.ViewModels;

namespace Ironmantle.Tests;

public class BattleSceneTests
{
    [AvaloniaFact]
    public void Creature_and_room_states_use_the_same_icons_as_group_once_each()
    {
        var flags = BattleScene.CreatureFlags(["prone", "STUNNED", "bleeding", "hostile"], "lying down, stunned and webbed");
        var (icons, words) = BattleScene.CreatureConditions(flags);
        Assert.Equal(StateStrip.InEffect(["PRONE", "STUNNED", "BLEEDING", "WEBBED"]), icons);
        Assert.Equal(["Lying down", "Stunned", "Bleeding", "Webbed"], icons.Select(icon => icon.Name));
        Assert.Empty(words);
    }

    [AvaloniaFact]
    public void A_dead_creature_only_shows_dead_and_unmapped_conditions_keep_their_meaning()
    {
        var (icons, words) = BattleScene.CreatureConditions(BattleScene.CreatureFlags(["hidden", "lying"], "dead"));
        Assert.Same(HudArt.Dead, Assert.Single(icons).Art);
        Assert.Empty(words);
        var flags = BattleScene.CreatureFlags(["rooted", "sleeping"], "flying undead, bound, asleep, invisible");
        var other = BattleScene.CreatureConditions(flags);
        Assert.Same(HudArt.Invis, Assert.Single(other.Icons).Art);
        Assert.Equal("Bound, Rooted, Asleep", other.Words);
    }

    [AvaloniaTheory]
    [InlineData(630, 275, 2, "<component id='room objs'>You see nothing.</component>")]
    [InlineData(286, 160, 7, "<nav rm='8'/>")]
    public void Battlefield_draws_conditions_and_clears_hover_when_creatures_leave(int width, int height, int count, string change)
    {
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Selvi");
        vm.ReceiveText("<nav rm='7'/>\n");
        var ids = Enumerable.Range(31, count).ToArray();
        var foes = ids.Select(id => $"<pushBold/>a <a exist='{id}' noun='troll'>forest troll</a><popBold/>");
        vm.ReceiveText($"<component id='room objs'>You also see {string.Join(", ", foes)}.</component>\n");
        foreach (var id in ids)
            vm.ReceiveText($"<crtrStatus exist='{id}' health='99' maxhealth='150' stunned='1' prone='1' bleeding='1' webbed='1' hostile='1'/>\n");
        vm.ReceiveText($"<dialogData id='combat'><dropDownBox id='dDBTarget' content_value='#{string.Join(",#", ids)}'/></dialogData>\n");
        var field = new BattleScene(vm, (_, _) => { });
        var window = new Window { Content = field, Width = width, Height = height };
        var theme = new Avalonia.Themes.Fluent.FluentTheme();
        Application.Current!.Styles.Add(theme);
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            if (Environment.GetEnvironmentVariable("IRONMANTLE_BATTLE_PICTURES") is { Length: > 0 } folder)
                frame.Save(Path.Combine(folder, $"battle-{width}.png"));
            window.MouseMove(new Point(width * 0.64, height * (count > 2 ? 0.4 : 0.26)));
            Assert.Equal("Lying down, Stunned, Bleeding, Webbed", ToolTip.GetTip(field));
            Assert.Same(HudTheme.Hand, field.Cursor);
            ToolTip.SetIsOpen(field, true);
            Assert.True(ToolTip.GetIsOpen(field));
            vm.ReceiveText(change + "\n");
            Assert.False(ToolTip.GetIsOpen(field));
            Assert.Null(ToolTip.GetTip(field));
            Assert.Same(Cursor.Default, field.Cursor);
        }
        finally
        {
            window.Close();
            Application.Current.Styles.Remove(theme);
        }
    }
}
