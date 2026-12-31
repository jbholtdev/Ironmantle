using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

public sealed partial class GroupBanner
{
    private static readonly Geometry Brain = Geometry.Parse(
        "M-6.6,0 C-6.9,-1.6 -6,-2.9 -4.7,-3.1 C-4.4,-4.6 -2.6,-5.3 -1.4,-4.9 " +
        "C-0.1,-6 1.8,-5.8 2.6,-4.7 C4.2,-4.8 5.3,-3.7 5.4,-2.5 " +
        "C7.1,-1.6 7,1.3 5.6,2 C5.5,4 3.7,4.6 2.1,3.6 L3.1,5.6 L1.2,5.9 L-0.4,3 " +
        "Q-2.6,3.6 -3.3,1.8 C-5.3,2.7 -6.4,1.6 -6.6,0 Z");
    private static readonly Geometry Folds = Geometry.Parse(
        "M-3.4,2 Q-3.3,-0.5 -1,-0.3 Q0.7,0 0.9,-1.7 M-0.3,3 Q1.3,0 5.8,1.9");
    private static readonly IPen Crease = new Pen(HudTheme.Solid("#9B5367"), 1, lineCap: PenLineCap.Round);
    private static readonly IBrush BrainInk = HudTheme.Solid("#FFB1C1");
    private static readonly IBrush PortraitBack = HudTheme.Down("#43505E", "#111720");
    private static readonly IBrush MindInk = HudTheme.Solid("#73E1D1");
    private static readonly IPen Frame = new Pen(HudTheme.BrassLine, 1);

    private static void DrawMind(DrawingContext context, double percent, double x, double mid)
    {
        var ink = percent >= 100 ? HudTheme.Gold : MindInk;
        var center = new Point(x + 10, mid);
        DrawRing(context, center, ink, Math.Clamp(percent / 100, 0, 1));
        using var move = context.PushTransform(Matrix.CreateScale(-0.86, 0.86) * Matrix.CreateTranslation(center.X, center.Y));
        context.DrawGeometry(BrainInk, null, Brain);
        context.DrawGeometry(null, Crease, Folds);
    }

    private void DrawVitals(DrawingContext context, GroupMember member, Rect box)
    {
        bool paired = _vm.Hud.GroupLayout == GroupLayout.Party;
        var top = box.Y + 25;
        var size = paired ? 35 : 72;
        double left = 10;
        if (box.Width >= (paired ? 176 : 210))
        {
            Portrait(context, member, new Rect(left, top, size, size));
            left += size + 7;
        }
        var width = Math.Max(0, box.Right - left - 6);
        var column = paired ? (width - 4) / 2 : width;
        void Bar(int i, string label, MeterStyle style, string? text, double value)
        {
            if (column < 36) return;
            var x = left + (paired ? (i % 2) * (column + 4) : 0);
            var y = top + (paired ? (i / 2) * 18 : i * 18.5);
            var bar = new Rect(x, y, column, 17);
            context.FillRectangle(HudTheme.Trough, bar);
            if (value > 0)
            {
                var fill = bar.WithWidth(column * Math.Min(value, 100) / 100);
                context.FillRectangle(style.Fill, fill);
                context.FillRectangle(style.Edge, fill.WithHeight(1));
            }
            var number = string.IsNullOrEmpty(text) ? "—" : column < 105 ? Now(text) : text;
            if (column >= 62) HudTheme.Text(context, label, HudTheme.Bold, 11, HudTheme.White, x + 5, bar.Center.Y);
            HudTheme.Text(context, number, HudTheme.Semi, 13, HudTheme.White, bar.Right - 5, bar.Center.Y, column - (column >= 62 ? 28 : 8), true);
        }
        Bar(0, "HP", MeterStyle.Health, member.HealthText, member.Health);
        Bar(1, "MP", MeterStyle.Mana, member.ManaText, member.Mana);
        Bar(2, "ST", MeterStyle.Stamina, member.Stamina?.Text, member.Stamina?.Percent ?? 0);
        Bar(3, "SP", MeterStyle.Spirit, member.Spirit?.Text, member.Spirit?.Percent ?? 0);
    }

    private readonly Dictionary<(string Name, string Look, string Figure), Sprite> _portraits = [];

    private void ForgetPortraits()
    {
        _portraits.Clear();
        RefreshArt();
    }

