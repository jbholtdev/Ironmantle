using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Utilities;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>What the two mouse buttons do on a link.</summary>
public interface ILinkClicks
{
    void Follow(FeedLinkSegmentViewModel link);

    void ShowMenu(FeedLinkSegmentViewModel link, PointerEventArgs click);

    /// <summary>Text is being selected in this panel.</summary>
    void Selecting(StoryPage page);

    void ShowCopyMenu(string text, PointerEventArgs click);
}

/// <summary>Scrolling game text. Stays at the newest line unless you scroll up to read.</summary>
public sealed class StoryView : UserControl
{
    private readonly ObservableCollection<FeedLineViewModel> _lines;
    private readonly StoryPage _page;
    private readonly ScrollViewer _scroll;
    private readonly TextBlock? _empty;
    private readonly GameFont _font;
    private readonly DispatcherTimer _drag;
    private readonly Button _toEnd;
    private bool _pinned = true;
    private Point _dragAt;

    /// <summary>The steps make the text bigger or smaller than the font's own size.</summary>
    public StoryView(ObservableCollection<FeedLineViewModel> lines, ILinkClicks clicks, GameFont font, double steps, string? emptyText = null)
    {
        _lines = lines;
        _font = font;
        _page = new StoryPage(clicks, font.Family, font.SizeWith(steps)) { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6, 1) };
        _scroll = new ScrollViewer
        {
            Content = _page,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        _scroll.ScrollChanged += OnScrollChanged;

        // ScrollChanged says nothing about a jump made while it is being handled, such as following new lines
        // to the end, so what to draw comes from the position itself.
        _scroll.PropertyChanged += (_, e) =>
        {
            if (e.Property == ScrollViewer.OffsetProperty || e.Property == ScrollViewer.ViewportProperty)
            {
                _page.Show(_scroll.Offset.Y, _scroll.Viewport.Height);
            }
        };

        // While text is being selected: hold still for new lines, and scroll when the mouse goes past an edge.
        _drag = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _drag.Tick += (_, _) => FollowDrag();
        _page.DragChanged += OnDragChanged;
        _page.GrownAbove += height =>
        {
            // Hold the text you are reading still while the lines above it get their real height.
            if (!_pinned)
            {
                _scroll.UpdateLayout();
                _scroll.Offset = _scroll.Offset.WithY(Math.Max(0, _scroll.Offset.Y + height));
            }
        };
        var root = new Panel();
        if (emptyText is not null)
        {
            _empty = new TextBlock { Text = emptyText, Foreground = HudTheme.Dim, FontSize = 13, Margin = new Thickness(6, 2), TextWrapping = TextWrapping.Wrap };
            root.Children.Add(_empty);
        }

        root.Children.Add(_scroll);

        // Back to the newest line, an eighth of the way down while you are scrolled up.
        _toEnd = HudTheme.FlatButton(string.Empty, () => ToEnd(top: false), "to-end");
        _toEnd.Content = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M7,0 V13 M1,7 L7,13 L13,7"), Stroke = HudTheme.White, StrokeThickness = 2, Width = 14, Height = 14 };
        _toEnd.IsVisible = false;
        ToolTip.SetTip(_toEnd, "Jump to Newest");
        Avalonia.Automation.AutomationProperties.SetName(_toEnd, "Jump to Newest");
        _toEnd.PointerWheelChanged += (_, e) =>
        {
            LineBy(-Math.Sign(e.Delta.Y) * 3);
            e.Handled = true;
        };
        root.SizeChanged += (_, e) => _toEnd.Margin = new Thickness(0, Math.Round(e.NewSize.Height / 8), 0, 0);
        root.Children.Add(_toEnd);
        Content = root;
        Rebuild();
        lines.CollectionChanged += OnLinesChanged;
    }

    public double TextSize => _page.TextSize;

    /// <summary>Whether there is an arrow back to the newest line while you are scrolled up.</summary>
    public bool HasArrow
    {
        get;
        set
        {
            field = value;
            ShowToEnd();
        }
    }

