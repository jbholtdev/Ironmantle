using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;

namespace Ironmantle.Controls;

/// <summary>The colours, fonts and drawing helpers every HUD control shares.</summary>
public static class HudTheme
{
    // Declared first: the brushes below are created through these.
    private static readonly Dictionary<string, Geometry> Geometries = [];
    private static readonly Dictionary<string, IBrush> Brushed = [];

    public static readonly FontFamily Body = new("avares://Ironmantle/Assets/Fonts#IBM Plex Sans Condensed");
    public static readonly FontFamily Story = new("avares://Ironmantle/Assets/Fonts#IBM Plex Sans");
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Courier New");
    public static readonly FontFamily Caps = new("avares://Ironmantle/Assets/Fonts#Alegreya Sans SC");

    public static readonly Typeface Regular = new(Body);
    public static readonly Typeface Semi = new(Body, weight: FontWeight.SemiBold);
    public static readonly Typeface Bold = new(Body, weight: FontWeight.Bold);
    public static readonly Typeface CapsBold = new(Caps, weight: FontWeight.Bold);
    public static readonly Typeface CapsHeavy = new(Caps, weight: FontWeight.ExtraBold);

    public static readonly IBrush Ground = Solid("#090C10");
    public static readonly IBrush Dock = Solid("#0D1116");
    public static readonly IBrush Trough = Solid("#0C0F13");
    public static readonly IBrush Ink = Solid("#D9DFE7");
    public static readonly IBrush White = Solid("#FFFFFF");
    public static readonly IBrush Dim = Solid("#95A0AF");
    public static readonly IBrush Muted = Solid("#A4A9B0");
    public static readonly IBrush Parchment = Solid("#F1E6CC");
    public static readonly IBrush Gold = Solid("#F6E3B4");
    public static readonly IBrush Brass = Solid("#D3AB58");
    public static readonly IBrush BrassLine = Solid("#6B5A36");
    public static readonly IBrush BrassDark = Solid("#54482D");
    public static readonly IBrush Clear = Brushes.Transparent;
    public static readonly IBrush Header = Down("#1D2229", "#14181D");
    public static readonly IBrush Plate = Down("#2A3038", "#191D23");
    public static readonly IBrush Grip = Across("#8D7440", "#3D3524");
    public static readonly IBrush ActiveTab = Solid("#262C34");

    private static readonly IPen TroughEdge = new Pen(Solid("#4A4029"));
    private static readonly IBrush Shine = Solid("#47FFFFFF");
    private static readonly IBrush Shade = Solid("#66000000");
    private static readonly IBrush Tick = Solid("#A6000000");

    private static readonly IBrush Skin = new LinearGradientBrush
    {
        StartPoint = RelativePoint.TopLeft,
        EndPoint = RelativePoint.BottomRight,
        GradientStops = { new GradientStop(Color.Parse("#93A9AB"), 0), new GradientStop(Color.Parse("#4A5D63"), 1) }
    }.ToImmutable();

    /// <summary>A colour that belongs to the theme follows it. See <see cref="Services.Themes"/> for which do.</summary>
    public static IBrush Solid(string color)
    {
        if (Services.Themes.Find(color) is { } themed)
        {
            return themed;
        }

        if (!Brushed.TryGetValue(color, out var brush))
        {
            Brushed[color] = brush = new SolidColorBrush(Color.Parse(color)).ToImmutable();
        }

        return brush;
    }

    public static IBrush Down(string from, string to) => Services.Themes.Find(from, to, across: false) ?? Gradient(from, to, new RelativePoint(0, 1, RelativeUnit.Relative));

    public static IBrush Across(string from, string to) => Services.Themes.Find(from, to, across: true) ?? Gradient(from, to, new RelativePoint(1, 0, RelativeUnit.Relative));

    private static IBrush Gradient(string from, string to, RelativePoint end) => new LinearGradientBrush
    {
        StartPoint = RelativePoint.TopLeft,
        EndPoint = end,
        GradientStops = { new GradientStop(Color.Parse(from), 0), new GradientStop(Color.Parse(to), 1) }
    }.ToImmutable();

    public static FormattedText Label(string text, Typeface face, double size, IBrush brush, double maxWidth = double.PositiveInfinity)
    {
        var label = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush)
        {
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis
        };
        if (!double.IsInfinity(maxWidth))
        {
            label.MaxTextWidth = Math.Max(1, maxWidth);
        }