    private void Portrait(DrawingContext context, GroupMember member, Rect box)
    {
        context.DrawRectangle(PortraitBack, null, box, 3, 3);
        var key = (member.Name, member.Look, _vm.Hud.Figure);
        if (!_portraits.TryGetValue(key, out var sprite))
        {
            var look = ArtLibrary.LookNamed(member.Name) ?? member.Look;
            if (_portraits.Count >= 40) _portraits.Clear();
            _portraits[key] = sprite = ArtLibrary.CharacterSprite(look.Length == 0 ? ArtLibrary.DefaultLook(_vm.Hud.Figure) : look);
        }
        var frame = sprite.Frames(Sprite.Idle).FirstOrDefault();
        if (frame is null)
        {
            var first = HudTheme.Label(member.Name[..Math.Min(1, member.Name.Length)], HudTheme.CapsHeavy, box.Height * 0.58, HudTheme.Gold);
            context.DrawText(first, box.Center - new Point(first.Width / 2, first.Height / 2));
        }
        else
        {
            // Center the upper body inside the occupied part of the sprite's transparent canvas.
            var edge = frame.Source.Width;
            var crop = Math.Clamp(frame.Box.Height * 0.48, 0.25, 1);
            var x = Math.Clamp(0.5 - crop / 2, 0, 1 - crop);
            var y = Math.Clamp(frame.Box.Top - 0.02, 0, 1 - crop);
            context.DrawImage(frame.Image, new Rect(frame.Source.X + edge * x, frame.Source.Y + edge * y, edge * crop, edge * crop), box);
        }
        context.DrawRectangle(null, Frame, box.Deflate(0.5), 3, 3);
    }

    private static string TimeLeft(GroupEffect effect, DateTime now)
    {
        if (effect.EndsAt is not { } end) return "";
        var seconds = GameState.SecondsLeft(end, now);
        return seconds >= 3600 ? $"{seconds / 3600}h {seconds / 60 % 60}m" : $"{seconds / 60}:{seconds % 60:00}";
    }

    internal static IEnumerable<GroupEffect> Active(GroupMember member, DateTime now) =>
        (member.Effects ?? []).Where(e => e.EndsAt is null || e.EndsAt > now);

    private string EffectKey(GroupMember member, DateTime now)
    {
        if (_vm.Hud.GroupLayout == GroupLayout.Compact || member.Effects is null) return "";
        var active = Active(member, now);
        var next = active.FirstOrDefault(e => e.Harmful);
        return $"{active.Count()}-{(next is null ? "" : TimeLeft(next, now))}";
    }

    private static double DrawEffects(DrawingContext context, GroupMember member, double x, double mid, double right)
    {
        if (member.Effects is null) return x;
        var now = DateTime.UtcNow;
        var effects = Active(member, now).ToList();
        var bad = effects.Count(e => e.Harmful);
        foreach (var (count, direction, ink) in new[] { (effects.Count - bad, "↑", BountyDone), (bad, "↓", BountyFailed) })
        {
            var color = count > 0 ? ink : HudTheme.Dim;
            x += HudTheme.Text(context, direction + " " + count, HudTheme.Bold, 14, color, x, mid) + 10;
        }
        if (effects.FirstOrDefault(e => e.Harmful) is { } next)
        {
            var time = TimeLeft(next, now);
            var room = right - x - (member.Injuries.Count > 0 ? 32 : 0);
            var timer = HudTheme.Label(time, HudTheme.Bold, 13, Lost);
            if (room > timer.Width)
            {
                x += HudTheme.Text(context, next.Name, HudTheme.Semi, 13, Lost, x, mid, room - timer.Width - 8) + 5;
                x += HudTheme.Text(context, time, HudTheme.Bold, 13, Lost, x, mid) + 10;
            }
        }
        return x;
    }

    private static IEnumerable<string> EffectTips(GroupMember member)
    {
        var now = DateTime.UtcNow;
        if (member.Stamina is { } st) yield return $"Stamina {st.Text}";
        if (member.Spirit is { } sp) yield return $"Spirit {sp.Text}";
        var effects = Active(member, now).ToList();
        foreach (var effect in effects.Where(e => e.Harmful))
            yield return $"↓ {effect.Name}  {TimeLeft(effect, now)}";
        if (effects.Any(e => !e.Harmful))
            yield return "↑ " + string.Join(", ", effects.Where(e => !e.Harmful).Select(e => e.Name));
    }
}
