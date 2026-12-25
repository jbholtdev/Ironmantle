using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>A banner for each of your other characters on this PC: health, state, roundtime and injuries.</summary>
public sealed class GroupBanner : HudWidget
{
    private const double Banner = 45;
    private const double IconSize = 20;
    private const double RoundtimeSize = 22;

    private static readonly IBrush Calm = HudTheme.Solid("#2F7D55");
    private static readonly IBrush Trouble = HudTheme.Solid("#E0A02C");
    private static readonly IBrush Danger = HudTheme.Solid("#D3202C");
    private static readonly IBrush Link = HudTheme.Solid("#8FBCFF");
    private static readonly IBrush Lost = HudTheme.Solid("#FF9D9D");
    private static readonly IBrush Fine = HudTheme.Down("#1D2229", "#14181D");
    private static readonly IBrush Alarm = HudTheme.Down("#3A171B", "#220E11");

    private static readonly IBrush RoundtimeFill = HudTheme.Solid("#4A1318");
    private static readonly IPen RoundtimeRing = new Pen(HudTheme.Solid("#E5404B"), 2);
    private static readonly IPen Apart = new Pen(HudTheme.Solid("#E5303C"), 2);

    private readonly MainWindowViewModel _vm;
    private readonly List<(Rect Box, long Room, string Name)> _rooms = [];
    private LichMaps? _maps;

    public GroupBanner(MainWindowViewModel vm)
        : base(vm.Game, HudTopic.Room, timed: true)
    {
        _vm = vm;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _vm.GroupChanged += Refresh;
        _vm.HudLoaded += Refresh;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _vm.GroupChanged -= Refresh;
        _vm.HudLoaded -= Refresh;
        base.OnDetachedFromVisualTree(e);
    }

    private async Task LearnRoomNumbersAsync()
    {
        try
        {
            if (await LichMapStore.LoadAsync() is { } maps && maps != _maps)
            {
                _maps = maps;
                InvalidateVisual();
            }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // The game's own numbers show instead.
        }
    }

    private void Refresh()
    {
        if (_vm.GroupMembers.Count > 0 && _maps is not { Rooms.Count: > 0 })
        {
            _ = LearnRoomNumbersAsync();
        }

        Redraw();
    }

    protected override string TimeKey() =>
        string.Join(',', _vm.ShownMembers.Select(member => GameState.SecondsLeft(member.RoundtimeEnds, DateTime.UtcNow)));

    protected override Size MeasureOverride(Size available) =>
        new(Finite(available.Width, 240), Math.Max(22, _vm.ShownMembers.Count * (Banner + 1)));

    private static bool IsDanger(GroupMember member) =>
        member.Health is > 0 and < 40 || member.Indicators.Contains("DEAD") || member.Indicators.Contains("BLEEDING");

    private static bool IsTrouble(GroupMember member) =>
        member.Indicators.Any(name => name is "STUNNED" or "WEBBED" or "PRONE" or "POISONED" or "DISEASED") || member.Injuries.Any(injury => injury is { Scar: false, Rank: > 1 });

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(HudTheme.Clear, new Rect(Bounds.Size));
        _rooms.Clear();
        var shown = _vm.ShownMembers;
        if (shown.Count == 0)
        {
            var none = _vm.GroupMembers.Count == 0 ? "No other Ironmantle is playing."
                : _vm.Hud.GroupFilter == MainWindowViewModel.MyGroup ? "Nobody in your group has Ironmantle open."
                : $"Nobody in @{_vm.Hud.GroupFilter} is playing.";
            HudTheme.Text(context, none, HudTheme.Regular, 13, HudTheme.Dim, 6, 11, Bounds.Width - 10);
            return;
        }

