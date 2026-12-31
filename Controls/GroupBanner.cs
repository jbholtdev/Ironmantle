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

/// <summary>A banner for each of your characters on this PC, this window's own only if you want it: health, state, roundtime and injuries.</summary>
public sealed partial class GroupBanner : HudWidget
{
    private double HeightOf(GroupMember member) => member.Guest ? 45 : _vm.Hud.GroupLayout switch
    {
        GroupLayout.Portraits => 120,
        GroupLayout.Party => 83,
        _ => 45
    };

    private GroupMember? MemberAt(double y)
    {
        if (y < 0) return null;
        foreach (var member in _vm.ShownMembers)
        {
            y -= HeightOf(member) + 1;
            if (y < 0) return member;
        }
        return null;
    }

    private const double RingWidth = 22;
    private const int BurdenLevels = 9;

    private static readonly IBrush LightLoad = HudTheme.Solid("#A4A9B0");
    private static readonly IBrush MiddlingLoad = HudTheme.Solid("#FFB15C");
    private static readonly IBrush HeavyLoad = HudTheme.Solid("#FF7A66");
    private static readonly IPen Unlit = new Pen(HudTheme.Solid("#3E444D"), 2.5);
    private static readonly Geometry DownArrow = Geometry.Parse("M-1.5,-4.5 H1.5 V0 H4 L0,4.5 L-4,0 H-1.5 Z");
    private static readonly Geometry[] BurdenRing = Enumerable.Range(0, BurdenLevels).Select(Segment).ToArray();

    private static readonly IBrush BountyWaiting = HudTheme.Solid("#A4A9B0");
    private static readonly IBrush BountyActive = HudTheme.Solid("#5AA9FF");
    private static readonly IBrush BountyDone = HudTheme.Solid("#4FD07F");
    private static readonly IBrush BountyFailed = HudTheme.Solid("#FF6B6B");

    private const double IconSize = 20;
    private const double RoundtimeSize = 22;

    private static readonly IBrush Calm = HudTheme.Solid("#2F7D55");
    private static readonly IBrush Trouble = HudTheme.Solid("#E0A02C");
    private static readonly IBrush Danger = HudTheme.Solid("#D3202C");
    private static readonly IBrush Link = HudTheme.Solid("#8FBCFF");
    private static readonly IBrush Lost = HudTheme.Solid("#FF6B6B");
    private static readonly IBrush Fine = HudTheme.Down("#1D2229", "#14181D");
    private static readonly IBrush Alarm = HudTheme.Down("#3A171B", "#220E11");

    private static readonly IBrush RoundtimeFill = HudTheme.Solid("#4A1318");
    private static readonly IPen RoundtimeRing = new Pen(HudTheme.Solid("#E5404B"), 2);

    private readonly MainWindowViewModel _vm;
    private readonly List<(Rect Box, long Room, string Title, string Tip)> _rooms = [];
    private LichMaps? _maps;

    /// <summary>A right-click on somebody, by name.</summary>
    public event Action<string, PointerEventArgs>? MenuRequested;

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
        ArtLibrary.Loaded += RefreshArt;
        ArtLibrary.LooksChanged += ForgetPortraits;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _vm.GroupChanged -= Refresh;
        _vm.HudLoaded -= Refresh;
        ArtLibrary.Loaded -= RefreshArt;
        ArtLibrary.LooksChanged -= ForgetPortraits;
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
        if (_maps is not { IsCurrent: true } && _vm.ShownMembers.Count > 0)
        {
            _ = LearnRoomNumbersAsync();
        }

