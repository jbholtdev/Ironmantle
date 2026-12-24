using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>Level, progress to the next one, training points and totals, with a link to set skill goals.</summary>
public sealed class ExperienceCard : HudWidget
{
    private const double Side = 7;
    private const double Head = 25;
    private const double Bar = 22;
    private const double Cells = 34;
    private const double Row = 18;
    /// <summary>One ascension point is earned for every this much ascension experience.</summary>
    private const long PerAscensionPoint = 50_000;

    private const string GoalsText = "Goals";

    private static readonly IBrush LinkBrush = HudTheme.Solid("#7DB4FF");
    private static readonly IBrush LinkOver = HudTheme.Solid("#B3D3FF");
    private static readonly IPen Line = new Pen(HudTheme.BrassDark);
    private static readonly HashSet<string> Placed = ["yourLvl", "nextLvlPB", "PTPs", "MTPs", "ATPs"];
    private static readonly (string Id, string Label)[] Totals =
    [
        ("p2m", "Physical turned to mental"),
        ("m2p", "Mental turned to physical"),
        ("exp", "Experience"),
        ("ascension_exp", "Ascension")
    ];

    private readonly Action _goals;
    private Rect _link;
    private bool _over;

    public ExperienceCard(GameState game, Action goals) : base(game, HudTopic.Experience)
    {
        _goals = goals;
        ToolTip.SetShowDelay(this, 300);
    }

    protected override Size MeasureOverride(Size available) =>
        new(Finite(available.Width, 200), Game.Experience.Count == 0 ? Head + 20 : Head + Bar + 5 + Cells + 4 + (Rows().Count * Row) + 3);

    private string Text(string id) => Game.Experience.Find(row => row.Id == id).Text ?? string.Empty;

    private static string Grouped(string number) =>
        long.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value.ToString("N0", CultureInfo.InvariantCulture) : number;

    private static string FirstWord(string text) => text.Split(' ')[0];

    /// <summary>The lines under the points. Zeroes are left out, and anything the game adds later is shown as sent.</summary>
    private List<(string Label, string Value)> Rows()
    {
        var rows = Totals
            .Select(total => (total.Label, Value: Grouped(FirstWord(Text(total.Id)))))
            .Where(row => row.Value is not ("" or "0"))
            .ToList();
        rows.AddRange(Game.Experience
            .Where(row => !Placed.Contains(row.Id) && Totals.All(total => total.Id != row.Id))
            .Select(row => (row.Text, string.Empty)));
        return rows;
    }

    public override void Render(DrawingContext context)
    {
        // Something to hit between the drawn parts.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var width = Bounds.Width;
        var right = width - Side;
        var goals = HudTheme.Label(GoalsText, HudTheme.Semi, 14, _over ? LinkOver : LinkBrush);
        _link = new Rect(right - goals.Width - 5, 1, goals.Width + 10, Head - 2);
        context.DrawText(goals, new Point(right - goals.Width, (Head - goals.Height) / 2));
        if (_over)
        {
            context.FillRectangle(LinkOver, new Rect(right - goals.Width, Head - 5, goals.Width, 1));
        }

        if (Game.Experience.Count == 0)
        {
            HudTheme.Text(context, "No experience data yet", HudTheme.Regular, 13, HudTheme.Dim, Side, Head / 2, _link.X - Side - 6);
            return;
        }

        var level = Text("yourLvl");
        HudTheme.Text(context, level.Length > 0 ? level : "Experience", HudTheme.CapsHeavy, 19, HudTheme.Gold, Side, (Head / 2) - 0.5, _link.X - Side - 6);

        // "55249 until next level", or at the cap "12511913 experience", which is listed below anyway:
        // there the bar counts towards the next ascension point instead.
        var next = Text("nextLvlPB");
        var climbing = next.Contains("until", StringComparison.Ordinal);
        var ascending = long.TryParse(Text("ascension_exp"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ascension) && ascension >= 0 && !climbing;
        var earned = ascension % PerAscensionPoint;
        HudTheme.Meter(context, new Rect(Side - 2, Head, width - (2 * Side) + 4, Bar), MeterStyle.Experience, string.Empty,
            climbing ? $"{Grouped(FirstWord(next))} to go"
                : ascending ? $"{(PerAscensionPoint - earned).ToString("N0", CultureInfo.InvariantCulture)} to next ATP"
                : Text("exp").Length > 0 ? "Level cap reached" : Grouped(FirstWord(next)) + next[FirstWord(next).Length..],
            ascending ? 100.0 * earned / PerAscensionPoint : Game.LevelPercent, 0, climbing || ascending);

        var y = Head + Bar + 5;
        (string Id, string Label)[] points = [("PTPs", "Physical"), ("MTPs", "Mental"), ("ATPs", "Ascension")];
        var step = (width - (2 * Side) + 4) / points.Length;
        for (var i = 0; i < points.Length; i++)
        {
            var box = new Rect(Math.Round(Side - 2 + (i * step)), y, Math.Round(step) - 2, Cells);
            var amount = Grouped(FirstWord(Text(points[i].Id)));
            var some = amount is not ("" or "0");
            context.FillRectangle(HudTheme.Trough, box);
            context.DrawRectangle(Line, box.Deflate(0.5));
            Middle(context, amount.Length > 0 ? amount : "–", HudTheme.Bold, 16, some ? HudTheme.Gold : HudTheme.Dim, box, 11);
            Middle(context, points[i].Label, HudTheme.Regular, 12, HudTheme.Muted, box, 25);
        }

        y += Cells + 4;
        foreach (var (label, value) in Rows())
        {
            var used = HudTheme.Text(context, value, HudTheme.Semi, 14, HudTheme.White, right, y + (Row / 2), alignRight: true);
            HudTheme.Text(context, label, HudTheme.Regular, 13, HudTheme.Muted, Side, y + (Row / 2), right - used - Side - 6);
            y += Row;
        }
    }

    private static void Middle(DrawingContext context, string text, Typeface face, double size, IBrush brush, Rect box, double midY)
    {
        var label = HudTheme.Label(text, face, size, brush, box.Width - 2);
        context.DrawText(label, new Point(box.X + ((box.Width - label.Width) / 2), box.Y + midY - (label.Height / 2)));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        SetOver(_link.Contains(at));
        ToolTip.SetTip(this, _over ? "Set your skill goals (opens your browser)"
            : at.Y > Head + Bar && at.Y < Head + Bar + 5 + Cells ? "Training points you have not spent" : null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        SetOver(false);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && _link.Contains(e.GetPosition(this)))
        {
            _goals();
            e.Handled = true;
        }
    }

    private void SetOver(bool over)
    {
        if (_over != over)
        {
            _over = over;
            Cursor = over ? HudTheme.Hand : Cursor.Default;
            InvalidateVisual();
        }
    }
}