    /// <summary>What it says while there are no lines.</summary>
    public string EmptyText
    {
        set => _empty?.Text = value;
    }

    /// <summary>For tests.</summary>
    internal Button Arrow => _toEnd;

    /// <summary>Call this when the font has changed, too.</summary>
    public void SetSteps(double steps)
    {
        _page.SetFont(_font.Family, _font.SizeWith(steps));
    }

    /// <summary>Scrolls by most of a page, for the Page Up and Page Down keys.</summary>
    public void PageBy(int pages) =>
        _scroll.Offset = _scroll.Offset.WithY(Math.Clamp(_scroll.Offset.Y + (pages * _scroll.Viewport.Height * 0.85), 0, Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height)));

    public void LineBy(int lines) => _scroll.Offset = _scroll.Offset.WithY(Math.Clamp(_scroll.Offset.Y + (lines * _page.LineHeight), 0, Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height)));

    public void ToEnd(bool top)
    {
        if (top)
        {
            _scroll.ScrollToHome();
        }
        else
        {
            _scroll.ScrollToEnd();
        }
    }

    private void OnDragChanged(PointerEventArgs? e)
    {
        if (e is not null)
        {
            _dragAt = e.GetPosition(_scroll);
            if (!_drag.IsEnabled)
            {
                // ScrollToEnd leaves "the end" as the wanted place, which would go on following new lines.
                var here = _scroll.Offset;
                _scroll.Offset = here.WithY(Math.Max(0, here.Y - 1));
                _scroll.Offset = here;
            }

            _pinned = false;
            _drag.Start();
            ShowToEnd();
            return;
        }

        _drag.Stop();
        _pinned = AtEnd;
        ShowToEnd();
    }

    private void FollowDrag()
    {
        var past = _dragAt.Y < 0 ? _dragAt.Y : Math.Max(0, _dragAt.Y - _scroll.Viewport.Height);
        if (past != 0)
        {
            LineBy((int)(Math.Sign(past) * Math.Clamp(Math.Ceiling(Math.Abs(past) / 30), 1, 5)));
        }

        if (_scroll.TranslatePoint(_dragAt, _page) is { } point)
        {
            _page.ExtendTo(point);
        }
    }

    private bool AtEnd => _scroll.Offset.Y + _scroll.Viewport.Height >= _scroll.Extent.Height - 4;

    // Not while text is being selected: it would be in the way.
    private void ShowToEnd() => _toEnd.IsVisible = HasArrow && !_pinned && !AtEnd && !_drag.IsEnabled;

    private void Rebuild()
    {
        _page.Clear();
        _page.Add(_lines);
        ShowEmpty();
    }

    private void ShowEmpty()
    {
        if (_empty is not null)
        {
            _empty.IsVisible = _lines.Count == 0;
        }
    }

    private void OnLinesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add when e.NewStartingIndex == _page.Count:
                _page.Add(e.NewItems!.Cast<FeedLineViewModel>());
                break;

            case NotifyCollectionChangedAction.Remove when e.OldStartingIndex == 0:
                var height = _page.DropFirst(e.OldItems!.Count);
                if (!_pinned)
                {
                    // Hold the text you are reading still while old lines drop off the top.
                    _scroll.Offset = _scroll.Offset.WithY(Math.Max(0, _scroll.Offset.Y - height));
                }

                break;

            case NotifyCollectionChangedAction.Replace when e.NewItems!.Count == 1:
                _page.Replace(e.NewStartingIndex, (FeedLineViewModel)e.NewItems[0]!);
                break;

            default:
                Rebuild();
                break;
        }

        ShowEmpty();
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentDelta.Y != 0 || e.ViewportDelta.Y != 0 || e.ViewportDelta.X != 0)
        {
            if (_pinned)
            {
                _scroll.ScrollToEnd();
            }

            ShowToEnd();
            return;
        }

        if (e.OffsetDelta.Y != 0 && !_drag.IsEnabled)
        {
            _pinned = AtEnd;
        }

        ShowToEnd();
    }
}