        return label;
    }

    /// <summary>Draws one line of text centred on <paramref name="midY"/> and returns its width.</summary>
    public static double Text(DrawingContext context, string text, Typeface face, double size, IBrush brush, double x, double midY, double maxWidth = double.PositiveInfinity, bool alignRight = false)
    {
        if (text.Length == 0 || maxWidth < 4)
        {
            return 0;
        }

        var label = Label(text, face, size, brush, maxWidth);
        var width = Math.Min(label.WidthIncludingTrailingWhitespace, maxWidth);
        context.DrawText(label, new Point(alignRight ? x - width : x, midY - (label.Height / 2)));
        return width;
    }

    public static void Art(DrawingContext context, IEnumerable<ArtShape> shapes, double x, double y, double scale)
    {
        using var move = context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(x, y));
        foreach (var shape in shapes)
        {
            if (!Geometries.TryGetValue(shape.Data, out var geometry))
            {
                Geometries[shape.Data] = geometry = Geometry.Parse(shape.Data);
            }

            var fill = shape.Fill switch { null => null, "skin" => Skin, var color => Solid(color) };
            var pen = shape.Stroke is null
                ? null
                : new Pen(
                    Solid(shape.Stroke),
                    shape.Width,
                    shape.Dashed ? new DashStyle([1.9, 1.5], 0) : null,
                    shape.Round ? PenLineCap.Round : PenLineCap.Flat,
                    shape.Round ? PenLineJoin.Round : PenLineJoin.Miter);
            var local = shape.Flip
                ? Matrix.CreateScale(-1, 1) * Matrix.CreateTranslation(18, 0)
                : Matrix.CreateTranslation(0, shape.Dy);
            using var inner = context.PushTransform(local);
            context.DrawGeometry(fill, pen, geometry);
        }
    }

    public static void Meter(DrawingContext context, Rect box, MeterStyle style, string label, string value, double percent, double labelWidth, bool showPercent = true)
    {
        using var clip = context.PushClip(box);
        context.FillRectangle(Trough, box);
        percent = Math.Clamp(percent, 0, 100);
        var inner = box.Deflate(1);
        if (percent > 0)
        {
            var fill = inner.WithWidth(inner.Width * percent / 100);
            context.FillRectangle(style.Fill, fill);
            context.FillRectangle(Shine, fill.WithHeight(1));
            context.FillRectangle(Shade, new Rect(fill.X, fill.Bottom - 1, fill.Width, 1));
            context.FillRectangle(style.Edge, new Rect(Math.Max(fill.X, fill.Right - 2), fill.Y, 2, fill.Height));
        }

        for (var i = 1; i < style.Ticks; i++)
        {
            context.FillRectangle(Tick, new Rect(inner.X + (inner.Width * i / style.Ticks), inner.Y, 1, inner.Height));
        }

        context.DrawRectangle(TroughEdge, box.Deflate(0.5));

        var mid = box.Center.Y;
        var right = box.Right - 7;
        if (showPercent)
        {
            right -= Text(context, $"{Math.Round(percent)}%", Semi, 14, White, right, mid, alignRight: true) + 6;
        }

        var x = box.X + 7;
        var used = Text(context, label, CapsBold, 15, Parchment, x, mid - 0.5);
        x += label.Length == 0 ? labelWidth : Math.Max(labelWidth, used + 6);
        Text(context, value, Bold, 15, White, x, mid, right - x);
    }

    public static Button FlatButton(string text, Action click, string classes = "hud-flat")
    {
        var button = new Button { Content = text, Focusable = false };
        button.Classes.Add(classes);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>The three lines that open a panel's options, the same in every panel.</summary>
    public static Button MenuButton(string name, Action click)
    {
        var button = IconButton(MenuLines, name, name, click);
        button.Classes.Add("hud-menu");
        return button;
    }

    /// <summary>A window with an arrow out of it.</summary>
    public static Button LetGoButton(string name, string tip, Action click) => IconButton(OutOfBox, name, tip, click);

    /// <summary>Moves a crowded row of tabs along.</summary>
    public static Button TabArrow(bool left, string name, Action click)
    {
        var button = IconButton(left ? LeftMark : RightMark, name, name, click);
        ((Control)button.Content!).Width = 7;
        button.Classes.Add("hud-tabs");
        return button;
    }

    private static readonly Geometry LeftMark = Geometry.Parse("M6,1 L1,5.5 L6,10");

    private static readonly Geometry RightMark = Geometry.Parse("M1,1 L6,5.5 L1,10");

    private static Button IconButton(Geometry lines, string name, string tip, Action click)
    {
        var button = FlatButton(string.Empty, click, "hud-fold");
        button.Content = new Avalonia.Controls.Shapes.Path { Data = lines, Stroke = Parchment, StrokeThickness = 1.6, Width = 12, Height = 11 };
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        return button;
    }

    private static readonly Geometry OutOfBox = Geometry.Parse("M5,2 H1 V10 H9 V6 M5,6 L11,0.8 M7,0.8 H11 V4.8");

    private static readonly Geometry MenuLines = Geometry.Parse("M0,1 H12 M0,5 H12 M0,9 H12");

    public static readonly Cursor Hand = new(StandardCursorType.Hand);
}

public sealed record MeterStyle(IBrush Fill, IBrush Edge, int Ticks = 0)
{
    public static readonly MeterStyle Health = Make("#C2323C", "#7D141D", "#FF8C8C");
    public static readonly MeterStyle Mana = Make("#2F66C4", "#173A7D", "#8FBCFF");
    public static readonly MeterStyle Stamina = Make("#8F6210", "#5C3C03", "#FFCF66");
    public static readonly MeterStyle Spirit = Make("#667386", "#414B59", "#E3EBF5");
    public static readonly MeterStyle Mind = Make("#23796A", "#114A40", "#7FE3CD");
    public static readonly MeterStyle Experience = Make("#8D7440", "#54452A", "#F6E3B4", 10);
    public static readonly MeterStyle Stance = Make("#6A52BD", "#3E2C7D", "#BFAAFF", 5);
    public static readonly MeterStyle Encumbrance = Make("#AB4C14", "#6D2C06", "#FFA66B");

    private static MeterStyle Make(string top, string bottom, string edge, int ticks = 0) =>
        new(HudTheme.Down(top, bottom), HudTheme.Solid(edge), ticks);
}
