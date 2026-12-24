using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>A drawn control that repaints when its part of the game state changes, and on a clock if it shows time.</summary>
public abstract class HudWidget : Control
{
    private static readonly DispatcherTimer Clock = new() { Interval = TimeSpan.FromMilliseconds(200) };

    private readonly HudTopic _topics;
    private readonly bool _timed;
    private string _shownTime = string.Empty;

    protected HudWidget(GameState game, HudTopic topics, bool timed = false)
    {
        Game = game;
        _topics = topics;
        _timed = timed;
        ClipToBounds = true;
        UseLayoutRounding = true;
    }

    protected GameState Game { get; }

    /// <summary>What the time display currently reads; the control repaints only when this changes.</summary>
    protected virtual string TimeKey() => string.Empty;

    protected virtual void OnGameChanged()
    {
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Game.Changed += OnChanged;
        if (_timed)
        {
            Clock.Tick += OnTick;
            Clock.Start();
        }

        OnGameChanged();
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Game.Changed -= OnChanged;
        Clock.Tick -= OnTick;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnChanged(HudTopic topics)
    {
        if ((topics & _topics) == 0)
        {
            return;
        }

        OnGameChanged();
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var time = TimeKey();
        if (time == _shownTime)
        {
            return;
        }

        _shownTime = time;
        OnGameChanged();
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected static double Finite(double value, double fallback) => double.IsFinite(value) ? value : fallback;
}

public sealed record MeterRow(string Label, MeterStyle Style, Func<GameState, Gauge> Read);

/// <summary>One or more labelled bars, stacked or side by side.</summary>
public sealed class MeterStack(GameState game, HudTopic topic, bool sideBySide, double rowHeight, double labelWidth, params MeterRow[] rows)
    : HudWidget(game, topic)
{
    public static readonly MeterRow[] Vitals =
    [
        new("HP", MeterStyle.Health, game => Of(game, "health")),
        new("Mana", MeterStyle.Mana, game => Of(game, "mana")),
        new("Stam", MeterStyle.Stamina, game => Of(game, "stamina")),
        new("Spirit", MeterStyle.Spirit, game => Of(game, "spirit"))
    ];

    private static Gauge Of(GameState game, string id) => game.Vitals.GetValueOrDefault(id, Gauge.Empty);

    protected override Size MeasureOverride(Size available) =>
        new(Finite(available.Width, 200), sideBySide ? rowHeight : (rowHeight * rows.Length) + rows.Length - 1);

    public override void Render(DrawingContext context)
    {
        var step = sideBySide ? (Bounds.Width + 1) / rows.Length : rowHeight + 1;
        for (var i = 0; i < rows.Length; i++)
        {
            var gauge = rows[i].Read(Game);
            var box = sideBySide
                ? new Rect(Math.Round(i * step), 0, Math.Round((i + 1) * step) - Math.Round(i * step) - 1, rowHeight)
                : new Rect(0, i * step, Bounds.Width, rowHeight);

            // With four across a narrow window there is no room for the percentage as well.
            HudTheme.Meter(context, box, rows[i].Style, rows[i].Label, gauge.Text, gauge.Percent, labelWidth, box.Width > 150);
        }
    }
}

/// <summary>Roundtime (red) and cast time (blue) as blocks that go out one a second.</summary>
public sealed class TimerStrip(GameState game) : HudWidget(game, HudTopic.Timers, timed: true)
{
    private static readonly IBrush RoundFill = HudTheme.Down("#B02A35", "#761620");
    private static readonly IBrush CastFill = HudTheme.Down("#2A5CB4", "#17366F");
    private static readonly IPen RoundEdge = new Pen(HudTheme.Solid("#8F2A33"));
    private static readonly IPen CastEdge = new Pen(HudTheme.Solid("#2F5CA0"));

    private (int Round, int Cast) Left()
    {
        var now = DateTime.UtcNow;
        return (GameState.SecondsLeft(Game.RoundtimeEnds, now), GameState.SecondsLeft(Game.CastEnds, now));
    }

    protected override string TimeKey() => Left().ToString();

    public override void Render(DrawingContext context)
    {
        var (round, cast) = Left();
        var area = new Rect(Bounds.Size).Deflate(3);
        var both = round > 0 && cast > 0;
        var height = both ? (area.Height - 2) / 2 : area.Height;
        if (round > 0)
        {
            Row(context, area.WithHeight(height), round, RoundFill, RoundEdge, HudTheme.Solid("#FF9D9D"));
        }

        if (cast > 0)
        {
            Row(context, new Rect(area.X, both ? area.Y + height + 2 : area.Y, area.Width, height), cast, CastFill, CastEdge, HudTheme.Solid("#A9CCFF"));
        }
    }

    private static void Row(DrawingContext context, Rect area, int seconds, IBrush fill, IPen edge, IBrush ink)
    {
        // Long timers squeeze the blocks rather than run into the number.
        var step = Math.Min(15, (area.Width - 40) / seconds);
        var width = Math.Max(1, step - (step > 5 ? 2 : 1));

        // Never more blocks than there are pixels, however wrong a time the game or a script sends.
        for (var i = 0; i < Math.Min(seconds, area.Width); i++)
        {
            var block = new Rect(area.X + (i * step), area.Y, width, area.Height);
            context.FillRectangle(fill, block);
            if (width > 4)
            {
                context.DrawRectangle(edge, block.Deflate(0.5));
            }
        }

        HudTheme.Text(context, seconds.ToString(), HudTheme.CapsHeavy, area.Height > 20 ? 17 : 15, ink, area.Right - 5, area.Center.Y, alignRight: true);
    }
}

/// <summary>Your posture, then an icon for each condition that is in effect and nothing for those that aren't.</summary>
public sealed class StateStrip(GameState game) : HudWidget(game, HudTopic.Status)
{
    private const double Icon = 32;
    private const double Step = 34;

    private static readonly (string Indicator, string Name, ArtShape[] Art)[] Postures =
    [
        ("PRONE", "Lying down", HudArt.Prone), ("KNEELING", "Kneeling", HudArt.Kneeling), ("SITTING", "Sitting", HudArt.Sitting)
    ];

    private static readonly (string Indicator, string Name, ArtShape[] Art)[] Conditions =
    [
        ("DEAD", "Dead", HudArt.Dead), ("STUNNED", "Stunned", HudArt.Stun), ("BLEEDING", "Bleeding", HudArt.Bleed),
        ("POISONED", "Poisoned", HudArt.Poison), ("DISEASED", "Diseased", HudArt.Disease), ("WEBBED", "Webbed", HudArt.Web),
        ("HIDDEN", "Hidden", HudArt.Hidden), ("INVISIBLE", "Invisible", HudArt.Invis), ("JOINED", "Grouped", HudArt.Group)
    ];

    private static readonly (string Indicator, string Name, ArtShape[] Art) Upright = ("STANDING", "Standing", HudArt.Standing);

    private List<(string Indicator, string Name, ArtShape[] Art)> Shown()
    {
        var posture = Postures.FirstOrDefault(item => Game.Indicators.Contains(item.Indicator), Upright);
        return [posture, .. Conditions.Where(item => Game.Indicators.Contains(item.Indicator))];
    }

    /// <summary>For the group banner: what is out of the ordinary, posture included. Being in a group is not news there.</summary>
    internal static List<(string Name, ArtShape[] Art)> InEffect(ICollection<string> indicators) =>
        Postures.Concat(Conditions)
            .Where(item => item.Indicator != "JOINED" && indicators.Contains(item.Indicator))
            .Select(item => (item.Name, item.Art))
            .ToList();

    private int Columns(double width) => Math.Max(1, (int)((width - 12) / Step));

    protected override Size MeasureOverride(Size available)
    {
        var width = Finite(available.Width, 240);
        var rows = (Shown().Count + Columns(width) - 1) / Columns(width);
        return new Size(width, (rows * Step) - 1);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(HudTheme.Clear, new Rect(Bounds.Size));
        var shown = Shown();
        var columns = Columns(Bounds.Width);
        for (var i = 0; i < shown.Count; i++)
        {
            HudTheme.Art(context, shown[i].Art, 8 + (i % columns * Step), 2 + (i / columns * Step), Icon / 40);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        ToolTip.SetTip(this, string.Join(", ", Shown().Select(item => item.Name)));
    }
}

/// <summary>What you are holding, and the spell you have ready.</summary>
public sealed class HandsList(GameState game) : HudWidget(game, HudTopic.Hands)
{
    private const double Row = 21;

    protected override Size MeasureOverride(Size available) => new(Finite(available.Width, 240), (Row * 3) + 4);

    public override void Render(DrawingContext context)
    {
        (string Tag, string Value, ArtShape[] Art)[] rows =
            [("Left", Game.LeftHand, HudArt.Left), ("Right", Game.RightHand, HudArt.Right), ("Prep", Game.PreparedSpell, HudArt.Prep)];
        for (var i = 0; i < rows.Length; i++)
        {
            var mid = 2 + (Row * (i + 0.5));
            HudTheme.Art(context, rows[i].Art, 6, mid - 9.5, 0.95);
            HudTheme.Text(context, rows[i].Tag, HudTheme.Regular, 13, HudTheme.Dim, 30, mid);
            var empty = rows[i].Value.Length == 0;
            HudTheme.Text(context, empty ? "none" : rows[i].Value, HudTheme.Semi, 15, empty ? HudTheme.Dim : HudTheme.White, 71, mid, Bounds.Width - 77);
        }
    }
}

/// <summary>
/// The body from the front and the back, with a numbered dot on each hurt spot: red for wounds, amber for
/// scars. Click a dot to CURE that place.
/// </summary>
public sealed class Paperdoll : HudWidget
{
    private const double Scale = 0.86;
    private const double Tall = 148;
    private const double FiguresWidth = 144;
    private const double FrontX = 36;
    private const double BackX = 108;

    // Places on a figure, in its artwork's units; the middle of the body is at 108.
    private static readonly (string Id, string Name, Side Side, double X, double Y)[] Spots =
    [
        ("head", "Head", Side.Front, 108, 12), ("neck", "Neck", Side.Front, 108, 30.5), ("chest", "Chest", Side.Front, 108, 49), ("abdomen", "Abdomen", Side.Front, 108, 73),
        ("rightArm", "Right arm", Side.Front, 81, 61), ("leftArm", "Left arm", Side.Front, 135, 61), ("rightHand", "Right hand", Side.Front, 73, 97),
        ("leftHand", "Left hand", Side.Front, 143, 97), ("rightLeg", "Right leg", Side.Front, 98, 114), ("leftLeg", "Left leg", Side.Front, 118, 114),
        ("rightEye", "Right eye", Side.Eyes, -10, 0), ("leftEye", "Left eye", Side.Eyes, 10, 0), ("back", "Back", Side.Back, 108, 50), ("nsys", "Nerves", Side.Back, 108, 80)
    ];

    private readonly Action<string> _send;
    private bool _female;
    private string? _hover;

    public Paperdoll(GameState game, Action<string> send)
        : base(game, HudTopic.Injuries)
    {
        _send = send;
    }

    private enum Side
    {
        Front,
        Back,
        Eyes
    }

    public bool Female
    {
        get => _female;
        set
        {
            _female = value;
            InvalidateVisual();
        }
    }

    /// <summary>Below 1 when the panel is too small for the figures at full size.</summary>
    private double Zoom => Math.Clamp(Math.Min(Bounds.Height / Tall, Bounds.Width / FiguresWidth), 0.2, 1);

    private double Left => (Bounds.Width - (FiguresWidth * Zoom)) / 2;

    protected override Size MeasureOverride(Size available) => new(Finite(available.Width, FiguresWidth), Tall);

    private Point Center((string Id, string Name, Side Side, double X, double Y) spot)
    {
        if (spot.Side == Side.Eyes)
        {
            return new Point(Left + ((((FrontX + BackX) / 2) + spot.X) * Zoom), 13 * Zoom);
        }

        var x = spot.X;
        if (_female && (spot.Id.EndsWith("Arm", StringComparison.Ordinal) || spot.Id.EndsWith("Hand", StringComparison.Ordinal)))
        {
            x += x < 108 ? 4 : -4;
        }

        return new Point(Left + (((spot.Side == Side.Front ? FrontX : BackX) + ((x - 108) * Scale)) * Zoom), (1 + (spot.Y * Scale)) * Zoom);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(HudTheme.Clear, new Rect(Bounds.Size));
        HudTheme.Art(context, _female ? HudArt.Female : HudArt.Male, Left + ((FrontX - (108 * Scale)) * Zoom), Zoom, Scale * Zoom);
        HudTheme.Art(context, _female ? BodyArt.FemaleBack : BodyArt.MaleBack, Left + ((BackX - (108 * Scale)) * Zoom), Zoom, Scale * Zoom);
        foreach (var spot in Spots.Where(spot => spot.Side == Side.Eyes))
        {
            var eye = Center(spot);
            HudTheme.Art(context, BodyArt.Eye, eye.X, eye.Y, 0.52 * Zoom);
        }

        foreach (var spot in Spots)
        {
            if (!Game.Injuries.TryGetValue(spot.Id, out var injury))
            {
                continue;
            }

            var at = Center(spot);
            if (spot.Id == _hover)
            {
                context.DrawEllipse(HudTheme.White, null, at, 9.5, 9.5);
            }

            Dot(context, at, injury.Rank, injury.Scar);
        }
    }

    /// <summary>Red with the rank for a wound, amber for a scar.</summary>
    internal static void Dot(DrawingContext context, Point center, int rank, bool scar)
    {
        context.DrawEllipse(HudTheme.Solid(scar ? "#F7AB25" : "#D3202C"), new Pen(HudTheme.Solid("#0B0D10")), center, 7.5, 7.5);
        var number = HudTheme.Label(rank.ToString(), HudTheme.Bold, 12, HudTheme.Solid(scar ? "#1A1204" : "#FFFFFF"));
        context.DrawText(number, new Point(center.X - (number.Width / 2), center.Y - (number.Height / 2)));
    }

    internal static string ShortName(string id) =>
        (Spots.FirstOrDefault(spot => spot.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).Name ?? id)
        .Replace("Right ", "R ", StringComparison.Ordinal)
        .Replace("Left ", "L ", StringComparison.Ordinal);

    /// <summary>The place under the mouse.</summary>
    private (string Id, string Name)? SpotAt(Point at)
    {
        var near = Spots
            .Select(spot => (spot.Id, spot.Name, Gap: Point.Distance(Center(spot), at)))
            .Where(spot => spot.Gap < 9)
            .OrderBy(spot => spot.Gap)
            .FirstOrDefault();
        return near.Id is null ? null : (near.Id, near.Name);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var spot = SpotAt(e.GetPosition(this));
        var hurt = spot is { } found && Game.Injuries.ContainsKey(found.Id) ? found.Id : null;
        if (hurt != _hover)
        {
            _hover = hurt;
            InvalidateVisual();
        }

        Cursor = hurt is null ? Cursor.Default : HudTheme.Hand;
        ToolTip.SetTip(this, spot is { } place ? Describe(place.Id, place.Name) : null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = null;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && SpotAt(e.GetPosition(this)) is { } spot && Game.Injuries.ContainsKey(spot.Id))
        {
            _send($"cure {spot.Name.ToLowerInvariant()}");
            e.Handled = true;
        }
    }

    private string Describe(string id, string name) => Game.Injuries.TryGetValue(id, out var injury)
        ? $"{name}: rank {injury.Rank} {(injury.Scar ? "scar" : "wound")}. Click to cure."
        : $"{name}: healthy";
}

/// <summary>Timed effects, soonest to expire first. Blue helps you, red hurts you, brass is a cooldown.</summary>
public sealed class EffectList : HudWidget
{
    private const double Row = 17;

    private static readonly (IBrush Track, IBrush Fill, IBrush Edge) Good = Skin("#0F1828", "#17366F", "#2A5CB4", "#8FBCFF");
    private static readonly (IBrush Track, IBrush Fill, IBrush Edge) Bad = Skin("#241014", "#6D141C", "#B02A35", "#FF8C8C");
    private static readonly (IBrush Track, IBrush Fill, IBrush Edge) Wait = Skin("#17140E", "#3B3322", "#6B5A30", "#E0B04C");

    private readonly string[] _groups;
    private readonly string _emptyText;
    private List<ActiveEffect> _shown = [];
    private bool? _onlyHarmful;

    public EffectList(GameState game, string emptyText, params string[] groups)
        : base(game, HudTopic.Effects, timed: true)
    {
        _groups = groups;
        _emptyText = emptyText;
    }

    /// <summary>Null shows everything, true only debuffs, false only buffs.</summary>
    public bool? OnlyHarmful
    {
        get => _onlyHarmful;
        set
        {
            _onlyHarmful = value;
            OnGameChanged();
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    private static (IBrush, IBrush, IBrush) Skin(string track, string from, string to, string edge) =>
        (HudTheme.Solid(track), HudTheme.Across(from, to), HudTheme.Solid(edge));

    protected override void OnGameChanged()
    {
        var now = DateTime.UtcNow;
        var all = _groups.Length == 0
            ? Game.Combined(now)
            : Game.EffectsIn(_groups).OrderBy(effect => effect.Remaining(now)).ToList();
        _shown = all.Where(effect => (_onlyHarmful is null || effect.Harmful == _onlyHarmful) && effect.Remaining(now) > 0).ToList();
    }

    protected override string TimeKey() => _shown.Count == 0 ? string.Empty : (DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond).ToString();

    protected override Size MeasureOverride(Size available) =>
        new(Finite(available.Width, 200), Math.Max(1, _shown.Count) * Row);

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(HudTheme.Clear, new Rect(Bounds.Size));
        if (_shown.Count == 0)
        {
            HudTheme.Text(context, _emptyText, HudTheme.Regular, 13, HudTheme.Dim, 6, Row / 2);
            return;
        }

        var now = DateTime.UtcNow;
        for (var i = 0; i < _shown.Count; i++)
        {
            var effect = _shown[i];
            var (track, fill, edge) = effect.Cooldown ? Wait : effect.Harmful ? Bad : Good;
            var box = new Rect(0, i * Row, Bounds.Width, Row - 1);
            context.FillRectangle(track, box);
            var width = box.Width * effect.Fill(now) / 100;
            if (width >= 1)
            {
                context.FillRectangle(fill, box.WithWidth(width));
                context.FillRectangle(edge, new Rect(width - 1, box.Y, 1, box.Height));
            }

            var time = HudTheme.Text(context, ShortTime(effect.Remaining(now)), HudTheme.Semi, 13, HudTheme.White, box.Right - 4, box.Center.Y, alignRight: true);
            HudTheme.Text(context, effect.Name, HudTheme.Regular, 13, HudTheme.White, 4, box.Center.Y, box.Width - time - 12);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var index = (int)(e.GetPosition(this).Y / Row);
        if (index < 0 || index >= _shown.Count)
        {
            ToolTip.SetTip(this, null);
            return;
        }

        var effect = _shown[index];
        var number = effect.Id.Length is > 0 and <= 4 ? $" ({effect.Id})" : string.Empty;
        ToolTip.SetTip(this, $"{effect.Name}{number}  {LongTime(effect.Remaining(DateTime.UtcNow))}");
    }

    public static string ShortTime(double seconds)
    {
        if (double.IsInfinity(seconds))
        {
            return "Indef";
        }

        var time = TimeSpan.FromSeconds(Math.Ceiling(seconds));
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}h{time.Minutes:00}" : $"{time.Minutes}:{time.Seconds:00}";
    }

    private static string LongTime(double seconds)
    {
        if (double.IsInfinity(seconds))
        {
            return "until it is ended";
        }

        var time = TimeSpan.FromSeconds(Math.Ceiling(seconds));
        return $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}";
    }
}

/// <summary>Creatures in the room. Click one to target it.</summary>
public sealed class FoeList : HudWidget
{
    private const double Row = 21;

    private static readonly IBrush Aimed = HudTheme.Across("#5E1119", "#2A1015");
    private static readonly IBrush Rule = HudTheme.Solid("#1C2027");
    private static readonly IBrush Hostile = HudTheme.Solid("#FF9A9A");
    private static readonly IBrush Condition = HudTheme.Solid("#F3BD63");

    private readonly Action<string> _send;
    private readonly Action<Foe, PointerEventArgs> _menu;
    private int _hover = -1;

    public FoeList(GameState game, Action<string> send, Action<Foe, PointerEventArgs> menu)
        : base(game, HudTopic.Foes)
    {
        _send = send;
        _menu = menu;
    }

    // Things the game won't let you target (pets, companions, escorts) go last and dim.
    private List<Foe> Rows() => Game.Creatures.OrderBy(foe => foe.IsTarget ? 0 : 1).ToList();

    protected override Size MeasureOverride(Size available) =>
        new(Finite(available.Width, 200), Math.Max(1, Game.Creatures.Count) * Row);

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(HudTheme.Clear, new Rect(Bounds.Size));
        var rows = Rows();
        if (rows.Count == 0)
        {
            HudTheme.Text(context, "No creatures here", HudTheme.Regular, 13, HudTheme.Dim, 7, Row / 2);
            return;
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var foe = rows[i];
            var box = new Rect(0, i * Row, Bounds.Width, Row);
            if (foe.IsCurrent)
            {
                context.FillRectangle(Aimed, box);
            }
            else if (i == _hover)
            {
                context.FillRectangle(Rule, box);
            }

            context.FillRectangle(Rule, new Rect(0, box.Bottom - 1, box.Width, 1));
            HudTheme.Text(context, (i + 1).ToString(), HudTheme.Regular, 13, HudTheme.Muted, 7, box.Center.Y);
            var status = HudTheme.Text(context, foe.Status, HudTheme.Regular, 13, Condition, box.Right - 7, box.Center.Y, box.Width / 2, alignRight: true);
            HudTheme.Text(context, foe.Name, HudTheme.Regular, 14, foe.IsCurrent ? HudTheme.White : foe.IsTarget ? Hostile : HudTheme.Dim, 24, box.Center.Y, box.Width - 36 - status);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var row = (int)(e.GetPosition(this).Y / Row);
        Cursor = row < Game.Creatures.Count ? HudTheme.Hand : Cursor.Default;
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
        var row = (int)(e.GetPosition(this).Y / Row);
        if (row < 0 || row >= rows.Count)
        {
            return;
        }

        var button = e.GetCurrentPoint(this).Properties;
        if (button.IsLeftButtonPressed)
        {
            _send($"target #{rows[row].Id}");
            e.Handled = true;
        }
        else if (button.IsRightButtonPressed)
        {
            _menu(rows[row], e);
            e.Handled = true;
        }
    }
}

/// <summary>The compass rose, with up, out and down beside it. Lit points are exits; click one to go.</summary>
public sealed class CompassRose : HudWidget
{
    private const double Scale = 60.0 / 144;

    private static readonly (string Dir, string Name, double X, double Y, string A, string B)[] Points =
    [
        ("ne", "northeast", 47, 15, "M72 72 L79.2 53.3 L108.8 35.2 Z", "M72 72 L90.7 64.8 L108.8 35.2 Z"),
        ("se", "southeast", 47, 47, "M72 72 L90.7 79.2 L108.8 108.8 Z", "M72 72 L79.2 90.7 L108.8 108.8 Z"),
        ("sw", "southwest", 15, 47, "M72 72 L64.8 90.7 L35.2 108.8 Z", "M72 72 L53.3 79.2 L35.2 108.8 Z"),
        ("nw", "northwest", 15, 15, "M72 72 L53.3 64.8 L35.2 35.2 Z", "M72 72 L64.8 53.3 L35.2 35.2 Z"),
        ("n", "north", 31, 9, "M72 72 L60 60 L72 7 Z", "M72 72 L84 60 L72 7 Z"),
        ("e", "east", 53, 31, "M72 72 L84 60 L137 72 Z", "M72 72 L84 84 L137 72 Z"),
        ("s", "south", 31, 53, "M72 72 L84 84 L72 137 Z", "M72 72 L60 84 L72 137 Z"),
        ("w", "west", 9, 31, "M72 72 L60 84 L7 72 Z", "M72 72 L60 60 L7 72 Z")
    ];

    private static readonly (string Dir, string Name, double Y, string Shape)[] Side =
    [
        ("up", "up", 11, "M12 2 L21 13 H15.5 V20 H8.5 V13 H3 Z"),
        ("out", "out", 30, "M7 30 A5 5 0 1 1 17 30 A5 5 0 1 1 7 30 Z"),
        ("down", "down", 49, "M12 58 L21 47 H15.5 V40 H8.5 V47 H3 Z")
    ];

    private readonly Action<string> _send;

    public CompassRose(GameState game, Action<string> send)
        : base(game, HudTopic.Exits)
    {
        _send = send;
        Width = 88;
        Height = 62;
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(HudTheme.Clear, new Rect(Bounds.Size));
        var rose = new List<ArtShape>
        {
            Ring(72, 70, "#0A0D11", "#C2A05A", 3),
            Ring(72, 38, null, "#4A4029", 2)
        };
        foreach (var point in Points)
        {
            var open = Game.Exits.Contains(point.Dir);
            rose.Add(new ArtShape(point.A, open ? "#FFE09A" : "#3B434E", "#0B0D10", 1, false, false, 0, false));
            rose.Add(new ArtShape(point.B, open ? "#C08A2E" : "#232A33", "#0B0D10", 1, false, false, 0, false));
        }

        rose.Add(Ring(72, 10, "#1D6F66", "#C2A05A", 3));
        HudTheme.Art(context, rose, 1, 1, Scale);
        HudTheme.Art(
            context,
            Side.Select(side => new ArtShape(side.Shape, Game.Exits.Contains(side.Dir) ? "#C08A2E" : "#232A33", "#C2A05A", 1.2, true, false, 0, false)),
            62,
            1,
            1);
    }

    private static ArtShape Ring(double center, double radius, string? fill, string stroke, double width) =>
        new(FormattableString.Invariant($"M{center - radius} {center} A{radius} {radius} 0 1 1 {center + radius} {center} A{radius} {radius} 0 1 1 {center - radius} {center} Z"), fill, stroke, width, false, false, 0, false);

    private string? At(Point at)
    {
        if (at.X >= 62)
        {
            return Side.MinBy(side => Math.Abs(side.Y - at.Y)).Name;
        }

        var nearest = Points.MinBy(point => Math.Pow(point.X - at.X, 2) + Math.Pow(point.Y - at.Y, 2));
        return Math.Pow(nearest.X - at.X, 2) + Math.Pow(nearest.Y - at.Y, 2) < 150 ? nearest.Name : null;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var name = At(e.GetPosition(this));
        Cursor = name is null ? Cursor.Default : HudTheme.Hand;
        ToolTip.SetTip(this, name);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && At(e.GetPosition(this)) is { } name)
        {
            _send(name);
            e.Handled = true;
        }
    }
}
