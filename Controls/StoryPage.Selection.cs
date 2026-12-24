using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>Selecting text with the mouse: drag, double-click for a word, triple-click for a line.</summary>
public sealed partial class StoryPage
{
    /// <summary>How far the mouse may slip during a click before it counts as dragging.</summary>
    private const double Slip = 4;

    private static readonly IBrush Selected = HudTheme.Solid("#664A90E2");
    private static readonly Cursor TextCursor = new(StandardCursorType.Ibeam);

    // Line and character. The anchor stays where the drag began.
    private (int Line, int At) _anchor;
    private (int Line, int At) _caret;
    private FeedLinkSegmentViewModel? _pressedLink;
    private Point _pressedAt;
    private bool _pressed;
    private bool _dragging;

    /// <summary>Raised as a drag moves, and with null when it ends.</summary>
    public event Action<PointerEventArgs?>? DragChanged;

    private (int Line, int At) First => _anchor.CompareTo(_caret) <= 0 ? _anchor : _caret;

    private (int Line, int At) Last => _anchor.CompareTo(_caret) <= 0 ? _caret : _anchor;

    public string SelectedText
    {
        get
        {
            var lines = new List<string>();
            for (var i = First.Line; i <= Last.Line && i < _entries.Count && _anchor != _caret; i++)
            {
                var text = TextOf(i);
                var (from, to) = Part(i, text.Length);
                lines.Add(text[from..to]);
            }

            return string.Join(Environment.NewLine, lines);
        }
    }

    public void ClearSelection()
    {
        _caret = _anchor;
        InvalidateVisual();
    }

    /// <summary>Moves the loose end of the selection to a point on the page.</summary>
    public void ExtendTo(Point point)
    {
        if (_entries.Count > 0 && _dragging && PlaceAt(point) is var place && place != _caret)
        {
            _caret = place;
            InvalidateVisual();
        }
    }

    private string TextOf(int line) => string.Concat(_entries[line].Line.Segments.Select(segment => segment.Text));

    /// <summary>The selected part of a line.</summary>
    private (int From, int To) Part(int line, int length) =>
        (line == First.Line ? Math.Min(First.At, length) : 0, line == Last.Line ? Math.Min(Last.At, length) : length);

    private void ShiftSelection(int dropped)
    {
        (int, int) Shift((int Line, int At) place) => place.Line < dropped ? (0, 0) : (place.Line - dropped, place.At);
        _anchor = Shift(_anchor);
        _caret = Shift(_caret);
    }

    private void DrawSelection(DrawingContext context, int line, double y)
    {
        if (_anchor == _caret || line < First.Line || line > Last.Line)
        {
            return;
        }

        var length = TextOf(line).Length;
        var (from, to) = Part(line, length);
        if (to > from)
        {
            foreach (var box in Layout(_entries[line]).HitTestTextRange(from, to - from))
            {
                context.FillRectangle(Selected, box.Translate(new Vector(0, y)));
            }
        }
        else if (length == 0)
        {
            // An empty line inside the selection.
            context.FillRectangle(Selected, new Rect(0, y, 5, _entries[line].Height));
        }
    }

    private (int Line, int At) PlaceAt(Point point)
    {
        var y = 0.0;
        for (var i = 0; i < _entries.Count; i++)
        {
            var height = _entries[i].Height;
            if (point.Y < y + height || i == _entries.Count - 1)
            {
                return (i, CharacterAt(_entries[i], point.WithY(point.Y - y)));
            }

            y += height;
        }

        return default;
    }

    /// <summary>Row by row, because the layout's own hit test only answers for the first row of a wrapped line.</summary>
    private int CharacterAt(Entry entry, Point point)
    {
        if (point.Y < 0)
        {
            return 0;
        }

        var rows = Layout(entry).TextLines;
        var y = 0.0;
        foreach (var row in rows)
        {
            y += row.Height;
            if (point.Y < y)
            {
                var hit = row.GetCharacterHitFromDistance(point.X - row.Start);
                return Math.Clamp(hit.FirstCharacterIndex + hit.TrailingLength, row.FirstTextSourceIndex, row.FirstTextSourceIndex + row.Length);
            }
        }

        return entry.Line.Segments.Sum(segment => segment.Text.Length);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetPosition(this);
        var link = LinkAt(at);
        var button = e.GetCurrentPoint(this).Properties;
        if (button.IsRightButtonPressed)
        {
            if (SelectedText is { Length: > 0 } text && (link is null || IsSelected(at)))
            {
                clicks.ShowCopyMenu(text, e);
                e.Handled = true;
            }
            else
            {
                e.Handled |= StoryLine.Click(link, clicks, e, this);
            }

            return;
        }

        if (!button.IsLeftButtonPressed || _entries.Count == 0)
        {
            return;
        }

        // A link is followed on release, so that a drag may start on one.
        (_pressed, _dragging, _pressedAt, _pressedLink) = (true, false, at, link);
        e.Handled |= link is not null;
        clicks.Selecting(this);
        _anchor = _caret = PlaceAt(at);
        if (link is null && e.ClickCount > 1)
        {
            SelectAround(e.ClickCount == 2);
        }

        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        if (_pressed && (_dragging || Point.Distance(at, _pressedAt) > Slip))
        {
            _dragging = true;
            ExtendTo(at);
            DragChanged?.Invoke(e);
            return;
        }

        Cursor = LinkAt(at) is null ? TextCursor : HudTheme.Hand;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_pressed || e.InitialPressMouseButton != MouseButton.Left)
        {
            return;
        }

        var (link, dragged) = (_pressedLink, _dragging);
        EndDrag();
        if (link is not null && !dragged)
        {
            clicks.Follow(link);
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndDrag();
    }

    private void EndDrag()
    {
        var dragged = _dragging;
        (_pressed, _dragging, _pressedLink) = (false, false, null);
        if (dragged)
        {
            DragChanged?.Invoke(null);
        }
    }

    private bool IsSelected(Point point)
    {
        var place = PlaceAt(point);
        return place.CompareTo(First) >= 0 && place.CompareTo(Last) <= 0;
    }

    private void SelectAround(bool word)
    {
        var text = TextOf(_anchor.Line);
        var (from, to) = (0, text.Length);
        if (word)
        {
            static bool InWord(char c) => char.IsLetterOrDigit(c) || c is '\'' or '-' or '_';
            from = to = Math.Min(_anchor.At, text.Length);
            while (from > 0 && InWord(text[from - 1]))
            {
                from--;
            }

            while (to < text.Length && InWord(text[to]))
            {
                to++;
            }
        }

        _anchor = (_anchor.Line, from);
        _caret = (_anchor.Line, to);
    }
}
