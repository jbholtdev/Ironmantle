using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ironmantle.Models;

namespace Ironmantle.Controls;

/// <summary>A panel whose contents a script decides: text, bars, buttons, choices, fields and tables, in groups, rows and tabs.</summary>
public sealed partial class ScriptPanelView : UserControl
{
    private readonly ScriptPanel _panel;
    private readonly Pile _root = new() { Margin = new Thickness(7, 6) };

    /// <summary>In the order the script added them.</summary>
    private readonly List<Part> _parts = [];

    /// <summary>The script is changing a control, not the player.</summary>
    private bool _applying;
    private int _queued;

    /// <summary>Passes on what is being typed in a field, if anything changed.</summary>
    private Action? _finishTyping;

    private readonly bool _design;

    /// <summary>With design, for the form builder, empty groups and tabs keep some room to put things in.</summary>
    public ScriptPanelView(ScriptPanel panel, bool design = false)
    {
        _panel = panel;
        _design = design;
        Content = new ScrollViewer { Content = _root };
        _panel.Changed += Queue;
        Queue();
    }

    /// <summary>For the form builder: does at once what would be done soon.</summary>
    internal void Refresh() => TakeNews();

    /// <summary>For the form builder: what is on screen, holders before what they hold.</summary>
    internal IEnumerable<(string Id, Control View)> Views => _parts.Where(part => part.View.IsEffectivelyVisible).Select(part => (part.Control.Id, part.View));

    /// <summary>For the form builder: what to click to open each tab.</summary>
    internal IEnumerable<(string Id, Control View)> Heads => _parts.Select(part => part.View).OfType<Tabs>().Where(tabs => tabs.IsEffectivelyVisible).SelectMany(tabs => tabs.Heads);

    private sealed class Part(ScriptControl control, Control view)
    {
        public ScriptControl Control { get; set; } = control;

        public Control View { get; } = view;
    }

