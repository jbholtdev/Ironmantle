using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Ironmantle.Controls;
using Ironmantle.Models;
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
        var (icons, words) = BattleScene.CreatureConditions(BattleScene.CreatureFlags(["hidden", "lying", "rooted", "held"], "dead"));
        Assert.Same(HudArt.Dead, Assert.Single(icons).Art);
        Assert.Empty(words);
        var flags = BattleScene.CreatureFlags(["rooted", "sleeping"], "flying undead, bound, asleep, invisible");
        var other = BattleScene.CreatureConditions(flags);
        Assert.Same(HudArt.Invis, other.Icons[0].Art);
        Assert.Equal(["Invisible", "Bound", "Rooted"], other.Icons.Select(icon => icon.Name));
        Assert.Equal("Asleep", other.Words);
    }

    [AvaloniaTheory]
    [InlineData("root", "Rooted")]
    [InlineData("rooted", "Rooted")]
    [InlineData("immobile", "Bound")]
    [InlineData("bound", "Bound")]
    [InlineData("bind", "Bound")]
    [InlineData("held", "Bound")]
    public void Each_creature_condition_has_one_icon_from_either_or_both_sources(string flag, string name)
    {
        var art = name == "Rooted" ? HudArt.Rooted : HudArt.Bound;
        var upper = flag.ToUpperInvariant();
        foreach (var flags in new[]
        {
            BattleScene.CreatureFlags([upper], ""),
            BattleScene.CreatureFlags([], $"({upper})"),
            BattleScene.CreatureFlags([flag, upper], $"{name}, {upper}.")
        })
        {
            var (icons, words) = BattleScene.CreatureConditions(flags);
            var icon = Assert.Single(icons);
            Assert.Same(art, icon.Art);
            Assert.Equal(name, icon.Name);
            Assert.Empty(words);
        }
    }

    [AvaloniaFact]
    public void Partial_matches_do_not_count_and_the_icons_are_only_for_creatures()
    {
        var flags = BattleScene.CreatureFlags(["unbound", "uprooted"], "roots, binding, earthbound, withheld");
        Assert.Empty(BattleScene.CreatureConditions(flags).Icons);
        Assert.Empty(StateStrip.InEffect(["ROOTED", "IMMOBILE", "BOUND", "HELD"]));
    }

    [AvaloniaTheory]
    [InlineData(630, 19)]
    [InlineData(360, 15)]
    public void Bound_and_rooted_share_one_label_and_the_hover_tracks_changing_conditions(int width, int size)
    {
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Velnor");
        void Room(string status) => vm.ReceiveText($"<component id='room objs'>You see <pushBold/>a <a exist='31' noun='troll'>forest troll</a><popBold/>{status}.</component>\n");
        void State(string flags) => vm.ReceiveText($"<crtrStatus exist='31' hostile='1' {flags}/>\n");
        Room(" (bound, rooted)");
        State("held='1' root='1'");
        var field = new BattleScene(vm, (_, _) => { }, _ => { });
        var window = new Window { Content = field, Width = width, Height = 240 };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            if (Environment.GetEnvironmentVariable("IRONMANTLE_BATTLE_PICTURES") is { Length: > 0 } folder)
                frame.Save(Path.Combine(folder, $"conditions-{size}.png"));
            var label = field.LabelBounds("31");
            Assert.True(label.Height >= size + 2);
            window.MouseMove(label.Center);
            Assert.Equal("Bound, Rooted", ToolTip.GetTip(field));
            Assert.Same(HudTheme.Hand, field.Cursor);

            State("stunned='1' webbed='1' dazed='1' calm='1'");
            Assert.Equal("Stunned, Webbed, Bound, Rooted, Dazed, Calm", ToolTip.GetTip(field));
            Room("");
            Assert.Equal("Stunned, Webbed, Dazed, Calm", ToolTip.GetTip(field));
            State("bind='1' rooted='1'");
            Assert.Equal("Bound, Rooted", ToolTip.GetTip(field));
            State("");
            Assert.Null(ToolTip.GetTip(field));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(150, false)]
    [InlineData(150, true)]
    [InlineData(120, true)]
    public void Hazard_signs_and_overflow_block_both_buttons_only_inside_the_signs(int width, bool selected)
    {
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Sarnel");
        vm.Hud.ShowBattleCompass = true;
        var trolls = Enumerable.Range(31, 3).Select(id => $"<pushBold/><a exist='{id}' noun='troll'>forest troll</a><popBold/>");
        var mist = Enumerable.Range(100, 16).Select(id => $"<a exist='{id}' noun='cloud'>rolling mist cloud</a>");
        void Room(IEnumerable<string> objects) => vm.ReceiveText($"<component id='room objs'>You also see {string.Join(", ", objects)}.</component>\n");
        Room(trolls.Concat(mist));
        foreach (var id in Enumerable.Range(31, 3))
            vm.ReceiveText($"<crtrStatus exist='{id}' hostile='1' stunned='1' health='84' maxhealth='120'/>\n");

        if (selected)
            vm.ReceiveText("<dialogData id='combat'><dropDownBox id='dDBTarget' content_value='#32,#33,#31'/></dialogData>\n");
        var menus = new List<string>();
        var looks = 0;
        var field = new BattleScene(vm, (foe, _) => menus.Add(foe.Id), _ => Assert.Fail("Unexpected compass command"));
        field.LookRequested += () => looks++;
        var window = new Window { Content = field, Width = width, Height = 120 };
        void ClickBoth(Point point)
        {
            window.MouseMove(point);
            foreach (var button in new[] { MouseButton.Left, MouseButton.Right })
            {
                window.MouseDown(point, button);
                window.MouseUp(point, button);
            }
        }

        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            if (Environment.GetEnvironmentVariable("IRONMANTLE_BATTLE_PICTURES") is { Length: > 0 } folder)
                frame!.Save(Path.Combine(folder, $"overlap-{width}-{selected}.png"));
            var first = new Point(28, 81);
            var overflow = new Point(field.HazardSigns[^1].Box.Left + 2, 75);
            Assert.True(field.HazardSigns[0].Box.Contains(first));
            Assert.True(field.HazardSigns[^1].Box.Contains(overflow));
            var before = vm.StatusLines.Count;
            ClickBoth(first);
            ClickBoth(overflow);
            Assert.Equal(field.HazardSigns[^1].Tip, ToolTip.GetTip(field));
            Assert.Empty(menus);
            Assert.Equal(0, looks);
            Assert.Equal(before, vm.StatusLines.Count);

            if (selected)
            {
                var label = field.LabelBounds("32");
                Assert.True(label.Height >= 14);
                Assert.DoesNotContain(field.HazardSigns, sign => sign.Box.Intersects(label));
                window.MouseMove(label.Center);
                Assert.Equal("Stunned", ToolTip.GetTip(field));
                return;
            }

            Room(trolls);
            using var clear = window.CaptureRenderedFrame();
            ClickBoth(first);
            ClickBoth(overflow);
            Assert.Equal(["32"], menus);
            Assert.Equal(2, looks);
            Assert.True(vm.StatusLines.Count > before);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(630, 275, false)]
    [InlineData(630, 275, true)]
    [InlineData(286, 160, true)]
    [InlineData(286, 160, false)]
    [InlineData(180, 260, true)]
    [InlineData(120, 260, false)]
    [InlineData(120, 260, true)]
    public void Hazard_signs_preserve_duplicates_reveal_long_names_and_clear_on_navigation(int width, int height, bool compass)
    {
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Tressa");
        vm.Hud.ShowBattleCompass = compass;
        vm.Hud.HideDead = true;
        vm.Hud.Look = "cleric/male_1";
        vm.ReceiveText("<nav rm='7'/>\n");
        var menus = new List<string>();
        var field = new BattleScene(vm, (foe, _) => menus.Add(foe.Id), _ => Assert.Fail("Unexpected command"));
        var window = new Window { Content = field, Width = width, Height = height };
        void Room(params string[] names)
        {
            var entries = names.Select((name, i) => $"<a exist='{i+100}' noun='cloud'>{name}</a>");
            vm.ReceiveText($"<component id='room objs'>You also see {string.Join(", ", entries)}.</component>\n");
        }
        try
        {
            window.Show();
            Assert.Empty(field.HazardSigns);
            const string longName = "billowing cloud of shimmering violet sparks";
            Room(longName);
            var single = Assert.Single(field.HazardSigns);
            Assert.False(single.Box.Intersects(field.PeopleBounds));
            window.MouseMove(single.Box.Center);
            Assert.Equal(longName, ToolTip.GetTip(field));
            window.MouseDown(single.Box.Center, MouseButton.Right);
            window.MouseUp(single.Box.Center, MouseButton.Right);
            Assert.Empty(menus);

            Room("mist", "mist");
            Assert.Null(ToolTip.GetTip(field));
            if (width >= 286) Assert.Equal(["mist", "mist"], field.HazardSigns.Select(sign => sign.Tip));
            Room();
            Assert.Empty(field.HazardSigns);

            var many = Enumerable.Range(1, 16).Select(i => $"cloud {i}").ToArray();
            vm.ReceiveText("<crtrStatus exist='31' dead='1'/>\n");
            vm.ReceiveText("<component id='room objs'><pushBold/><a exist='31' noun='troll'>forest troll</a><popBold/>, " +
                "<pushBold/><a exist='32' noun='troll'>forest troll</a><popBold/>, " +
                string.Join(", ", many.Select((name, i) => $"<a exist='{i+100}' noun='cloud'>{name}</a>")) + ".</component>\n" +
                "<crtrStatus exist='32' hostile='1' health='84' maxhealth='120' stunned='1'/>\n");
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            if (Environment.GetEnvironmentVariable("IRONMANTLE_BATTLE_PICTURES") is { Length: > 0 } folder)
                frame.Save(Path.Combine(folder, $"hazards-{width}-{compass}.png"));
            var signs = field.HazardSigns;
            Assert.Equal(many, signs.SelectMany(sign => sign.Tip.Split('\n')));
            foreach (var sign in signs)
            {
                Assert.False(sign.Box.Intersects(field.PeopleBounds));
                Assert.False(sign.Box.Intersects(field.DeadBounds(width)));
                Assert.InRange(sign.Box.Right, 0, width);
            }
            var troll = new Point(width * 0.745, height * 0.90);
            window.MouseMove(troll);
            Assert.Equal("Stunned", ToolTip.GetTip(field));
            window.MouseDown(troll, MouseButton.Right);
            window.MouseUp(troll, MouseButton.Right);
            Assert.Equal(["32"], menus);
            var last = signs[^1];
            window.MouseMove(last.Box.Center);
            Assert.Equal(last.Tip, ToolTip.GetTip(field));
            Assert.Contains(many[^1], last.Tip);
            vm.ReceiveText("<nav rm='9'/>\n");
            Assert.Empty(vm.Game.Hazards);
            Assert.Empty(field.HazardSigns);
            Assert.Null(ToolTip.GetTip(field));
            Room("blue cloud");
            Assert.Equal("blue cloud", Assert.Single(field.HazardSigns).Tip);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(180, true)]
    [InlineData(120, false)]
    [InlineData(286, true)]
    public void Dead_count_moves_below_the_header_only_when_needed(int width, bool compass)
    {
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Emrin");
        vm.Hud.ShowBattleCompass = compass;
        vm.Hud.HideDead = true;
        vm.ReceiveText("<component id='room objs'><pushBold/><a exist='31' noun='troll'>forest troll</a><popBold/></component>\n" +
                       "<crtrStatus exist='31' dead='1'/>\n");
        var field = new BattleScene(vm, (_, _) => { }, _ => { });
        var window = new Window { Content = field, Width = width, Height = 260 };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            var dead = field.DeadBounds(field.Bounds.Width);
            Assert.True(dead.Width > 0);
            Assert.Equal(width - 6, dead.Right, 6);
            Assert.False(dead.Intersects(field.PeopleBounds));
            if (width < 200) Assert.True(dead.Top > field.PeopleBounds.Bottom);
            else Assert.Equal(6, dead.Top);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Room_counts_follow_players_group_and_hiding_independently_of_targeting()
    {
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Lisven");
        var field = new BattleScene(vm, (_, _) => { }, _ => { });
        var window = new Window { Content = field, Width = 286, Height = 160 };
        try
        {
            window.Show();
            Assert.Equal((0, 0), field.People);
            Assert.Equal(6, field.PeopleBounds.X);
            vm.ReceiveText("<component id='room players'>Also here: <a exist='-1' noun='Lisven'>Lisven</a>, " +
                "<a exist='-2' noun='Tirra'>Lady Tirra</a>, <a exist='-3' noun='Vern'>Vern</a>, " +
                "<a exist='-3' noun='vern'>Vern</a></component>\n");
            Assert.Equal((2, 0), field.People);
            vm.ReceiveText("You are leading Tirra.\n<prompt time='1'>&gt;</prompt>\n");
            Assert.Equal((1, 0), field.People);
            vm.ReceiveText("You also see obvious signs of someone hiding and obvious signs of someone hiding.\n");
            Assert.Equal((1, 2), field.People);
            vm.SetGroupFilter("Absent");
            vm.SetGroupTargeting(true);
            vm.SetHideDead(true);
            vm.SetShowBattleCompass(true);
            using var frame = window.CaptureRenderedFrame();
            Assert.Equal((1, 2), field.People);
            var rose = Assert.Single(field.GetVisualDescendants().OfType<CompassRose>());
            var right = rose.TranslatePoint(new Point(88, 0), window)!.Value.X;
            Assert.InRange(field.PeopleBounds.Left, right + 2, right + 6);
            Assert.True(field.PeopleBounds.Right < field.Bounds.Width / 2);
            Assert.Same(field, window.InputHitTest(field.PeopleBounds.Center));
            vm.ReceiveText("<nav rm='93'/>\n<component id='room players'></component>\n");
            Assert.Equal((0, 0), field.People);
            vm.SetShowBattleCompass(false);
            Assert.Equal(6, field.PeopleBounds.X);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(630, 275)]
    [InlineData(286, 160)]
    public void Compass_follows_the_character_and_leaves_the_rest_of_the_scene_clickable(int width, int height)
    {
        using var vm = new MainWindowViewModel([]);
        var name = $"Merra{width}";
        vm.ActivateCharacter(name);
        var commands = new List<string>();
        var field = new BattleScene(vm, (_, _) => { }, commands.Add);
        var window = new Window { Content = field, Width = width, Height = height };
        try
        {
            window.Show();
            var rose = Assert.Single(field.GetVisualDescendants().OfType<CompassRose>());
            Assert.False(rose.IsEffectivelyVisible);
            vm.SetShowBattleCompass(true);
            Assert.True(HudSettings.Load(name).ShowBattleCompass);
            vm.ReceiveText("<compass><dir value='n'/><dir value='out'/></compass>\n");
            using var frame = window.CaptureRenderedFrame();
            Assert.True(rose.IsEffectivelyVisible);
            Assert.Equal(new Point(4, 4), rose.TranslatePoint(default, window));
            var end = rose.TranslatePoint(new Point(88, 62), window)!.Value;
            Assert.InRange(end.Y, 34, Math.Min(66, height * 0.25 + 5));
            Assert.Same(field, window.InputHitTest(new Point(end.X + 5, 16)));

            foreach (var (at, direction) in new[] { (new Point(31, 9), "north"), (new Point(74, 30), "out") })
            {
                var point = rose.TranslatePoint(at, window)!.Value;
                window.MouseMove(point);
                Assert.Equal(direction, ToolTip.GetTip(rose));
                Assert.Same(HudTheme.Hand, rose.Cursor);
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
            }
            Assert.Equal(["north", "out"], commands);
            vm.ActivateCharacter("Corwen");
            Assert.False(rose.IsEffectivelyVisible);
            vm.ActivateCharacter(name);
            Assert.True(rose.IsEffectivelyVisible);
            vm.SetShowBattleCompass(false);
            Assert.False(rose.IsEffectivelyVisible);
            Assert.False(HudSettings.Load(name).ShowBattleCompass);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(630, 275, 2, "<component id='room objs'>You see nothing.</component>")]
    [InlineData(286, 160, 7, "<nav rm='8'/>")]
    [InlineData(286, 160, 7, "<nav rm='8'/>", true)]
    public void Battlefield_draws_conditions_and_clears_hover_when_creatures_leave(int width, int height, int count, string change, bool compass = false)
    {
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Selvi");
        vm.Hud.ShowBattleCompass = compass;
        vm.ReceiveText("<nav rm='7'/>\n");
        var ids = Enumerable.Range(31, count).ToArray();
        var foes = ids.Select(id => $"<pushBold/>a <a exist='{id}' noun='troll'>forest troll</a><popBold/>");
        vm.ReceiveText($"<component id='room objs'>You also see {string.Join(", ", foes)}.</component>\n");
        foreach (var id in ids)
            vm.ReceiveText($"<crtrStatus exist='{id}' health='99' maxhealth='150' stunned='1' prone='1' bleeding='1' webbed='1' hostile='1'/>\n");
        vm.ReceiveText($"<dialogData id='combat'><dropDownBox id='dDBTarget' content_value='#{string.Join(",#", ids)}'/></dialogData>\n");
        var field = new BattleScene(vm, (_, _) => { }, _ => { });
        var window = new Window { Content = field, Width = width, Height = height };
        var theme = new Avalonia.Themes.Fluent.FluentTheme();
        Application.Current!.Styles.Add(theme);
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            if (Environment.GetEnvironmentVariable("IRONMANTLE_BATTLE_PICTURES") is { Length: > 0 } folder)
                frame.Save(Path.Combine(folder, $"battle-{width}{(compass ? "-compass" : "")}.png"));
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
