using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Ironmantle.Models;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>A banner for each of your other characters on this PC: health, state, roundtime and injuries.</summary>
public sealed class GroupBanner : HudWidget
{
    private const double Banner = 45;
    private const double IconSize = 20;

    private static readonly IBrush Calm = HudTheme.Solid("#2F7D55");
    private static readonly IBrush Trouble = HudTheme.Solid("#E0A02C");
    private static readonly IBrush Danger = HudTheme.Solid("#D3202C");
    private static readonly IBrush Fine = HudTheme.Down("#1D2229", "#14181D");
    private static readonly IBrush Alarm = HudTheme.Down("#3A171B", "#220E11");

    private readonly MainWindowViewModel _vm;

    public GroupBanner(MainWindowViewModel vm)
        : base(vm.Game, HudTopic.Room, timed: true)
    {
        _vm = vm;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _vm.GroupChanged += Refresh;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _vm.GroupChanged -= Refresh;
        base.OnDetachedFromVisualTree(e);
    }

    private void Refresh()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override string TimeKey() =>
        string.Join(',', _vm.GroupMembers.Select(member => GameState.SecondsLeft(member.RoundtimeEnds, DateTime.UtcNow)));

    protected override Size MeasureOverride(Size available) =>
        new(Finite(available.Width, 240), _vm.GroupMembers.Count == 0 ? 22 : _vm.GroupMembers.Count * (Banner + 1));

    private static bool IsDanger(GroupMember member) =>
        member.Health is > 0 and < 40 || member.Indicators.Contains("DEAD") || member.Indicators.Contains("BLEEDING");

    private static bool IsTrouble(GroupMember member) =>
        member.Indicators.Any(name => name is "STUNNED" or "WEBBED" or "PRONE" or "POISONED" or "DISEASED") || member.Injuries.Any(injury => injury is { Scar: false, Rank: > 1 });

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(HudTheme.Clear, new Rect(Bounds.Size));
        if (_vm.GroupMembers.Count == 0)
        {
            HudTheme.Text(context, "No other Ironmantle is playing.", HudTheme.Regular, 13, HudTheme.Dim, 6, 11, Bounds.Width - 10);
            return;
        }

        for (var i = 0; i < _vm.GroupMembers.Count; i++)
        {
            Draw(context, _vm.GroupMembers[i], new Rect(0, i * (Banner + 1), Bounds.Width, Banner));
        }
    }

    private void Draw(DrawingContext context, GroupMember member, Rect box)
    {
        var danger = IsDanger(member);
        context.FillRectangle(danger ? Alarm : Fine, box);
        context.FillRectangle(danger ? Danger : IsTrouble(member) ? Trouble : Calm, box.WithWidth(4));

        // First line: name, whatever is in effect, and roundtime.
        var mid = box.Y + 12;
        var right = box.Right - 6;
        var seconds = GameState.SecondsLeft(member.RoundtimeEnds, DateTime.UtcNow);
        if (seconds > 0)
        {
            right -= HudTheme.Text(context, $"RT {seconds}", HudTheme.Bold, 14, HudTheme.Solid("#FF9D9D"), right, mid, alignRight: true) + 8;
        }

        var states = StateStrip.InEffect(member.Indicators);
        var room = states.Count * (IconSize + 2);
        var x = 10 + HudTheme.Text(context, member.Name, HudTheme.CapsHeavy, 16, HudTheme.Gold, 10, mid, Math.Max(40, right - 14 - room)) + 6;
        foreach (var state in states)
        {
            if (x + IconSize > right)
            {
                break;
            }

            HudTheme.Art(context, state.Art, x, mid - (IconSize / 2), IconSize / 40);
            x += IconSize + 2;
        }

        if (member.RoomId.Length > 0 && Game.RoomId.Length > 0 && member.RoomId != Game.RoomId)
        {
            HudTheme.Text(context, "elsewhere", HudTheme.Regular, 13, HudTheme.Dim, right, mid, Math.Max(0, right - x), alignRight: true);
        }

        // Second line: health and mana, then the worst injuries that fit.
        // Narrow docks drop the labels: red is health, blue is mana.
        var bar = Math.Round(Math.Clamp(box.Width * 0.2, 44, 96));
        var labelled = bar >= 76;
        var y = box.Y + 24;
        HudTheme.Meter(context, new Rect(8, y, bar, 18), MeterStyle.Health, labelled ? "HP" : string.Empty, Now(member.HealthText), member.Health, labelled ? 24 : 0, showPercent: false);
        HudTheme.Meter(context, new Rect(8 + bar + 3, y, bar, 18), MeterStyle.Mana, labelled ? "MP" : string.Empty, Now(member.ManaText), member.Mana, labelled ? 24 : 0, showPercent: false);
        x = 8 + (bar * 2) + 11;
        mid = y + 9;
        var hurt = Worst(member).ToList();
        for (var i = 0; i < hurt.Count; i++)
        {
            var name = Paperdoll.ShortName(hurt[i].Area);
            var width = 19 + HudTheme.Label(name, HudTheme.Regular, 13, HudTheme.Ink).WidthIncludingTrailingWhitespace;
            var rest = hurt.Count - i;
            if (x + width + (rest > 1 ? 24 : 0) > box.Right - 4)
            {
                HudTheme.Text(context, $"+{rest}", HudTheme.Semi, 13, HudTheme.Gold, x, mid);
                break;
            }

            Paperdoll.Dot(context, new Point(x + 7, mid), hurt[i].Rank, hurt[i].Scar);
            HudTheme.Text(context, name, HudTheme.Regular, 13, HudTheme.Ink, x + 17, mid);
            x += width + 7;
        }
    }

    /// <summary>"123/150" is too long for a banner; the bar shows the rest.</summary>
    private static string Now(string text) => text.Split('/')[0].Trim();

    private static IEnumerable<GroupInjury> Worst(GroupMember member) =>
        member.Injuries.OrderBy(injury => injury.Scar).ThenByDescending(injury => injury.Rank);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var index = (int)(e.GetPosition(this).Y / (Banner + 1));
        if (index < 0 || index >= _vm.GroupMembers.Count)
        {
            ToolTip.SetTip(this, null);
            return;
        }

        var member = _vm.GroupMembers[index];
        var lines = new List<string> { $"{member.Name}: health {member.HealthText}, mana {member.ManaText}" };
        lines.AddRange(StateStrip.InEffect(member.Indicators).Select(state => state.Name));
        lines.AddRange(Worst(member).Select(injury => $"{Paperdoll.ShortName(injury.Area)}: rank {injury.Rank} {(injury.Scar ? "scar" : "wound")}"));
        ToolTip.SetTip(this, string.Join("\n", lines));
    }
}