        Redraw();
    }

    private void RefreshArt()
    {
        if (_vm.Hud.GroupLayout != GroupLayout.Compact) InvalidateVisual();
    }

    protected override string TimeKey()
    {
        var now = DateTime.UtcNow;
        return string.Join(',', _vm.ShownMembers.Select(m =>
            $"{GameState.SecondsLeft(m.RoundtimeEnds, now)}/{EffectKey(m, now)}"));
    }

    protected override Size MeasureOverride(Size available) =>
        new(Finite(available.Width, 240), Math.Max(22, _vm.ShownMembers.Sum(member => HeightOf(member) + 1)));

    private static bool IsDanger(GroupMember member) =>
        member.Health is > 0 and < 40 || member.Indicators.Contains("DEAD") || member.Indicators.Contains("BLEEDING");

    private static bool IsTrouble(GroupMember member) =>
        member.Indicators.Any(name => name is "STUNNED" or "WEBBED" or "PRONE" or "POISONED" or "DISEASED") || member.Disarms.Count > 0 || member.Injuries.Any(injury => injury is { Scar: false, Rank: > 1 });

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

        double top = 0;
        foreach (var member in shown)
        {
            var height = HeightOf(member);
            Draw(context, member, new Rect(0, top, Bounds.Width, height));
            top += height + 1;
        }
    }

    private void Draw(DrawingContext context, GroupMember member, Rect box)
    {
        var danger = IsDanger(member);
        var disarms = _vm.DisarmsOf(member);
        var apart = IsApart(member);
        context.FillRectangle(danger || apart ? Alarm : Fine, box);
        context.FillRectangle(danger || apart ? Danger : IsTrouble(member with { Disarms = disarms }) ? Trouble : Calm, box.WithWidth(4));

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
        var bounty = _vm.Hud.HideBounties ? null : member.Bounty;
        var rings = (bounty is null ? 0 : RingWidth) + (member.Mind is null ? 0 : RingWidth);
        var lost = disarms.Count == 0 || disarms[^1].RoomId == Game.RoomId || disarms[^1].RoomId == member.RoomId
            ? null : HudTheme.Label(RoomText(disarms[^1].RoomId), HudTheme.Semi, 14, Lost);

        // Make the two long-lived rings easy to find when conditions come and go.
        var space = Math.Max(18, right - 16 - rings);
        var otherIcons = (states.Count * (IconSize + 2)) + (member.Burden > 0 ? RingWidth : 0)
            + (disarms.Count == 0 ? 0 : IconSize + 3 + (lost is null ? 0 : lost.Width + 7));
        var nameWidth = Math.Clamp(space - otherIcons, Math.Min(64, space), space);
        var x = 10 + HudTheme.Text(context, member.Name, HudTheme.CapsHeavy, 16, HudTheme.Gold, 10, mid, nameWidth) + 6;
        if (member.Mind is { } mind && x + RingWidth <= right + 2)
        {
            DrawMind(context, mind.Percent, x + 2, mid);
            x += RingWidth;
        }

        if (bounty is not null && x + RingWidth <= right + 2)
        {
            DrawBounty(context, bounty, x + 2, mid);
            x += RingWidth;
        }

        if (disarms.Count > 0 && x + IconSize <= right)
        {
            var sword = x;
            HudTheme.Art(context, HudArt.Disarmed, x, mid - (IconSize / 2), IconSize / 40);
            x += IconSize + 3;
            var destination = disarms[^1].RoomId == Game.RoomId ? null : RoomOf(disarms[^1].RoomId);
            if (lost is not null && x + lost.Width <= right)
            {
                context.DrawText(lost, new Point(x, mid - (lost.Height / 2)));
                if (destination.HasValue) context.FillRectangle(Lost, new Rect(x, mid + 8, lost.Width, 1));
                x += lost.Width + 7;
            }

            if (destination is { } place)
            {
                _rooms.Add((new Rect(sword, box.Y, x - sword, 23), place, $"to where {member.Name} was disarmed", $"{DisarmText(disarms[^1])}\nClick to walk there"));
            }
        }

        foreach (var state in states)
        {
            if (x + IconSize > right)
            {
                break;
            }

            HudTheme.Art(context, state.Art, x, mid - (IconSize / 2), IconSize / 40);
            x += IconSize + 2;
        }

        if (member.Burden > 0 && x + RingWidth <= right + 2)
        {
            DrawBurden(context, member.Burden, x + 2, mid);
        }

        if (member.Guest)
        {
            HudTheme.Text(context, WhereIs(member), HudTheme.Regular, 13, HudTheme.Dim, 10, box.Y + 33, box.Width - 16);
            return;
        }

        // Second line: health and mana, the worst injuries that fit, and the room at the far right.
        // Narrow docks drop the labels: red is health, blue is mana.
        var y = box.Bottom - 21;
        if (_vm.Hud.GroupLayout == GroupLayout.Compact)
        {
            var bar = Math.Round(Math.Clamp(box.Width * 0.2, 44, 96));
            var labelled = bar >= 76;
            HudTheme.Meter(context, new Rect(8, y, bar, 18), MeterStyle.Health, labelled ? "HP" : string.Empty, Now(member.HealthText), member.Health, labelled ? 24 : 0, showPercent: false);
            HudTheme.Meter(context, new Rect(8 + bar + 3, y, bar, 18), MeterStyle.Mana, labelled ? "MP" : string.Empty, Now(member.ManaText), member.Mana, labelled ? 24 : 0, showPercent: false);
            x = 8 + (bar * 2) + 11;
        }
        else
        {
            DrawVitals(context, member, box);
            x = 10;
        }
        mid = y + 9;
        right = box.Right - 6;
        if (ShowRoom(member, Game.RoomId))
        {
            var number = RoomOf(member.RoomId);
            // A red banner is for danger or for somebody who is not with you. The number tells which.
            var ink = apart ? Lost : number is not null ? Link : HudTheme.Dim;
            var wide = HudTheme.Text(context, RoomText(member.RoomId), HudTheme.Semi, 14, ink, right, mid, alignRight: true);
            if (number is { } room)
            {
                context.FillRectangle(ink, new Rect(right - wide, mid + 8, wide, 1));
                _rooms.Add((new Rect(right - wide - 5, y - 1, wide + 10, 22), room, $"to {member.Name}", $"Walk to {member.Name}, room {room}"));
            }

            right -= wide + 8;
        }

        if (_vm.Hud.GroupLayout != GroupLayout.Compact)
            x = DrawEffects(context, member, x, mid, right);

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

    /// <summary>One piece of the ring around the arrow, clockwise from the top.</summary>
    private static Geometry Segment(int index)
    {
        const double radius = 8.5;
        const double gap = 14;
        const double step = 360.0 / BurdenLevels;
        static Point At(double degrees) => new(radius * Math.Sin(degrees * Math.PI / 180), -radius * Math.Cos(degrees * Math.PI / 180));
        var arc = new StreamGeometry();
        using var draw = arc.Open();
        draw.BeginFigure(At((index * step) + (gap / 2)), isFilled: false);
        draw.ArcTo(At(((index + 1) * step) - (gap / 2)), new Size(radius, radius), 0, isLargeArc: false, SweepDirection.Clockwise);
        draw.EndFigure(isClosed: false);
        return arc;
    }

    /// <summary>A small arrow pointing down in a ring with a piece lit for each level: one for Light, up to nine.</summary>
    private static void DrawBurden(DrawingContext context, int level, double x, double mid)
    {
        var ink = level >= 6 ? HeavyLoad : level >= 3 ? MiddlingLoad : LightLoad;
        var lit = new Pen(ink, 2.5);
        using (context.PushTransform(Matrix.CreateTranslation(x + 10, mid)))
        {
            context.DrawGeometry(ink, null, DownArrow);
            for (var i = 0; i < BurdenLevels; i++)
            {
                context.DrawGeometry(null, i < level ? lit : Unlit, BurdenRing[i]);
            }
        }
    }

    /// <summary>A B in a ring that fills up in blue as the bounty goes on, and closes in green when it is done.</summary>
    private static void DrawBounty(DrawingContext context, GroupBounty bounty, double x, double mid)
    {
        var ink = bounty.State switch
        {
            BountyState.Done => BountyDone,
            BountyState.Failed => BountyFailed,
            BountyState.Active => BountyActive,
            _ => BountyWaiting
        };
        var center = new Point(x + 10, mid);
        DrawRing(context, center, ink, BountyPart(bounty));
        var letter = HudTheme.Label("B", HudTheme.Bold, 11, ink);
        context.DrawText(letter, new Point(center.X - (letter.Width / 2), center.Y - (letter.Height / 2)));
    }

    private static void DrawRing(DrawingContext context, Point center, IBrush ink, double part)
    {
        const double radius = 8.5;
        var lit = new Pen(ink, 2.5);
        context.DrawEllipse(null, part >= 1 ? lit : Unlit, center, radius, radius);
        if (part is > 0 and < 1)
        {
            var end = part * 2 * Math.PI;
            var arc = new StreamGeometry();
            using (var draw = arc.Open())
            {
                draw.BeginFigure(center + new Point(0, -radius), isFilled: false);
                draw.ArcTo(center + new Point(radius * Math.Sin(end), -radius * Math.Cos(end)), new Size(radius, radius), 0, isLargeArc: part > 0.5, SweepDirection.Clockwise);
                draw.EndFigure(isClosed: false);
            }

            context.DrawGeometry(null, lit, arc);
        }
    }

    /// <summary>How much of the ring is lit, from 0 to 1. A bounty with one thing to do has nothing in between.</summary>
    internal static double BountyPart(GroupBounty bounty) => bounty.State switch
    {
        BountyState.Done or BountyState.Failed => 1,
        BountyState.Active when bounty.Total > 1 => Math.Clamp((double)bounty.Done / bounty.Total, 0, 0.97),
        _ => 0
    };

    internal static string BountyText(GroupBounty bounty)
    {
        var target = bounty.Target.Length == 0 ? string.Empty : $", {bounty.Target}";
        return bounty.State switch
        {
            BountyState.Active => $"Bounty: {bounty.Kind}{target}{(bounty.Total > 1 ? $", {bounty.Done:N0} of {bounty.Total:N0}" : string.Empty)}",
            BountyState.Assigned => $"Bounty: {bounty.Kind}, not started",
            _ => $"{bounty.Kind}{target}"
        };
    }

    internal static bool ShowRoom(GroupMember member, string here) =>
        !member.Me && !member.Guest && member.RoomId.Length > 0 && member.RoomId != here;

    /// <summary>In a different room from this window's character.</summary>
    private bool IsApart(GroupMember member) =>
        member.Guest ? member.RoomId.Length == 0 && Game.HiddenPeople == 0 : member.RoomId.Length > 0 && Game.RoomId.Length > 0 && member.RoomId != Game.RoomId;

    /// <summary>The game does not say where a guest is, only who is in this room and that somebody hides.</summary>
    private string WhereIs(GroupMember member) =>
        (member.RoomId.Length > 0 ? "Here" : Game.HiddenPeople > 0 ? "Hiding, or not here" : "Not here") + " - no Ironmantle on this PC";

    /// <summary>Lich's number for the room, or null if it is not in Lich's map.</summary>
    private long? RoomOf(string roomId) =>
        long.TryParse(roomId, out var id) && _maps?.LichIds.TryGetValue(id, out var lich) == true ? lich : null;

    private string RoomText(string roomId) => RoomOf(roomId)?.ToString() ?? (roomId.Length == 0 ? "?" : "u" + roomId);

    private string DisarmText(GroupDisarm disarm) =>
        $"Disarmed{(disarm.Item.Length == 0 ? string.Empty : " of " + disarm.Item)} in room {RoomText(disarm.RoomId)}";

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetPosition(this);
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed && MemberAt(at.Y) is { } member)
        {
            MenuRequested?.Invoke(member.Name, e);
            e.Handled = true;
            return;
        }

        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && _rooms.FirstOrDefault(room => room.Box.Contains(at)) is { Title: not null } spot)
        {
            _vm.TravelTo(spot.Room, spot.Title);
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
        Cursor = spot.Title is null ? Cursor.Default : HudTheme.Hand;
        if (spot.Title is not null)
        {
            ToolTip.SetTip(this, spot.Tip);
            return;
        }

        if (MemberAt(at.Y) is not { } member)
        {
            ToolTip.SetTip(this, null);
            return;
        }

        var lines = new List<string> { member.Guest ? $"{member.Name}: {WhereIs(member)}" : $"{member.Name}: health {member.HealthText}, mana {member.ManaText}" };
        lines.AddRange(StateStrip.InEffect(member.Indicators).Select(state => state.Name));
        if (member.Mind is { } mind)
            lines.Add($"Mind {mind.Percent:0}%  {mind.Text}".TrimEnd());
        if (_vm.Hud.GroupLayout != GroupLayout.Compact)
            lines.AddRange(EffectTips(member));
        lines.AddRange(_vm.DisarmsOf(member).Select(DisarmText));
        if (IsApart(member) && !member.Guest)
        {
            lines.Add("In another room");
        }

        if (member.Burden > 0)
        {
            lines.Add($"Encumbrance: {member.BurdenText} ({member.Burden} of 9)");
        }

        if (member.Bounty is { } bounty && !_vm.Hud.HideBounties)
        {
            lines.Add(BountyText(bounty));
        }

        lines.AddRange(Worst(member).Select(injury => $"{Paperdoll.ShortName(injury.Area)}: rank {injury.Rank} {(injury.Scar ? "scar" : "wound")}"));
        ToolTip.SetTip(this, string.Join("\n", lines));
    }
}
