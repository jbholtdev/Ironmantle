using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Ironmantle.Controls;
using Ironmantle.Services;

namespace Ironmantle.Views;

/// <summary>Group Assist: its start and stop button on the Group panel's title bar, and its settings, opened from that panel's menu.</summary>
public sealed partial class HudView
{
    private static readonly Geometry StartMark = Geometry.Parse("M1,0 L11,5.5 L1,11 Z");
    private static readonly Geometry StopMark = Geometry.Parse("M0,0 H10 V10 H0 Z");

    /// <summary>A green arrow while helping is off, a red square while it is on. For all windows, like the setting.</summary>
    private Control AssistSwitch()
    {
        var icon = new Avalonia.Controls.Shapes.Path { Width = 11, Height = 11, VerticalAlignment = VerticalAlignment.Center };
        var button = HudTheme.FlatButton(string.Empty, () => _vm.ChangeAssist(now => now.On = !_vm.Assist.On), "hud-fold");
        button.Content = icon;
        void Show()
        {
            var on = _vm.Assist.On;
            icon.Data = on ? StopMark : StartMark;
            icon.Fill = on ? HudTheme.Solid("#E5484D") : HudTheme.Solid("#46C46A");
            var words = on ? "Stop Group Assist" : "Start Group Assist";
            ToolTip.SetTip(button, words + ", for all your windows");
            Avalonia.Automation.AutomationProperties.SetName(button, words);
        }

        button.AttachedToVisualTree += (_, _) =>
        {
            Show();
            _vm.AssistChanged += Show;
        };
        button.DetachedFromVisualTree += (_, _) => _vm.AssistChanged -= Show;
        Show();
        return button;
    }

    internal NumericUpDown AssistWait()
    {
        var wait = new NumericUpDown
        {
            Minimum = AssistSettings.ShortestWait,
            Maximum = AssistSettings.LongestWait,
            Increment = 0.1m,
            NumberFormat = NumberFormatInfo.InvariantInfo,
            ParsingNumberStyle = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            ClipValueToMinMax = true,
            Value = _vm.Assist.RetrySeconds,
            Width = 110,
            VerticalAlignment = VerticalAlignment.Center
        };
        wait.ValueChanged += (_, e) =>
        {
            if (e.NewValue is { } seconds)
            {
                var limited = AssistSettings.LimitWait(seconds);
                if (limited != seconds)
                {
                    wait.Value = limited;
                    return;
                }

                _vm.ChangeAssist(now => now.RetrySeconds = limited);
            }
        };
        ToolTip.SetTip(wait, "Wait 0.1 to 120 seconds before repeating the same help for the same person. Type .5 for half a second. Extra digits after two decimal places are dropped. Roundtime and spell limits still apply.");
        return wait;
    }

