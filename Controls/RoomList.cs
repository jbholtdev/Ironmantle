using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>
/// Who and what is here: how many people outside your group and how many hiding, then hazards, monsters
/// and everything harmless. Click a line to target it; targeting a hazard goes for whoever made it.
/// </summary>
public sealed class RoomList : HudWidget
{
    private const double Row = 21;
    private const double NameX = 26;

    private static readonly IBrush Aimed = HudTheme.Across("#5E1119", "#2A1015");
    private static readonly IBrush Rule = HudTheme.Solid("#1C2027");
    private static readonly IBrush Head = HudTheme.Solid("#14181D");
    private static readonly IBrush Hostile = HudTheme.Solid("#FF9A9A");
    private static readonly IBrush Condition = HudTheme.Solid("#F3BD63");
    private static readonly IBrush Warning = HudTheme.Solid("#FFC64D");
    private static readonly IBrush Harmless = HudTheme.Solid("#7F8B9B");

    // Each is drawn in a square of 14.
    private static readonly Geometry HazardIcon = Geometry.Parse("F0 M7,0.5 L14,13.5 H0 Z M6.1,4.8 V9.2 H7.9 V4.8 Z M6.1,10.4 V12 H7.9 V10.4 Z");
    private static readonly Geometry MonsterIcon = Geometry.Parse("M4,0.5 C3.8,5 2.8,9.5 0.5,13.5 C4.4,10 6,5.5 5.8,0.5 Z M8.4,0.5 C8.2,5 7.2,9.5 4.9,13.5 C8.8,10 10.4,5.5 10.2,0.5 Z M12.8,0.5 C12.6,5 11.6,9.5 9.3,13.5 C13,10 14.4,5.5 14,0.5 Z");
    private static readonly Geometry DeadIcon = Geometry.Parse("F0 M7,0.5 C3.4,0.5 1,2.9 1,6 C1,8 2,9.4 3.6,10.2 V13.5 H10.4 V10.2 C12,9.4 13,8 13,6 C13,2.9 10.6,0.5 7,0.5 Z M3.2,5 H6 V8 H3.2 Z M8,5 H10.8 V8 H8 Z");
    private static readonly Geometry HarmlessIcon = Geometry.Parse("F0 M7,2.5 L11.5,7 L7,11.5 L2.5,7 Z M7,4.9 L4.9,7 L7,9.1 L9.1,7 Z");

    private readonly MainWindowViewModel _vm;
    private readonly Action<string> _send;
    private readonly Action<Foe, PointerEventArgs> _menu;
    private int _hover = -1;

    public RoomList(MainWindowViewModel vm, Action<string> send, Action<Foe, PointerEventArgs> menu)
        : base(vm.Game, HudTopic.Foes | HudTopic.CreatureStates | HudTopic.Room)
    {
        _vm = vm;
        _send = send;
        _menu = menu;
    }

    private enum Kind
    {
        Hazard,
        Monster,
        Dead,
        Harmless
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _vm.GroupChanged += Refresh;
        _vm.Highlighter.Changed += Refresh;
        _vm.HudLoaded += Refresh;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _vm.GroupChanged -= Refresh;
        _vm.Highlighter.Changed -= Refresh;
        _vm.HudLoaded -= Refresh;
        base.OnDetachedFromVisualTree(e);
    }

    private void Refresh()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    private Kind KindOf(Foe foe) =>
        foe.Status.Contains("dead", StringComparison.OrdinalIgnoreCase) || Game.CreatureStates.GetValueOrDefault(foe.Id)?.Flags.Contains("dead") == true ? Kind.Dead
        : foe.IsTarget || Game.CreatureStates.GetValueOrDefault(foe.Id)?.Flags.Contains("hostile") == true ? Kind.Monster
        : Kind.Harmless;

    private List<(Kind Kind, Foe Foe)> Rows() =>
        Game.Hazards.Select(hazard => (Kind.Hazard, hazard))
            .Concat(Game.Creatures.Select(foe => (KindOf(foe), foe)))
            .Where(row => !(_vm.Hud.HideSpirits && row.Item1 == Kind.Harmless))
            .OrderBy(row => row.Item1)
            .ToList();