        for (var i = 0; i < shown.Count; i++)
        {
            Draw(context, shown[i], new Rect(0, i * (Banner + 1), Bounds.Width, Banner));
        }
    }

    private void Draw(DrawingContext context, GroupMember member, Rect box)
    {
        var danger = IsDanger(member);
        context.FillRectangle(danger ? Alarm : Fine, box);
        context.FillRectangle(danger ? Danger : IsTrouble(member) ? Trouble : Calm, box.WithWidth(4));

        if (IsApart(member))
        {
            context.DrawRectangle(Apart, box.Deflate(1));
        }

        // First line: name, whatever is in effect and roundtime.
        var mid = box.Y + 12;
        var right = box.Right - 6;
        var seconds = GameState.SecondsLeft(member.RoundtimeEnds, DateTime.UtcNow);
        if (seconds > 0)
        {
            var center = new Point(right - (RoundtimeSize / 2), mid);
            context.DrawEllipse(RoundtimeFill, RoundtimeRing, center, (RoundtimeSize / 2) - 1, (RoundtimeSize / 2) - 1);
            var count = HudTheme.Label(seconds.ToString(), HudTheme.Bold, seconds > 99 ? 10 : 13, HudTheme.White);
            context.DrawText(count, new Point(center.X - (count.Width / 2), center.Y - (count.Height / 2)));
        }

        // The circle's place is kept when it is empty, so the icons never move.
        right -= RoundtimeSize + 6;
        var states = StateStrip.InEffect(member.Indicators);
        var icons = states.Count * (IconSize + 2);
        var x = 10 + HudTheme.Text(context, member.Name, HudTheme.CapsHeavy, 16, HudTheme.Gold, 10, mid, Math.Max(40, right - 14 - icons)) + 6;
        foreach (var state in states)
        {
            if (x + IconSize > right)
            {
                break;
            }

            HudTheme.Art(context, state.Art, x, mid - (IconSize / 2), IconSize / 40);
            x += IconSize + 2;
        }

        // Second line: health and mana, the worst injuries that fit, and the room at the far right.
        // Narrow docks drop the labels: red is health, blue is mana.
        var bar = Math.Round(Math.Clamp(box.Width * 0.2, 44, 96));
        var labelled = bar >= 76;
        var y = box.Y + 24;
        HudTheme.Meter(context, new Rect(8, y, bar, 18), MeterStyle.Health, labelled ? "HP" : string.Empty, Now(member.HealthText), member.Health, labelled ? 24 : 0, showPercent: false);
        HudTheme.Meter(context, new Rect(8 + bar + 3, y, bar, 18), MeterStyle.Mana, labelled ? "MP" : string.Empty, Now(member.ManaText), member.Mana, labelled ? 24 : 0, showPercent: false);
        x = 8 + (bar * 2) + 11;
        mid = y + 9;
        right = box.Right - 6;
        if (member.RoomId.Length > 0)
        {
            var number = RoomOf(member);
            var ink = number is null ? HudTheme.Dim : IsApart(member) ? Lost : Link;
            var wide = HudTheme.Text(context, number?.ToString() ?? "u" + member.RoomId, HudTheme.Semi, 14, ink, right, mid, alignRight: true);
            if (number is { } room)
            {
                context.FillRectangle(ink, new Rect(right - wide, mid + 8, wide, 1));
                _rooms.Add((new Rect(right - wide - 5, y - 1, wide + 10, box.Bottom - y + 1), room, member.Name));
            }

            right -= wide + 8;
        }

        var hurt = Worst(member).ToList();
        for (var i = 0; i < hurt.Count; i++)
        {
            var name = Paperdoll.ShortName(hurt[i].Area);
            var width = 19 + HudTheme.Label(name, HudTheme.Regular, 13, HudTheme.Ink).WidthIncludingTrailingWhitespace;
            var rest = hurt.Count - i;
            if (x + width + (rest > 1 ? 24 : 0) > right)
            {
                HudTheme.Text(context, $"+{rest}", HudTheme.Semi, 13, HudTheme.Gold, x, mid);
                break;
            }

            Paperdoll.Dot(context, new Point(x + 7, mid), hurt[i].Rank, hurt[i].Scar);
            HudTheme.Text(context, name, HudTheme.Regular, 13, HudTheme.Ink, x + 17, mid);
            x += width + 7;
        }
    }

    /// <summary>In a different room from this window's character.</summary>
    private bool IsApart(GroupMember member) =>
        member.RoomId.Length > 0 && Game.RoomId.Length > 0 && member.RoomId != Game.RoomId;

    /// <summary>Lich's number for the room, or null if it is not in Lich's map.</summary>
    private long? RoomOf(GroupMember member) =>
        long.TryParse(member.RoomId, out var id) && _maps?.LichIds.TryGetValue(id, out var lich) == true ? lich : null;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetPosition(this);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && _rooms.FirstOrDefault(room => room.Box.Contains(at)) is { Name: not null } spot)
        {
            _vm.TravelTo(spot.Room, $"to {spot.Name}");
            e.Handled = true;
        }
    }
    /// <summary>"123/150" is too long for a banner; the bar shows the rest.</summary>
    private static string Now(string text) => text.Split('/')[0].Trim();

    private static IEnumerable<GroupInjury> Worst(GroupMember member) =>
        member.Injuries.OrderBy(injury => injury.Scar).ThenByDescending(injury => injury.Rank);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        var spot = _rooms.FirstOrDefault(room => room.Box.Contains(at));
        Cursor = spot.Name is null ? Cursor.Default : HudTheme.Hand;
        if (spot.Name is not null)
        {
            ToolTip.SetTip(this, $"Walk to {spot.Name}, room {spot.Room}");
            return;
        }

        var shown = _vm.ShownMembers;
        var index = (int)(at.Y / (Banner + 1));
        if (index < 0 || index >= shown.Count)
        {
            ToolTip.SetTip(this, null);
            return;
        }

        var member = shown[index];
        var lines = new List<string> { $"{member.Name}: health {member.HealthText}, mana {member.ManaText}" };
        lines.AddRange(StateStrip.InEffect(member.Indicators).Select(state => state.Name));
        lines.AddRange(Worst(member).Select(injury => $"{Paperdoll.ShortName(injury.Area)}: rank {injury.Rank} {(injury.Scar ? "scar" : "wound")}"));
        ToolTip.SetTip(this, string.Join("\n", lines));
    }
}