    private void ShowAssist(Control from)
    {
        var settings = _vm.Assist;
        var body = new StackPanel { Width = 320, Spacing = 1, Margin = new Thickness(2, 0, 16, 0) };
        void Title(string text) => body.Children.Add(new TextBlock { Text = text, Classes = { "caps-title" }, Margin = new Thickness(0, body.Children.Count == 0 ? 0 : 8, 0, 2) });
        void Note(string text) => body.Children.Add(new TextBlock { Text = text, Foreground = HudTheme.Muted, FontSize = 13, TextWrapping = TextWrapping.Wrap });
        void Check(string text, string tip, bool on, Action<AssistSettings, bool> set)
        {
            var check = new CheckBox { Content = text, IsChecked = on, MinHeight = 26, Padding = new Thickness(6, 0, 0, 0) };
            ToolTip.SetTip(check, tip);
            check.IsCheckedChanged += (_, _) => _vm.ChangeAssist(now => set(now, check.IsChecked == true));
            body.Children.Add(check);
        }

        Title("Group Assist");
        Check("Help my group", "Your characters help everyone in their in-game group who is in the same room. For all your windows.", settings.On, (now, on) => now.On = on);
        Check("Open my group for my characters", "When your group is closed and somebody from your !im groups, or with an Ironmantle here, tries to join: GROUP OPEN. They have to try again.", settings.OpenGroup, (now, on) => now.OpenGroup = on);
        Title("Pull up");
        Check("Lying down or asleep", "PULL, from somebody standing and out of roundtime", settings.Pull, (now, on) => now.Pull = on);
        Check("Sitting", "PULL", settings.PullSitting, (now, on) => now.PullSitting = on);
        Check("Kneeling", "Leave this off if somebody in the group kneels to use a crossbow", settings.PullKneeling, (now, on) => now.PullKneeling = on);
        Title("Effects");
        Check("Stunned: Stun Relief (108)", "3 mana", settings.Unstun, (now, on) => now.Unstun = on);
        Check("Webbed: Untrammel (209)", "9 mana", settings.Unweb, (now, on) => now.Unweb = on);
        Check("Poisoned: Unpoison (114)", "14 mana. The game shows this only for characters with an Ironmantle here.", settings.Unpoison, (now, on) => now.Unpoison = on);
        Check("Diseased: Undisease (113)", "13 mana. The game shows this only for characters with an Ironmantle here.", settings.Undisease, (now, on) => now.Undisease = on);
        Check("Overexerted, or still down: Adrenal Surge (1107)", "7 mana. Also for somebody who is still lying down after two pulls.", settings.Surge, (now, on) => now.Surge = on);
        Title("Optional");
        Check("Stunned or webbed: Troubadour's Rally (1040)", "40 mana. Only when two or more are stunned or webbed, or nobody knows the smaller spell, and at most every 30 seconds.", settings.Rally, (now, on) => now.Rally = on);

        body.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0),
            Children = { new TextBlock { Text = "Seconds before trying again", VerticalAlignment = VerticalAlignment.Center }, AssistWait() }
        });

        Title("Exclude");
        Note("These characters never help, but still get help.");
        var names = new WrapPanel { Orientation = Orientation.Horizontal };
        var name = new TextBox { Watermark = "Character's name", Width = 200 };
        void Add()
        {
            if (name.Text?.Trim() is { Length: > 0 } added)
            {
                _vm.SetExcluded(added, true);
                name.Text = string.Empty;
                Fill();
            }
        }

        name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Add();
                e.Handled = true;
            }
        };
        body.Children.Add(names);
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 4, 0, 0), Children = { name, HudTheme.FlatButton("Add", Add, "hud-choice") } });
        Fill();

        Title("Who can cure");
        var team = _vm.AssistTeam();
        if (team.Count == 0)
        {
            Note("Nobody is logged in here.");
        }

        foreach (var member in team)
        {
            var known = AssistPlanner.Spells.Where(spell => member.Spells.Contains(spell.Number)).Select(spell => spell.Number).ToList();
            Note($"{member.Name}: {(known.Count == 0 ? "none of these spells" : string.Join(", ", known))}{(settings.Excludes(member.Name) ? " (excluded)" : string.Empty)}");
        }

        Note("The game lists a character's spells when they log in.");
        IronFlyout(new ScrollViewer { MaxHeight = 700, Width = 338, Content = body }).ShowAt(from);

        void Fill()
        {
            names.Children.Clear();
            foreach (var excluded in _vm.Assist.Excluded.ToList())
            {
                var chip = HudTheme.FlatButton(excluded + "  ×", () =>
                {
                    _vm.SetExcluded(excluded, false);
                    Fill();
                }, "hud-choice");
                chip.Margin = new Thickness(0, 2, 6, 2);
                ToolTip.SetTip(chip, $"Let {excluded} help again");
                names.Children.Add(chip);
            }
        }
    }

    private void ShowMemberMenu(string name, PointerEventArgs click)
    {
        var item = Item("Exclude from helping", () => _vm.SetExcluded(name, !_vm.Assist.Excludes(name)));
        item.ToggleType = MenuItemToggleType.CheckBox;
        item.IsChecked = _vm.Assist.Excludes(name);
        var items = new List<Control> { Note(name), item };
        if (_vm.ShownMembers.FirstOrDefault(member => member.Name == name) is { } member && _vm.DisarmsOf(member).Count > 0)
        {
            items.Add(Item("Clear disarmed", () => _vm.ClearDisarms(member)));
        }

        items.AddRange(ScriptItems(_vm.WhoIs(name)));
        OpenMenu(click.GetPosition(this), items);
    }
}