    private void Queue()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 0)
        {
            Dispatcher.UIThread.Post(TakeNews, DispatcherPriority.Background);
        }
    }

    private void TakeNews()
    {
        Interlocked.Exchange(ref _queued, 0);
        var moved = false;
        _applying = true;
        try
        {
            foreach (var (id, control) in _panel.Collect())
            {
                var at = _parts.FindIndex(part => part.Control.Id == id);
                if (control is null)
                {
                    moved |= at >= 0;
                    if (at >= 0)
                    {
                        _parts.RemoveAt(at);
                    }
                }
                else if (at >= 0 && _parts[at].Control.Type == control.Type)
                {
                    moved |= Place(_parts[at].Control) != Place(control);
                    Apply(_parts[at].View, control, _parts[at].Control);
                    _parts[at].Control = control;
                }
                else if (Make(control) is { } view)
                {
                    Apply(view, control, null);
                    if (_design && view is IHolder)
                    {
                        view.MinHeight = control.Type == "group" ? 58 : 34;
                    }

                    moved = true;
                    if (at >= 0)
                    {
                        _parts[at] = new Part(control, view);
                    }
                    else
                    {
                        _parts.Add(new Part(control, view));
                    }
                }
            }
        }
        finally
        {
            _applying = false;
        }

        if (moved)
        {
            Arrange();
        }
    }

    /// <summary>What decides where things go. Tabs have their names and whether they can be used drawn by what holds them.</summary>
    private static (string?, int, int, int, bool, string?, bool) Place(ScriptControl control) =>
        (control.In, control.Line, control.Width, control.Across, control.Hidden, control.Type == "tab" ? control.Text : null, control.Type != "tab" || control.Enabled);

    /// <summary>Takes everything out of where it is and puts it where it belongs.</summary>
    private void Arrange()
    {
        using var focus = new KeptFocus(this);
        _root.Empty();
        var within = _parts.Where(part => !part.Control.Hidden).ToLookup(part => part.Control.In ?? string.Empty);
        var holders = _parts.Where(part => part.View is IHolder).ToList();
        holders.ForEach(part => ((IHolder)part.View).Empty());
        holders.ForEach(part => ((IHolder)part.View).Fill([.. within[part.Control.Id]]));
        _root.Fill([.. within[string.Empty]]);
    }

    private void Tell(string id, object? value)
    {
        if (_applying)
        {
            return;
        }

        // Buttons and tick boxes do not take the keyboard, so clicking one does not end the typing by itself. The script
        // hears what was typed first, because the button may close the panel.
        var typing = _finishTyping;
        _finishTyping = null;
        typing?.Invoke();

        // So that a script can set back what the player just changed.
        if (_parts.Find(part => part.Control.Id == id) is { Control.Type: "toggle" or "choice" or "field" or "tabs" } used)
        {
            used.Control = used.Control with { Value = JsonSerializer.SerializeToElement(value) };
        }

        _panel.Tell(id, value);
    }

    private Control? Make(ScriptControl control)
    {
        var id = control.Id;
        switch (control.Type)
        {
            case "label":
                return new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };

            case "bar":
                return new Bar();

            case "button":
                var button = new Button { Focusable = false, Classes = { "form-button" }, Padding = new Thickness(4, 1), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
                button.Click += (_, _) => Tell(id, null);
                return button;

            case "toggle":
                var toggle = new CheckBox { Focusable = false, Classes = { "form-choice" } };
                toggle.IsCheckedChanged += (_, _) => Tell(id, toggle.IsChecked == true);
                return toggle;

            case "choice":
                var choice = new ComboBox { Classes = { "form-field" }, HorizontalAlignment = HorizontalAlignment.Stretch };
                choice.SelectionChanged += (_, _) =>
                {
                    if (choice.SelectedItem is string pick)
                    {
                        Tell(id, pick);
                    }
                };
                return Captioned(choice);

            case "field":
                var field = new TextBox { Classes = { "form-field" }, MaxLength = 1000 };
                var last = string.Empty;
                field.GotFocus += (_, _) =>
                {
                    if (!KeptFocus.IsMoving)
                    {
                        last = field.Text ?? string.Empty;
                    }
                };
                field.TextChanged += (_, _) =>
                {
                    if (field.IsFocused)
                    {
                        _finishTyping = () => Finish(always: false);
                    }
                };
                field.LostFocus += (_, _) =>
                {
                    if (!KeptFocus.IsMoving)
                    {
                        Finish(always: false);
                    }
                };
                field.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter)
                    {
                        Finish(always: true);
                        e.Handled = true;
                    }
                };
                return Captioned(field);

                void Finish(bool always)
                {
                    var text = field.Text ?? string.Empty;
                    if (always || text != last)
                    {
                        last = text;
                        Tell(id, text);
                    }
                }

            case "table":
                var table = new Table(cells => Tell(id, cells));
                return control.Tall > 0 ? new ScrollViewer { Content = table, Background = HudTheme.Trough, Height = table.HeightOf(control) } : table;

            case "group":
                return new Group();

            case "row":
                return new Row();

            case "tabs":
                return new Tabs(tab => Tell(id, tab));

            case "tab":
                return new Pile();

            default:
                return null;
        }
    }

    private static Grid Captioned(Control control)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        Grid.SetColumn(control, 1);
        row.Children.Add(new TextBlock { FontSize = 14, Foreground = HudTheme.Dim, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(control);
        return row;
    }

    /// <summary>What the player typed or picked stays unless the script really changes the value.</summary>
    private static void Apply(Control view, ScriptControl now, ScriptControl? before)
    {
        view.IsEnabled = now.Enabled;
        ToolTip.SetTip(view, now.Type == "field" ? null : now.Hint);
        var newValue = before is null || before.ValueText != now.ValueText;
        switch (view)
        {
            case TextBlock label:
                label.Text = now.ValueText;
                label.Foreground = Ink(now.Color) ?? HudTheme.Ink;
                break;

            case Bar bar:
                bar.Show(now);
                break;

            case CheckBox toggle:
                toggle.Content = now.Text;
                if (newValue)
                {
                    toggle.IsChecked = now.ValueOn;
                }

                break;

            case Button button:
                button.Content = now.ValueText;
                button.ClearValue(ForegroundProperty);
                if (Ink(now.Color) is { } ink)
                {
                    button.Foreground = ink;
                }

                break;

            case Table table:
                table.Show(now);
                break;

            case ScrollViewer { Content: Table table } viewer:
                var atEnd = viewer.Offset.Y >= viewer.Extent.Height - viewer.Viewport.Height - 1;
                table.Show(now);
                if (atEnd && before is not null && now.Columns is null)
                {
                    // A list that grows, such as a log, stays at its newest line until you scroll up.
                    Dispatcher.UIThread.Post(viewer.ScrollToEnd, DispatcherPriority.Background);
                }

                break;

            case Group group:
                group.Show(now);
                break;

            case Tabs tabs:
                if (newValue)
                {
                    tabs.Open(now.ValueText);
                }

                break;

            case IHolder:
                break;

            case Grid { Children: [TextBlock caption, var control] }:
                caption.Text = now.Text;
                caption.Margin = new Thickness(0, 0, string.IsNullOrEmpty(now.Text) ? 0 : 7, 0);
                if (control is ComboBox choice)
                {
                    var choices = now.Choices ?? [];
                    var relisted = before?.Choices?.SequenceEqual(choices) != true;
                    if (relisted)
                    {
                        choice.ItemsSource = choices;
                    }

                    if (relisted || newValue)
                    {
                        choice.SelectedItem = choices.Find(pick => pick == now.ValueText);
                    }
                }
                else if (control is TextBox field)
                {
                    field.Watermark = now.Hint;
                    if (newValue && field.Text != now.ValueText)
                    {
                        field.Text = now.ValueText;
                    }
                }

                break;
        }
    }

    /// <summary>One of the names the library lists, or #rrggbb. Null for none, or one that is neither.</summary>
    internal static IBrush? Ink(string? color) => color?.ToLowerInvariant() switch
    {
        null or "" => null,
        "red" => HudTheme.Solid("#FF8080"),
        "orange" => HudTheme.Solid("#FFA66B"),
        "amber" or "yellow" => HudTheme.Solid("#FFC64D"),
        "green" => HudTheme.Solid("#8FE08F"),
        "blue" => HudTheme.Solid("#8FBCFF"),
        "purple" => HudTheme.Solid("#BFAAFF"),
        "gold" => HudTheme.Gold,
        "gray" or "grey" => HudTheme.Dim,
        "white" => HudTheme.White,
        _ => Color.TryParse(color, out _) ? HudTheme.Solid(color) : null
    };

    private sealed class Bar : Control
    {
        private ScriptControl _control = new();

        public Bar()
        {
            Height = 23;
            ClipToBounds = true;
        }

        public void Show(ScriptControl control)
        {
            _control = control;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            var max = _control.Max > 0 ? _control.Max : 100;
            var style = _control.Color?.ToLowerInvariant() switch
            {
                "red" => MeterStyle.Health,
                "amber" or "yellow" or "gold" => MeterStyle.Stamina,
                "green" => MeterStyle.Mind,
                "purple" => MeterStyle.Stance,
                "orange" => MeterStyle.Encumbrance,
                "gray" or "grey" or "white" => MeterStyle.Spirit,
                _ => MeterStyle.Mana
            };
            var note = _control.Note ?? (max == 100 ? string.Empty : $"{_control.ValueNumber:0.#}/{max:0.#}");
            HudTheme.Meter(context, new Rect(Bounds.Size), style, _control.Text ?? string.Empty, note, _control.ValueNumber * 100 / max, 0);
        }
    }

    /// <summary>Lines of text in columns. The first column takes the room the others leave.</summary>
    private sealed class Table(Action<List<string>> pick) : Control
    {
        private const double Row = 21;
        private const double Gap = 12;

        public double HeightOf(ScriptControl control) => (control.Tall + (control.Columns is { Count: > 0 } ? 1 : 0)) * Row;

        private static readonly IBrush Head = HudTheme.Solid("#14181D");
        private static readonly IBrush Rule = HudTheme.Solid("#1C2027");

        private List<List<ScriptCell>> _rows = [];
        private List<string> _columns = [];
        private double[] _widths = [];
        private bool _click;
        private int _hover = -1;
        private int _over = -1;
        private string? _hint;

        private int HeadRows => _columns.Count > 0 ? 1 : 0;

        public void Show(ScriptControl control)
        {
            _rows = control.Rows();
            _columns = control.Columns ?? [];
            _click = control.Click;
            _hint = control.Hint;
            _over = -1;
            _widths = new double[Math.Max(_columns.Count, _rows.Count == 0 ? 0 : _rows.Max(row => row.Count))];
            for (var i = 0; i < _widths.Length; i++)
            {
                var cells = _rows.Select(row => row.ElementAtOrDefault(i)?.Text ?? string.Empty).Append(_columns.ElementAtOrDefault(i) ?? string.Empty);
                _widths[i] = cells.Max(cell => HudTheme.Label(cell, HudTheme.Semi, 14, HudTheme.Ink).Width) + Gap;
            }

            InvalidateMeasure();
            InvalidateVisual();
        }

        protected override Size MeasureOverride(Size available) =>
            new(double.IsInfinity(available.Width) ? _widths.Sum() : available.Width, (_rows.Count + HeadRows) * Row);

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(HudTheme.Clear, new Rect(Bounds.Size));
            if (HeadRows > 0)
            {
                context.FillRectangle(Head, new Rect(0, 0, Bounds.Width, Row));
                Line(context, _columns.Select(name => new ScriptCell(name, "gray")).ToList(), 0, HudTheme.Dim);
            }

            for (var i = 0; i < _rows.Count; i++)
            {
                var y = (i + HeadRows) * Row;
                if (i == _hover)
                {
                    context.FillRectangle(Rule, new Rect(0, y, Bounds.Width, Row));
                }

                context.FillRectangle(Rule, new Rect(0, y + Row - 1, Bounds.Width, 1));
                Line(context, _rows[i], y, HudTheme.Ink);
            }
        }

        private void Line(DrawingContext context, List<ScriptCell> cells, double y, IBrush ink)
        {
            var x = 5.0;
            var first = Math.Max(40, Bounds.Width - _widths.Skip(1).Sum() - 5);
            for (var i = 0; i < _widths.Length && x < Bounds.Width; i++)
            {
                var width = i == 0 ? first : _widths[i];
                if (i < cells.Count)
                {
                    HudTheme.Text(context, cells[i].Text, HudTheme.Regular, 14, Ink(cells[i].Color) ?? ink, x, y + (Row / 2), Math.Min(width - 4, Bounds.Width - x));
                }

                x += width;
            }
        }

        private int RowAt(PointerEventArgs e)
        {
            var row = (int)Math.Floor(e.GetPosition(this).Y / Row) - HeadRows;
            return _click && row >= 0 && row < _rows.Count ? row : -1;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var row = RowAt(e);
            var over = (int)Math.Floor(e.GetPosition(this).Y / Row) - HeadRows;
            if (over != _over)
            {
                // The first column gives way when it is tight, so the whole line can be read here.
                _over = over;
                var line = over >= 0 && over < _rows.Count ? string.Join("   ", _rows[over].Select(cell => cell.Text)) : string.Empty;
                ToolTip.SetTip(this, string.Join("\n", new[] { line, _hint }.Where(part => !string.IsNullOrEmpty(part))) is { Length: > 0 } tip ? tip : null);
            }

            if (row != _hover)
            {
                _hover = row;
                Cursor = row >= 0 ? HudTheme.Hand : Cursor.Default;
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
            if (RowAt(e) is >= 0 and var row && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                pick(_rows[row].Select(cell => cell.Text).ToList());
                e.Handled = true;
            }
        }
    }
}