/// <summary>
/// The lines themselves, as one control. Only the rows on screen are drawn, and a new line measures
/// just itself, so a full history costs no more than a short one. Wrapping it all again for a new width would take
/// seconds, so only the newest lines and those on screen are done at once. The rest get a guessed height, and are done
/// a few at a time in between.
/// </summary>
public sealed partial class StoryPage(ILinkClicks clicks, FontFamily family, double size) : Control
{
    private static readonly Typeface MonoFace = new(HudTheme.Mono);
    private static readonly Typeface MonoStrong = new(HudTheme.Mono, weight: FontWeight.SemiBold);

    /// <summary>This many of the newest lines are never guessed.</summary>
    private const int Exact = 300;

    /// <summary>How long the rest may take at a time.</summary>
    private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(4);

    private readonly List<Entry> _entries = [];
    private bool _guessed;
    private bool _refining;
    private Typeface _face = new(family);
    private Typeface _strong = new(family, weight: FontWeight.SemiBold);
    private double _size = size;
    private double _width = double.NaN;
    private double _top;
    private double _viewport;

    public int Count => _entries.Count;

    /// <summary>Lines above the screen turned out this much higher than guessed.</summary>
    public event Action<double>? GrownAbove;

    /// <summary>How many heights are still guessed. For tests.</summary>
    internal int Guessed => _entries.Count(entry => entry.Guessed);

    public double TextSize => _size;

    public double LineHeight { get; private set; } = GameFonts.LineHeight(new Typeface(family), size);

