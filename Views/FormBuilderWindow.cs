using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Scripting;

namespace Ironmantle.Views;

/// <summary>
/// Draws the forms of a script: controls to drag on the left, the form as it will look in the middle, and what there is
/// to say about the one you picked on the right. The script itself is only changed by Save.
/// </summary>
public sealed class FormBuilderWindow : Window
{
    private const int MostUndo = 200;

    private static readonly (string Kind, string Name, string About)[] Kit =
    [
        ("label", "Label", "Text the script can change"),
        ("field", "Field", "Something to type in"),
        ("button", "Button", "Runs a piece of your script"),
        ("toggle", "Tick box", "On or off"),
        ("choice", "Drop-down", "Pick one of several"),
        ("bar", "Bar", "Health, mana or anything else with a most"),
        ("list", "List", "Lines of text, such as a log"),
        ("table", "Table", "Rows and columns"),
        ("group", "Group", "A frame with things in it. Groups can go in groups."),
        ("tabs", "Tabs", "Pages, one at a time")
    ];

    private static readonly string[] ColorNames = ["red", "orange", "amber", "green", "blue", "purple", "gold", "gray", "white"];

    private readonly bool _ruby;
    private readonly ComboBox _picker = new() { Classes = { "form-field" }, MinWidth = 170, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _stage = new() { Background = HudTheme.Dock, BorderBrush = HudTheme.BrassLine, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16) };
    private readonly Canvas _overlay = new() { Background = Brushes.Transparent, Focusable = true, ClipToBounds = false };
    private readonly Panel _ground = new() { MinHeight = 240 };
    private readonly Rectangle _chosenMark = new() { Stroke = HudTheme.Solid("#7FC8FF"), StrokeThickness = 1.5, IsHitTestVisible = false, IsVisible = false };
    private readonly Rectangle _dropMark = new() { Fill = HudTheme.Solid("#FFD24A"), IsHitTestVisible = false, IsVisible = false, RadiusX = 1.5, RadiusY = 1.5 };
    private readonly StackPanel _about = new() { Spacing = 7, Margin = new Thickness(12, 10) };
    private readonly TextBlock _note = new() { Foreground = HudTheme.Dim, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _undo;
    private readonly Button _redo;
    private readonly Button _try;

    /// <summary>For each set of tabs, the one that is open here.</summary>
    private readonly Dictionary<FormPart, FormPart> _open = [];
    private readonly List<(string Form, int[] Chosen)> _before = [];
    private readonly List<(string Form, int[] Chosen)> _after = [];
    private string _original;
    private string _script;
    private FormDesign _form = new();
    private ScriptPanelView? _view;
    private FormPart? _chosen;
    private string? _lastEdit;
    private string _written = string.Empty;
    private bool _trying;
    private bool _filling;
    private bool _closing;

    private FormPart? _dragged;
    private Point _dragStart;
    private bool _dragMoved;
    private Spot? _spot;

    /// <summary>Where a dragged part would land: in a holder, or next to another part in a row of their own.</summary>
    private sealed record Spot(FormPart? Holder, int Index, FormPart? Beside, bool After, Rect Mark);

    /// <summary>Shows the form with this name, or the script's first, or a new one if it has none.</summary>
    internal FormBuilderWindow(string script, bool ruby, string? form = null)
    {
        _original = _script = script;
        _ruby = ruby;
        Title = "Form builder";
        Width = 1180;
        Height = 780;
        MinWidth = 820;
        MinHeight = 480;
        Background = HudTheme.Ground;
        FontFamily = HudTheme.Body;
        FontSize = 14;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _undo = Tool("Undo", "Takes back the last change (Ctrl+Z)", Undo);
        _redo = Tool("Redo", "Does it again (Ctrl+Y)", Redo);
        _try = Tool("Try it", "Use the form as it will work, to see how it feels", ToggleTry);
        var save = Tool("Save", "Puts the form in your script (Ctrl+S). The script editor still has to save the file.", () => SaveAnd(null), "login-primary");
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        bar.Children.AddRange([save, Tool("Cancel", "Closes this without changing your script", Close), _undo, _redo, _try, new TextBlock { Text = "Form", Foreground = HudTheme.Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) }, _picker]);
        var top = new DockPanel { Margin = new Thickness(8, 6) };
        DockPanel.SetDock(bar, Dock.Left);
        _note.Margin = new Thickness(14, 0, 0, 0);
        top.Children.AddRange([bar, _note]);

        var kit = new StackPanel { Spacing = 4, Margin = new Thickness(8) };
        kit.Children.Add(new TextBlock { Text = "Drag onto the form", Foreground = HudTheme.Dim, Margin = new Thickness(2, 0, 0, 4) });
        foreach (var (kind, name, about) in Kit)
        {
            var piece = new Border
            {
                Tag = kind,
                Background = HudTheme.Solid("#161B22"),
                BorderBrush = HudTheme.BrassDark,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(10, 5),
                Cursor = HudTheme.Hand,
                Child = new TextBlock { Text = name, Foreground = HudTheme.Ink }
            };
            ToolTip.SetTip(piece, about);
            piece.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(piece).Properties.IsLeftButtonPressed && !_trying)
                {
                    e.Pointer.Capture(piece);
                    e.Handled = true;
                    Begin(FormEdit.Make(_form, kind), e);
                }
            };
            Follow(piece);
            kit.Children.Add(piece);
        }

        _overlay.Children.AddRange([_chosenMark, _dropMark]);
        _ground.Children.Add(_overlay);
        _stage.Child = _ground;
        _overlay.PointerPressed += OnPressed;
        _overlay.DoubleTapped += (_, e) =>
        {
            if (At(e.GetPosition(_overlay)) is { } part && FormEdit.HasHandler(part))
            {
                SaveAnd(part);
            }
        };
        Follow(_overlay);

        var middle = new ScrollViewer { Content = _stage, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Background = HudTheme.Trough };
        middle.PointerPressed += (_, e) =>
        {
            // Beside the form: about the form itself.
            if (!e.Handled && !_trying)
            {
                Choose(null);
            }
        };
        var right = new Border { Child = new ScrollViewer { Content = _about }, Background = HudTheme.Dock, BorderBrush = HudTheme.BrassDark, BorderThickness = new Thickness(1, 0, 0, 0) };
        var left = new Border { Child = new ScrollViewer { Content = kit }, Background = HudTheme.Dock, BorderBrush = HudTheme.BrassDark, BorderThickness = new Thickness(0, 0, 1, 0) };
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), ColumnDefinitions = new ColumnDefinitions("170,*,290") };
        Place(top, 0, 0, 3);
        Place(left, 1, 0);
        Place(middle, 1, 1);
        Place(right, 1, 2);
        Content = root;

        _picker.SelectionChanged += (_, _) => Picked();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        var forms = FormText.Read(script, ruby).Forms;
        Load(forms.Find(one => one.Name.Equals(form, StringComparison.OrdinalIgnoreCase)) ?? forms.FirstOrDefault() ?? NewForm(forms));

        void Place(Control control, int row, int column, int span = 1)
        {
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            Grid.SetColumnSpan(control, span);
            root.Children.Add(control);
        }
    }

    /// <summary>Save was pressed: the script as it is now, and where to go in it, if anywhere.</summary>
    public event Action<string, int?>? Saved;

    // ---- for tests --------------------------------------------------------------------------

    internal FormDesign Form => _form;

    internal FormPart? Chosen => _chosen;

    internal StackPanel About => _about;

    internal string? Note => _note.Text;

    /// <summary>Where a part is, in this window.</summary>
    internal Rect Where(FormPart part) => PlaceOf(part) is { } place ? new Rect(_overlay.TranslatePoint(place.Position, this)!.Value, place.Size) : default;

    // ---- the form ---------------------------------------------------------------------------

    private static Button Tool(string text, string tip, Action click, string look = "login-secondary")
    {
        var button = HudTheme.FlatButton(text, click, look);
        ToolTip.SetTip(button, tip);
        return button;
    }

    private static FormDesign NewForm(List<FormDesign> forms) => new()
    {
        Name = Enumerable.Range(1, 1000).Select(number => number == 1 ? "main" : "form" + number).First(name => !forms.Exists(form => form.Name.Equals(name, StringComparison.OrdinalIgnoreCase))),
        Title = "My form"
    };

    private void Load(FormDesign form)
    {
        _form = form;
        _written = Text();
        _chosen = null;
        _open.Clear();
        _before.Clear();
        _after.Clear();
        _lastEdit = null;
        FillPicker();
        Redraw();
        ShowAbout();
    }

    private string Text() => FormText.Write(_form, _ruby);

    private bool IsNew => _form.End <= _form.Start;

    /// <summary>The script with what was done to the form.</summary>
    private string Whole() => Text() != _written || (IsNew && _form.Parts.Count > 0) ? FormEdit.Put(_script, _form, _ruby) : _script;

    private void FillPicker()
    {
        _filling = true;
        var names = FormText.Read(_script, _ruby).Forms.Where(form => form.Start != _form.Start || IsNew).Select(form => form.Name).Append(_form.Name).ToList();
        _picker.ItemsSource = names.Append("New form...").ToList();
        _picker.SelectedIndex = names.Count - 1;
        _filling = false;
    }

    private void Picked()
    {
        if (_filling || _picker.SelectedIndex < 0)
        {
            return;
        }

        var isNew = _picker.SelectedIndex == _picker.ItemCount - 1;
        var name = (string)_picker.SelectedItem!;
        if (!isNew && name == _form.Name)
        {
            return;
        }

        _script = Whole();
        var forms = FormText.Read(_script, _ruby).Forms;
        Load(isNew ? NewForm(forms) : forms.Find(form => form.Name == name) ?? NewForm(forms));
    }

    /// <summary>The form as the script would show it, except that hidden things are there to be seen and lists have something in them.</summary>
    private void Redraw()
    {
        var parts = _form.All().ToDictionary(part => part.Id);
        var panel = new ScriptPanel("builder", _form.Title, string.Empty, (id, value) => Used(parts.GetValueOrDefault(id), value));
        foreach (var control in _form.Controls())
        {
            var part = parts[control.Id];
            panel.Put(control.Id, ScriptControl.From(_trying ? control : control with
            {
                Hidden = false,
                Hint = part.Kind == "field" ? control.Hint : null,
                Value = part.Kind switch
                {
                    "tabs" => WireControl.Json(OpenTab(part)?.Id ?? string.Empty),
                    "list" => """[["First line"],["Second line"],["Third line"]]""",
                    "table" => JsonSerializer.Serialize(new[] { part.Items.Select(_ => "...").DefaultIfEmpty("...") }),
                    _ => control.Value
                }
            }));
        }

        if (_view is not null)
        {
            _view.LayoutUpdated -= OnLayout;
            _ground.Children.Remove(_view);
        }

        _view = new ScriptPanelView(panel, design: !_trying);
        _view.Refresh();
        _view.LayoutUpdated += OnLayout;
        _overlay.IsVisible = !_trying;
        _ground.Children.Insert(0, _view);
        _stage.Width = _form.Width > 0 ? _form.Width : 380;
        _undo.IsEnabled = _before.Count > 0;
        _redo.IsEnabled = _after.Count > 0;
    }

    private void OnLayout(object? sender, EventArgs e) => ShowChosen();

    private void Used(FormPart? part, object? value)
    {
        var told = value switch
        {
            null => "clicked",
            IEnumerable<string> row => $"clicked on {string.Join(", ", row)}",
            bool on => on ? "ticked" : "not ticked",
            string id when part?.Kind == "tabs" => part.Parts.Find(tab => tab.Id == id)?.Text ?? id,
            _ => $"\"{value}\""
        };
        Say($"{part?.Name}: {told}");
    }

    private void Say(string text, bool wrong = false)
    {
        _note.Text = text;
        _note.Foreground = wrong ? HudTheme.Solid("#FF8A7A") : HudTheme.Dim;
    }

    private void ToggleTry()
    {
        _trying = !_trying;
        _try.Content = _trying ? "Back to building" : "Try it";
        Say(_trying ? "Use the form. What your script would hear is shown here." : string.Empty);
        Choose(null);
        Redraw();
    }

    // ---- changes ----------------------------------------------------------------------------

    /// <summary>One thing to undo. Typing in the same box goes together.</summary>
    private void Change(Action change, string? what = null)
    {
        if (what is null || what != _lastEdit)
        {
            _before.Add(Now());
            if (_before.Count > MostUndo)
            {
                _before.RemoveAt(0);
            }
        }

        _after.Clear();
        _lastEdit = what;
        change();
        Say(string.Empty);
        Redraw();
    }

    private (string, int[]) Now() => (FormText.Write(_form, false), PathOf(_chosen));

    private void Undo() => Step(_before, _after);

    private void Redo() => Step(_after, _before);

    private void Step(List<(string Form, int[] Chosen)> from, List<(string Form, int[] Chosen)> to)
    {
        if (from.Count == 0 || _trying)
        {
            return;
        }

        to.Add(Now());
        var (text, chosen) = from[^1];
        from.RemoveAt(from.Count - 1);
        var form = FormText.Read(text, false).Forms[0];
        (form.Start, form.End) = (_form.Start, _form.End);
        _form = form;
        _open.Clear();
        _lastEdit = null;
        FillPicker();
        Redraw();
        Choose(Follow(chosen));

        FormPart? Follow(int[] path)
        {
            FormPart? part = null;
            foreach (var at in path)
            {
                part = FormEdit.Inside(_form, part).ElementAtOrDefault(at) ?? part;
            }

            return part;
        }
    }

    private int[] PathOf(FormPart? part)
    {
        var path = new List<int>();
        for (; part is not null; part = FormEdit.HolderOf(_form, part))
        {
            path.Insert(0, FormEdit.Inside(_form, FormEdit.HolderOf(_form, part)).IndexOf(part));
        }

        return [.. path];
    }

    private FormPart? OpenTab(FormPart tabs) => _open.GetValueOrDefault(tabs) is { } open && tabs.Parts.Contains(open) ? open : FormText.Tab(tabs, tabs.Value) ?? tabs.Parts.FirstOrDefault();

    private void Choose(FormPart? part)
    {
        _chosen = part;

        // It may be on a tab that is not open.
        var turned = false;
        for (var inner = part; inner is not null; inner = FormEdit.HolderOf(_form, inner))
        {
            if (inner.Kind == "tab" && FormEdit.HolderOf(_form, inner) is { } tabs && OpenTab(tabs) != inner)
            {
                _open[tabs] = inner;
                turned = true;
            }
        }

        if (turned)
        {
            Redraw();
        }

        ShowAbout();
        ShowChosen();
    }

    private void Delete()
    {
        if (_chosen is not { } part || _trying)
        {
            return;
        }

        var holder = FormEdit.HolderOf(_form, part);
        Change(() => FormEdit.Remove(_form, part));
        Choose(holder is not null && _form.All().Contains(holder) && holder.Kind != "row" ? holder : null);
    }

    private void AddTab(FormPart tabs)
    {
        var tab = FormEdit.NewTab(tabs);
        Change(() => tabs.Parts.Add(tab));
        Choose(tab);
    }

    // ---- where things are -------------------------------------------------------------------

    private Rect? BoundsOf(Control view) => view.TranslatePoint(default, _overlay) is { } at ? new Rect(at, view.Bounds.Size) : null;

    /// <summary>A tab is where it is clicked, everything else where it is seen.</summary>
    private Rect? PlaceOf(FormPart part)
    {
        var views = part.Kind == "tab" ? _view!.Heads : _view!.Views;
        return views.FirstOrDefault(view => view.Id == part.Id) is { View: { } view } ? BoundsOf(view) : null;
    }

    private Rect? RoomOf(FormPart holder) => _view!.Views.FirstOrDefault(view => view.Id == holder.Id) is { View: { } view } ? BoundsOf(view) : null;

    /// <summary>The innermost part at a point. Rows are only there to hold others, unless they have a name.</summary>
    private FormPart? At(Point point)
    {
        var parts = _form.All().ToDictionary(part => part.Id);
        foreach (var (id, view) in _view!.Heads)
        {
            if (BoundsOf(view)?.Contains(point) == true)
            {
                return parts.GetValueOrDefault(id);
            }
        }

        return _view.Views.Where(view => BoundsOf(view.View)?.Contains(point) == true).Select(view => parts.GetValueOrDefault(view.Id))
            .LastOrDefault(part => part is not null and not { Kind: "row", Name.Length: 0 } and not { Kind: "tab" });
    }

    private void ShowChosen()
    {
        var place = _trying || _chosen is null ? null : PlaceOf(_chosen);
        if (_chosenMark.IsVisible != place is not null)
        {
            _chosenMark.IsVisible = place is not null;
        }

        if (place is { } at)
        {
            Mark(_chosenMark, at.Inflate(2));
        }
    }

    private static void Mark(Rectangle mark, Rect at)
    {
        if (Canvas.GetLeft(mark) != at.X || Canvas.GetTop(mark) != at.Y || mark.Width != at.Width || mark.Height != at.Height)
        {
            Canvas.SetLeft(mark, at.X);
            Canvas.SetTop(mark, at.Y);
            (mark.Width, mark.Height) = (at.Width, at.Height);
        }
    }

    // ---- dragging ---------------------------------------------------------------------------

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_overlay).Properties.IsLeftButtonPressed)
        {
            return;
        }

        e.Handled = true;
        _overlay.Focus();
        var part = At(e.GetPosition(_overlay));
        Choose(part);
        if (part is not null)
        {
            e.Pointer.Capture(_overlay);
            Begin(part, e);
        }
    }

    private void Begin(FormPart part, PointerEventArgs e)
    {
        (_dragged, _dragStart, _dragMoved, _spot) = (part, e.GetPosition(this), false, null);
    }

    /// <summary>What was pressed there is dragged until the button is let go.</summary>
    private void Follow(Control from)
    {
        from.PointerMoved += (_, e) =>
        {
            if (_dragged is null)
            {
                return;
            }

            var moved = e.GetPosition(this) - _dragStart;
            _dragMoved |= Math.Abs(moved.X) + Math.Abs(moved.Y) > 5;
            if (_dragMoved)
            {
                from.Cursor = new Cursor(StandardCursorType.DragMove);
                ShowSpot(SpotAt(e.GetPosition(_overlay), _dragged));
            }
        };
        from.PointerReleased += (_, e) =>
        {
            // Letting go of the pointer ends the drag, so the drop comes first.
            Drop(from != _overlay);
            e.Pointer.Capture(null);
            from.Cursor = from == _overlay ? null : HudTheme.Hand;
        };
        from.PointerCaptureLost += (_, _) =>
        {
            _dragged = null;
            ShowSpot(null);
        };
    }

    private void ShowSpot(Spot? spot)
    {
        _spot = spot;
        _dropMark.IsVisible = spot is not null;
        if (spot is not null)
        {
            Mark(_dropMark, spot.Mark);
        }
    }

    private void Drop(bool isNew)
    {
        var (part, spot, moved) = (_dragged, _spot, _dragMoved);
        _dragged = null;
        ShowSpot(null);
        if (part is null || (moved && spot is null) || (!moved && !isNew))
        {
            return;
        }

        if (spot is null)
        {
            // Clicked in the list, not dragged: it goes below what is chosen.
            var after = _chosen is { Kind: "tab" or "group" } ? null : _chosen;
            var holder = after is null ? _chosen : FormEdit.HolderOf(_form, after);
            if (holder?.Kind == "row")
            {
                (after, holder) = (holder, FormEdit.HolderOf(_form, holder));
            }

            spot = new Spot(holder, after is null ? int.MaxValue : FormEdit.Inside(_form, holder).IndexOf(after) + 1, null, false, default);
        }

        var goes = spot.Beside is null ? FormEdit.Fits(_form, part, spot.Holder) : true;
        if (!goes)
        {
            Say("That group is locked. Untick Locked first.", wrong: true);
            return;
        }

        if (!isNew && spot.Beside is null && FormEdit.Inside(_form, spot.Holder) is var around && around.IndexOf(part) is >= 0 and var from && (spot.Index == from || spot.Index == from + 1))
        {
            return;
        }

        Change(() => _ = spot.Beside is { } beside ? FormEdit.Beside(_form, part, beside, spot.After) : FormEdit.Move(_form, part, spot.Holder, spot.Index));
        Choose(part);
    }

    private const double Thick = 3;

    private Spot? SpotAt(Point point, FormPart part)
    {
        var whole = new Rect(_overlay.Bounds.Size);
        if (!whole.Inflate(8).Contains(point))
        {
            return null;
        }

        if (part.Kind == "tab")
        {
            return TabSpot(point, part);
        }

        // The innermost holder it may go in. Near the top or bottom edge of one it goes outside.
        var holders = _form.All().Where(holder => holder.Kind is "group" or "row" or "tab" && FormEdit.Fits(_form, part, holder)).Reverse();
        var holder = holders.FirstOrDefault(one => RoomOf(one) is { } room && room.Deflate(new Thickness(0, Math.Min(6, room.Height / 4))).Contains(point));
        if (holder is null && !FormEdit.Fits(_form, part, null))
        {
            return null;
        }

        var inside = holder is null ? whole.Deflate(new Thickness(7, 6)) : RoomOf(holder)!.Value;
        inside = holder?.Kind == "group" ? inside.Deflate(new Thickness(7, 5, 7, 7)) : inside;
        var others = FormEdit.Inside(_form, holder).Select((one, at) => (Part: one, At: at, Place: PlaceOf(one))).Where(one => one.Place is not null).Select(one => (one.Part, one.At, Place: one.Place!.Value)).ToList();
        if (others.Count == 0)
        {
            return new Spot(holder, 0, null, false, new Rect(inside.X, inside.Bottom - Math.Min(20, inside.Height / 2), inside.Width, Thick));
        }

        if (holder?.Kind == "row" || holder?.Across > 1)
        {
            // Read like a page: before the first one that comes after this point.
            var next = others.FirstOrDefault(one => point.Y < one.Place.Y || (point.Y <= one.Place.Bottom && point.X < one.Place.Center.X));
            var by = next.Part is null ? others[^1].Place : next.Place;
            return new Spot(holder, next.Part is null ? others[^1].At + 1 : next.At, null, false, new Rect(next.Part is null ? by.Right + 1 : by.X - Thick - 1, by.Y, Thick, by.Height));
        }

        // Over the left or right end of another one, the two share a row.
        var over = others.FirstOrDefault(one => point.Y >= one.Place.Y && point.Y <= one.Place.Bottom);
        if (over.Part is not null && over.Part != part && over.Part.Kind != "row" && part.Kind != "row")
        {
            var side = Math.Min(60, over.Place.Width * 0.22);
            if (point.X < over.Place.X + side)
            {
                return new Spot(null, 0, over.Part, false, new Rect(over.Place.X, over.Place.Y, Thick, over.Place.Height));
            }

            if (point.X > over.Place.Right - side)
            {
                return new Spot(null, 0, over.Part, true, new Rect(over.Place.Right - Thick, over.Place.Y, Thick, over.Place.Height));
            }
        }

        var below = others.FirstOrDefault(one => point.Y < one.Place.Center.Y);
        return below.Part is not null
            ? new Spot(holder, below.At, null, false, new Rect(inside.X, below.Place.Y - 4, inside.Width, Thick))
            : new Spot(holder, others[^1].At + 1, null, false, new Rect(inside.X, others[^1].Place.Bottom + 1, inside.Width, Thick));
    }

    /// <summary>A tab moves along its own strip, or to another one.</summary>
    private Spot? TabSpot(Point point, FormPart part)
    {
        foreach (var tabs in _form.All().Where(one => one.Kind == "tabs" && FormEdit.Fits(_form, part, one)))
        {
            var heads = tabs.Parts.Select((tab, at) => (At: at, Place: PlaceOf(tab))).Where(tab => tab.Place is not null).Select(tab => (tab.At, Place: tab.Place!.Value)).ToList();
            if (heads.Count == 0 || point.Y < heads[0].Place.Y - 12 || point.Y > heads[0].Place.Bottom + 12)
            {
                continue;
            }

            var next = heads.Where(tab => point.X < tab.Place.Center.X).Select(tab => ((int At, Rect Place)?)tab).FirstOrDefault();
            var by = next?.Place ?? heads[^1].Place;
            return new Spot(tabs, next?.At ?? (heads[^1].At + 1), null, false, new Rect(next is null ? by.Right : by.X, by.Y, Thick, by.Height));
        }

        return null;
    }

    // ---- about the chosen one ---------------------------------------------------------------

    private void ShowAbout()
    {
        _about.Children.Clear();
        if (_trying)
        {
            return;
        }

        if (_chosen is not { } part)
        {
            Heading("The form");
            Box("Name", "What the script calls it", _form.Name, name =>
            {
                if (!NameFine(name) || FormText.Read(_script, _ruby).Forms.Exists(other => (IsNew || other.Start != _form.Start) && other.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                {
                    Say(NameFine(name) ? $"There is already a form called {name}." : BadName, wrong: true);
                    return;
                }

                Change(() => _form.Name = name, "form name");
                FillPicker();
            });
            Box("Title", "What it says on its tab", _form.Title, text => Change(() => _form.Title = text, "form title"));
            Tick("Opens over the game", "Otherwise it opens in the dock. You can move it either way later.", _form.PopUp, on => Change(() => _form.PopUp = on));
            Number("Width over the game", "200 to 1400. Empty is 380.", _form.Width > 0 ? _form.Width : null, 200, 1400, value => Change(() => _form.Width = (int)(value ?? 0), "form width"));
            Small(_form.Parts.Count == 0 ? "Drag something from the left onto the form to begin." : "Click anything on the form to change it. Drag it to move it. Drop it on the left or right end of something else to put them side by side.");
            return;
        }

        Heading(Kit.FirstOrDefault(kind => kind.Kind == part.Kind).Name ?? (part.Kind == "tab" ? "Tab" : "Row"));
        Box("Name", FormEdit.HasHandler(part) || part.Kind == "bar" ? "What the script calls it" : "What the script calls it. Only needed if the script changes it.", part.Name, name =>
        {
            var needed = part.Kind is "field" or "button" or "toggle" or "choice";
            if (name.Length == 0 && !needed)
            {
                Change(() => part.Name = name, "name");
            }
            else if (!NameFine(name) || FormEdit.IsTaken(_form, name, part))
            {
                Say(NameFine(name) ? $"There is already something called {name}." : BadName, wrong: true);
            }
            else
            {
                Change(() => part.Name = name, "name");
            }
        });
        if (part.Kind is not ("list" or "table" or "tabs" or "row"))
        {
            Box(part.Kind == "group" ? "Title" : "Text", part.Kind == "group" ? "Empty is a plain frame" : null, part.Text ?? string.Empty, text => Change(() => part.Text = text, "text"), lines: part.Kind == "label");
        }

        switch (part.Kind)
        {
            case "field":
                Box("Starts with", null, part.Value ?? string.Empty, text => Change(() => part.Value = text, "value"));
                break;
            case "toggle":
                Tick("Ticked at first", null, part.On, on => Change(() => part.On = on));
                break;
            case "choice":
                Box("Choices", "One on each line", string.Join('\n', part.Items), text => Change(() => Fill(text), "items"), lines: true);
                Box("Starts with", "One of the choices", part.Value ?? string.Empty, text => Change(() => part.Value = text, "value"));
                break;
            case "bar":
                Number("Starts at", null, double.TryParse(part.Value, CultureInfo.InvariantCulture, out var now) ? now : 0, 0, 1e9, value => Change(() => part.Value = (value ?? 0).ToString(CultureInfo.InvariantCulture), "value"));
                Number("Full at", null, part.Max, 0.001, 1e9, value => Change(() => part.Max = value ?? 100, "max"));
                Box("Says at its end", "Instead of the numbers", part.Note ?? string.Empty, text => Change(() => part.Note = text, "note"));
                break;
            case "table":
                Box("Columns", "One on each line", string.Join('\n', part.Items), text => Change(() => Fill(text), "items"), lines: true);
                break;
            case "group":
                Number("Columns", "How many things go side by side", part.Across, 1, 12, value => Change(() => part.Across = (int)(value ?? 1), "columns"));
                break;
        }

        if (part.Kind is "list" or "table")
        {
            Number("Lines at once", "The rest scrolls. Empty shows them all.", part.Rows > 0 ? part.Rows : null, 1, 100, value => Change(() => part.Rows = (int)(value ?? 0), "rows"));
        }

        if (FormEdit.HolderOf(_form, part) is { } holder && (holder.Kind == "row" || holder.Across > 1))
        {
            Number("Width", holder.Kind == "row" ? "2 is twice as wide as 1" : "How many columns it takes", part.Width, 1, 20, value => Change(() => part.Width = (int)(value ?? 1), "width"));
        }

        if (part.Kind is "label" or "button" or "bar" or "group")
        {
            Colors(part);
        }

        if (part.Kind != "row")
        {
            Box("Hint", part.Kind == "field" ? "Gray words while it is empty" : "What the mouse shows over it", part.Hint ?? string.Empty, text => Change(() => part.Hint = text, "hint"));
        }

        Tick("Grayed out at first", null, part.Disabled, on => Change(() => part.Disabled = on));
        Tick("Hidden at first", "It stays in sight here, so you can work on it", part.Hidden, on => Change(() => part.Hidden = on));
        if (part.Kind == "group")
        {
            Tick("Locked", "Nothing is dragged into or out of this group by accident. Only for this window.", part.Locked, on => Change(() => part.Locked = on));
        }

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        if (part.Kind is "tabs" or "tab")
        {
            buttons.Children.Add(Tool("Add a tab", "One more page", () => AddTab(part.Kind == "tabs" ? part : FormEdit.HolderOf(_form, part)!)));
        }

        if (FormEdit.HasHandler(part))
        {
            buttons.Children.Add(Tool("Its code", "Saves, and goes to what your script does when this is used. Double-clicking it does the same.", () => SaveAnd(part)));
        }

        buttons.Children.Add(Tool("Delete", "Takes it off the form (Delete)", Delete, "login-danger"));
        foreach (var button in buttons.Children)
        {
            button.Margin = new Thickness(0, 0, 6, 6);
        }

        _about.Children.Add(buttons);

        void Fill(string text)
        {
            part.Items.Clear();
            part.Items.AddRange(text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
    }

    private const string BadName = "A name starts with a letter and has only letters, digits, - and _.";

    private static bool NameFine(string name) => FormText.NameShape().IsMatch(name);

    private void Heading(string text) => _about.Children.Add(new TextBlock { Text = text, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = HudTheme.Gold });

    private void Small(string text) => _about.Children.Add(new TextBlock { Text = text, Foreground = HudTheme.Muted, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 6, 0, 0) });

    private TextBox Box(string caption, string? about, string value, Action<string> set, bool lines = false)
    {
        var box = new TextBox { Classes = { "form-field" }, Text = value, AcceptsReturn = lines, MaxLength = 2000, Tag = caption, Watermark = about };
        if (lines)
        {
            box.MinHeight = 74;
            box.VerticalContentAlignment = VerticalAlignment.Top;
        }

        ToolTip.SetTip(box, about);
        box.TextChanged += (_, _) =>
        {
            var text = (box.Text ?? string.Empty).ReplaceLineEndings("\n");
            if (text != value)
            {
                value = text;
                set(text);
            }
        };
        var pile = new StackPanel { Spacing = 2 };
        pile.Children.AddRange([new TextBlock { Text = caption, Foreground = HudTheme.Dim, FontSize = 13 }, box]);
        _about.Children.Add(pile);
        return box;
    }

    /// <summary>Null when the box is empty.</summary>
    private void Number(string caption, string? about, double? value, double least, double most, Action<double?> set) =>
        Box(caption, about, value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty, text =>
        {
            if (text.Trim().Length == 0)
            {
                set(null);
            }
            else if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number >= least && number <= most)
            {
                set(number);
            }
            else
            {
                Say($"{caption} is a number from {least:0.###} to {most:0.###}.", wrong: true);
            }
        });

    private void Tick(string text, string? about, bool on, Action<bool> set)
    {
        var tick = new CheckBox { Classes = { "form-choice" }, Content = text, IsChecked = on, Focusable = false };
        ToolTip.SetTip(tick, about);
        tick.IsCheckedChanged += (_, _) => set(tick.IsChecked == true);
        _about.Children.Add(tick);
    }

    private void Colors(FormPart part)
    {
        var box = Box("Color", "A name or #rrggbb", part.Color ?? string.Empty, text => Change(() => part.Color = text, "color"));
        var row = new WrapPanel();
        foreach (var name in ColorNames)
        {
            var patch = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 5, 0), Background = ScriptPanelView.Ink(name), Cursor = HudTheme.Hand };
            ToolTip.SetTip(patch, name);
            patch.PointerPressed += (_, _) => box.Text = name;
            row.Children.Add(patch);
        }

        _about.Children.Add(row);
    }

    // ---- keys, saving and closing -----------------------------------------------------------

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var typing = e.Source is TextBox;
        var control = e.KeyModifiers == KeyModifiers.Control;
        Action? act = (e.Key, control) switch
        {
            (Key.S, true) => () => SaveAnd(null),
            (Key.Z, true) when !typing => Undo,
            (Key.Y, true) when !typing => Redo,
            (Key.Delete, false) when !typing => Delete,
            (Key.Escape, false) when _dragged is not null => () =>
            {
                _dragged = null;
                ShowSpot(null);
            },
            (Key.Escape, false) when _trying => ToggleTry,
            _ => null
        };
        if (act is not null)
        {
            e.Handled = true;
            act();
        }
    }

    private void SaveAnd(FormPart? handler)
    {
        var script = Whole();
        int? at = null;
        if (handler is not null)
        {
            if (FormEdit.Handler(script, _form, handler, _ruby) is { } code)
            {
                (script, at) = code;
            }
            else
            {
                Say(handler.Name.Length == 0 ? "Give it a name first." : $"Your script does not open this form yet: {(_ruby ? $"form = Ironmantle.form('{_form.Name}')" : $"var form = Form.Open(\"{_form.Name}\");")}", wrong: true);
                return;
            }
        }

        _closing = true;
        Saved?.Invoke(script, at);
        Close();
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closing || Whole() == _original)
        {
            return;
        }

        e.Cancel = true;
        var about = new TextBlock { Text = "What you did to the form is not in your script yet.", Margin = new Thickness(10), TextWrapping = TextWrapping.Wrap };
        if (await new Question("Form builder", "Close without saving?", about, "Close without saving", no: "Keep building").ShowDialog<bool>(this))
        {
            _closing = true;
            Close();
        }
    }
}