    // Always room for one line under the counts, so an empty room says so.
    protected override Size MeasureOverride(Size available) =>
        new(Finite(available.Width, 200), (Math.Max(1, Rows().Count) + 1) * Row);

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(HudTheme.Clear, new Rect(Bounds.Size));
        context.FillRectangle(Head, new Rect(0, 0, Bounds.Width, Row));
        var others = _vm.Strangers().Count;
        var x = 7 + HudTheme.Text(context, "Others:", HudTheme.Regular, 13, HudTheme.Dim, 7, Row / 2) + 5;
        x += HudTheme.Text(context, others.ToString(), HudTheme.Bold, 13, others > 0 ? HudTheme.Gold : HudTheme.Dim, x, Row / 2) + 18;
        x += HudTheme.Text(context, "Hidden:", HudTheme.Regular, 13, HudTheme.Dim, x, Row / 2) + 5;
        HudTheme.Text(context, Game.HiddenPeople.ToString(), HudTheme.Bold, 13, Game.HiddenPeople > 0 ? Warning : HudTheme.Dim, x, Row / 2);

        var rows = Rows();
        if (rows.Count == 0)
        {
            HudTheme.Text(context, "Nothing else here", HudTheme.Regular, 13, HudTheme.Dim, 7, Row * 1.5);
            return;
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var (kind, foe) = rows[i];
            var box = new Rect(0, (i + 1) * Row, Bounds.Width, Row);
            if (foe.IsCurrent)
            {
                context.FillRectangle(Aimed, box);
            }
            else if (i == _hover)
            {
                context.FillRectangle(Rule, box);
            }

            context.FillRectangle(Rule, new Rect(0, box.Bottom - 1, box.Width, 1));
            var (icon, ink) = kind switch
            {
                Kind.Hazard => (HazardIcon, Warning),
                Kind.Monster => (MonsterIcon, Hostile),
                Kind.Dead => (DeadIcon, HudTheme.Dim),
                _ => (HarmlessIcon, Harmless)
            };
            using (context.PushTransform(Matrix.CreateTranslation(6, box.Center.Y - 7.5)))
            {
                context.DrawGeometry(ink, null, icon);
            }

            var status = HudTheme.Text(context, foe.Status, HudTheme.Regular, 13, kind == Kind.Dead ? HudTheme.Dim : Condition, box.Right - 7, box.Center.Y, box.Width / 2, alignRight: true);
            DrawName(context, foe.Name, foe.IsCurrent ? HudTheme.White : ink, box.Center.Y, box.Width - NameX - 12 - status);
        }
    }

    /// <summary>The name with your highlights on it.</summary>
    private void DrawName(DrawingContext context, string name, IBrush ink, double midY, double width)
    {
        if (width < 4 || name.Length == 0)
        {
            return;
        }

        var label = HudTheme.Label(name, HudTheme.Regular, 14, ink, width);
        var origin = new Point(NameX, midY - (label.Height / 2));
        var at = 0;
        foreach (var piece in _vm.Highlighter.Apply(new FeedLineViewModel(string.Empty, [new FeedTextSegmentViewModel(name, ink)], ink), quiet: true).Segments)
        {
            label.SetForegroundBrush(piece.Foreground, at, piece.Text.Length);
            if (piece.Background is { } back && label.BuildHighlightGeometry(origin, at, piece.Text.Length) is { } behind)
            {
                context.DrawGeometry(back, null, behind);
            }

            at += piece.Text.Length;
        }

        context.DrawText(label, origin);
    }

    /// <summary>The line under the mouse: -1 for the counts.</summary>
    private static int RowAt(Point at) => (int)Math.Floor(at.Y / Row) - 1;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var rows = Rows();
        var row = RowAt(e.GetPosition(this));
        var on = row >= 0 && row < rows.Count;
        Cursor = on ? HudTheme.Hand : Cursor.Default;
        var strangers = _vm.Strangers();
        ToolTip.SetTip(this, row < 0 ? strangers.Count > 0 ? string.Join(", ", strangers) : "Nobody outside your group"
            : !on ? null
            : rows[row].Kind == Kind.Hazard ? $"Target whoever made the {rows[row].Foe.Name}"
            : $"Target {rows[row].Foe.Name}");
        if (row != _hover)
        {
            _hover = row;
            InvalidateVisual();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = -1;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var rows = Rows();
        var row = RowAt(e.GetPosition(this));
        if (row < 0 || row >= rows.Count)
        {
            return;
        }

        var button = e.GetCurrentPoint(this).Properties;
        if (button.IsLeftButtonPressed)
        {
            _send($"target #{rows[row].Foe.Id}");
            e.Handled = true;
        }
        else if (button.IsRightButtonPressed)
        {
            _menu(rows[row].Foe, e);
            e.Handled = true;
        }
    }
}