    public void Add(IEnumerable<FeedLineViewModel> lines)
    {
        _entries.AddRange(lines.Select(line => new Entry(line)));
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void Replace(int index, FeedLineViewModel line)
    {
        _entries[index].Release();
        _entries[index] = new Entry(line);
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>The line at the top of the screen.</summary>
    internal int FirstShown
    {
        get
        {
            var at = 0;
            for (var y = 0.0; at < _entries.Count && (y += _entries[at].Height) <= _top; at++)
            {
            }

            return at;
        }
    }

    /// <summary>Forgets the oldest lines and returns how much height went with them.</summary>
    public double DropFirst(int count)
    {
        var height = 0.0;
        foreach (var entry in _entries.Take(count))
        {
            height += entry.Height;
            entry.Release();
        }

        _entries.RemoveRange(0, count);
        ShiftSelection(count);
        InvalidateMeasure();
        InvalidateVisual();
        return height;
    }

    public void Clear() => DropFirst(_entries.Count);

    public void SetFont(FontFamily value, double size)
    {
        if (size == _size && value.Equals(_face.FontFamily))
        {
            return;
        }

        _size = size;
        _face = new Typeface(value);
        _strong = new Typeface(value, weight: FontWeight.SemiBold);
        LineHeight = GameFonts.LineHeight(_face, size);
        foreach (var entry in _entries)
        {
            entry.Release();
            entry.Height = 0;
            entry.NaturalWidth = null;
        }

        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Which part is on screen.</summary>
    public void Show(double top, double height)
    {
        _top = top;
        _viewport = height;
        if (_guessed && LayoutShown())
        {
            InvalidateMeasure();
        }

        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        StoryLinks.Changed += Repaint;
        Repaint();
        RefineSoon();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        StoryLinks.Changed -= Repaint;
        base.OnDetachedFromVisualTree(e);
    }

    // Only colours change, so every line keeps its height.
    private void Repaint()
    {
        _entries.ForEach(entry => entry.Release());
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (availableSize.Width != _width)
        {
            _width = availableSize.Width;
            Remeasure();
        }

        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            var entry = _entries[i];
            if (i >= _entries.Count - Exact && (entry.Height == 0 || entry.Guessed))
            {
                Layout(entry);
            }
            else if (entry.Height == 0)
            {
                Guess(entry);
            }
        }

        if (_guessed)
        {
            LayoutShown();
            RefineSoon();
        }

        var total = 0.0;
        foreach (var entry in _entries)
        {
            total += entry.Height;
        }

        return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : 0, total);
    }

    private void Guess(Entry entry)
    {
        var letters = entry.Line.Segments.Sum(segment => segment.Text.Length);
        var rows = double.IsFinite(_width) && _width > 0 ? Math.Max(1, Math.Ceiling(letters * _size * 0.5 / _width)) : 1;
        entry.Height = rows * LineHeight;
        entry.Guessed = _guessed = true;
    }

    /// <summary>What is on screen is never guessed. True if that changed a height.</summary>
    private bool LayoutShown()
    {
        var changed = false;
        var y = 0.0;
        foreach (var entry in _entries)
        {
            if (y > _top + _viewport + 20)
            {
                break;
            }

            if (entry.Guessed && y + entry.Height >= _top - 20)
            {
                var guess = entry.Height;
                Layout(entry);
                changed |= entry.Height != guess;
            }

            y += entry.Height;
        }

        return changed;
    }

    private void RefineSoon()
    {
        if (_guessed && !_refining && this.IsAttachedToVisualTree())
        {
            _refining = true;
            Dispatcher.UIThread.Post(Refine, DispatcherPriority.Background);
        }
    }

    /// <summary>Gives a few more lines their real height, the newest first.</summary>
    private void Refine()
    {
        _refining = false;
        if (!this.IsAttachedToVisualTree())
        {
            return;
        }

        var shown = FirstShown;
        var started = Stopwatch.GetTimestamp();
        var (above, changed) = (0.0, false);
        var i = _entries.Count - 1;
        for (; i >= 0 && Stopwatch.GetElapsedTime(started) < Slice; i--)
        {
            var entry = _entries[i];
            if (!entry.Guessed)
            {
                continue;
            }

            var guess = entry.Height;
            Layout(entry);
            entry.Release();
            changed |= entry.Height != guess;
            above += i < shown ? entry.Height - guess : 0;
        }

        _guessed = i >= 0;
        if (changed)
        {
            InvalidateMeasure();
            InvalidateVisual();
        }

        if (above != 0)
        {
            GrownAbove?.Invoke(above);
        }

        RefineSoon();
    }

    public override void Render(DrawingContext context)
    {
        // Something to hit, so the mouse is noticed between the letters too.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

        // The rows either side keep their layout ready for the next scroll step; the rest let go of theirs.
        var spare = Math.Max(_viewport, 200);
        var y = 0.0;
        var index = -1;
        foreach (var entry in _entries)
        {
            index++;
            var bottom = y + entry.Height;
            if (bottom >= _top - 20 && y <= _top + _viewport + 20)
            {
                Layout(entry).Draw(context, new Point(0, y));
                DrawSelection(context, index, y);
            }
            else if (bottom < _top - spare || y > _top + _viewport + spare)
            {
                entry.Release();
            }

            y = bottom;
        }
    }

    private FeedLinkSegmentViewModel? LinkAt(Point point)
    {
        var y = 0.0;
        foreach (var entry in _entries)
        {
            if (point.Y < y + entry.Height)
            {
                return point.Y < y ? null : StoryLine.LinkAt(entry.Line, Layout(entry), point.WithY(point.Y - y));
            }

            y += entry.Height;
        }

        return null;
    }

    private void Remeasure()
    {
        foreach (var entry in _entries)
        {
            entry.Release();

            // A line that took one row and still fits keeps its height, which spares most of the work.
            if (entry.NaturalWidth is not { } natural || natural > _width)
            {
                entry.Height = 0;
            }
        }
    }

    private TextLayout Layout(Entry entry)
    {
        if (entry.Text is { } ready)
        {
            return ready;
        }

        var line = entry.Line;
        var (face, strong) = line.Mono ? (MonoFace, MonoStrong) : (_face, _strong);
        var styles = new List<ValueSpan<TextRunProperties>>(line.Segments.Count);
        var at = 0;
        foreach (var segment in line.Segments)
        {
            if (segment.Text.Length > 0)
            {
                styles.Add(new ValueSpan<TextRunProperties>(at, segment.Text.Length, new GenericTextRunProperties(segment.Strong ? strong : face, _size, foregroundBrush: StoryLinks.Ink(segment, line), backgroundBrush: segment.Background)));
                at += segment.Text.Length;
            }
        }

        var layout = new TextLayout(
            string.Concat(line.Segments.Select(segment => segment.Text)),
            face,
            _size,
            line.Foreground,
            textWrapping: TextWrapping.Wrap,
            maxWidth: double.IsFinite(_width) ? _width : double.PositiveInfinity,
            lineHeight: LineHeight,
            textStyleOverrides: styles);
        entry.Text = layout;
        entry.Height = layout.Height;
        entry.Guessed = false;
        entry.NaturalWidth = layout.TextLines.Count == 1 ? layout.WidthIncludingTrailingWhitespace : null;
        return layout;
    }

    private sealed class Entry(FeedLineViewModel line)
    {
        public FeedLineViewModel Line { get; } = line;

        public TextLayout? Text { get; set; }

        /// <summary>Zero until it has been laid out at the current width.</summary>
        public double Height { get; set; }

        /// <summary>The height is a guess, until there is time to lay it out.</summary>
        public bool Guessed { get; set; }

        /// <summary>Set only for a line that fits on one row.</summary>
        public double? NaturalWidth { get; set; }

        public void Release()
        {
            Text?.Dispose();
            Text = null;
        }
    }
}

/// <summary>One wrapped line of game text with clickable links in it, for panels that hold only a few.</summary>
public sealed class StoryLine : TextBlock
{
    private readonly FeedLineViewModel _line;
    private readonly ILinkClicks _clicks;

    protected override Type StyleKeyOverride => typeof(TextBlock);

    public StoryLine(FeedLineViewModel line, FontFamily family, double size, ILinkClicks clicks)
    {
        _line = line;
        _clicks = clicks;
        FontFamily = line.Mono ? HudTheme.Mono : family;
        TextWrapping = TextWrapping.Wrap;
        Foreground = line.Foreground;

        // Without a background only the ink of the letters would notice the mouse.
        Background = Brushes.Transparent;
        FontSize = size;
        LineHeight = GameFonts.LineHeight(new Typeface(FontFamily), size);
        foreach (var segment in line.Segments)
        {
            Inlines!.Add(new Run(segment.Text)
            {
                Foreground = StoryLinks.Ink(segment, line),
                Background = segment.Background,
                FontWeight = segment.Strong ? FontWeight.SemiBold : FontWeight.Normal
            });
        }
    }

    private FeedLinkSegmentViewModel? LinkAt(Point point) => LinkAt(_line, TextLayout, point);

    internal static FeedLinkSegmentViewModel? LinkAt(FeedLineViewModel line, TextLayout layout, Point point)
    {
        if (!StoryLinks.On)
        {
            return null;
        }

        // By the space each link takes up. HitTestPoint only answers for the first row of a wrapped line.
        var start = 0;
        foreach (var segment in line.Segments)
        {
            if (segment is FeedLinkSegmentViewModel link && layout.HitTestTextRange(start, segment.Text.Length).Any(box => box.Contains(point)))
            {
                return link;
            }

            start += segment.Text.Length;
        }

        return null;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Cursor = LinkAt(e.GetPosition(this)) is null ? Cursor.Default : HudTheme.Hand;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        e.Handled |= Click(LinkAt(e.GetPosition(this)), _clicks, e, this);
    }

    /// <summary>True if the click was on a link and has been dealt with.</summary>
    internal static bool Click(FeedLinkSegmentViewModel? link, ILinkClicks clicks, PointerPressedEventArgs e, Visual on)
    {
        var button = e.GetCurrentPoint(on).Properties;
        if (link is null || !(button.IsLeftButtonPressed || button.IsRightButtonPressed))
        {
            return false;
        }

        if (button.IsRightButtonPressed)
        {
            clicks.ShowMenu(link, e);
        }
        else
        {
            clicks.Follow(link);
        }

        return true;
    }
}
