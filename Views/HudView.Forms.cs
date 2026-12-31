using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Ironmantle.Controls;

namespace Ironmantle.Views;

/// <summary>Forms the game opens, such as offering silvers: small windows over the game that you can drag.</summary>
public sealed partial class HudView
{
    private const double Cascade = 28;

    // No background, so clicks beside a form reach the game.
    private readonly Canvas _forms = new() { ZIndex = 70 };

    // Lines that scripts put in the title bar. There is room for one: the newest.
    private readonly Panel _bars = new();

    /// <summary>Whether a control belongs to an open form, whose keys are its own.</summary>
    public bool IsInForm(Visual control) => _forms.IsVisualAncestorOf(control);

    private void InitializeForms()
    {
        SetRow(_forms, 1);
        _surface.Children.Add(_forms);
        _forms.SizeChanged += (_, _) =>
        {
            foreach (var form in _forms.Children.OfType<Border>())
            {
                Fit(form);
            }
        };
        _vm.FormShown += ShowForm;
        _vm.FormClosed += CloseForm;
        _vm.BarShown += ShowBar;
        _vm.BarClosed += bar =>
        {
            _bars.Children.Remove(bar);
            PlaceBars();
        };
    }

    private void ShowBar(QuickBar bar)
    {
        if (!_bars.Children.Contains(bar))
        {
            _bars.Children.Add(bar);
            PlaceBars();
        }
    }

    // The room name shares its space only while there is something to show.
    private void PlaceBars()
    {
        for (var i = 0; i < _bars.Children.Count; i++)
        {
            _bars.Children[i].IsVisible = i == _bars.Children.Count - 1;
        }

        ((Grid)_bars.Parent!).ColumnDefinitions[GetColumn(_bars)].Width = new GridLength(_bars.Children.Count > 0 ? 1.8 : 0, GridUnitType.Star);
    }

    private bool CloseTopForm()
    {
        if (_forms.Children.LastOrDefault()?.Tag is not string id)
        {
            return false;
        }

        _vm.CloseForm(id);
        return true;
    }

    private void ShowForm(string id, string title, FormView view, bool asked)
    {
        CloseForm(id);
        var name = new TextBlock { Text = title, Classes = { "caps-heading" }, Margin = new Thickness(9, 0, 6, 0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var close = HudTheme.FlatButton("×", () => _vm.CloseForm(id), "hud-fold");
        ToolTip.SetTip(close, "Close without sending (Esc)");
        SetColumn(close, 1);
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Height = 26, Background = HudTheme.Header, Cursor = new Cursor(StandardCursorType.SizeAll), Children = { name, close } };
        var body = new Border { Padding = new Thickness(10, 8, 10, 10), Child = view };
        SetRow(body, 1);
        var form = new Border
        {
            Tag = id,
            Classes = { "iron-frame" },
            MinWidth = 200,
            Child = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { bar, body } }
        };
        form.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                _vm.CloseForm(id);
            }
        };
        MakeMovable(form, bar);
        var others = _forms.Children.Count;
        _forms.Children.Add(form);
        form.MaxWidth = _forms.Bounds.Width;
        form.MaxHeight = _forms.Bounds.Height;
        form.Measure(_forms.Bounds.Size);
        Canvas.SetLeft(form, ((_forms.Bounds.Width - form.DesiredSize.Width) / 2) + (others * Cascade));
        Canvas.SetTop(form, ((_forms.Bounds.Height - form.DesiredSize.Height) / 3) + (others * Cascade));
        Fit(form);

        // One you did not ask for must not catch what you are typing.
        if (asked && string.IsNullOrEmpty(CommandBox.Text))
        {
            form.UpdateLayout();
            view.FocusField();
        }
    }

    private void CloseForm(string id)
    {
        if (_forms.Children.OfType<Border>().FirstOrDefault(form => id.Equals(form.Tag as string, StringComparison.OrdinalIgnoreCase)) is not { } open)
        {
            return;
        }

        var hadKeys = open.IsKeyboardFocusWithin;
        ((Border)((Grid)open.Child!).Children[1]).Child = null;
        _forms.Children.Remove(open);
        if (hadKeys)
        {
            CommandBox.Focus();
        }
    }

    private void MakeMovable(Border form, Control bar)
    {
        Point? held = null;
        form.AddHandler(PointerPressedEvent, (_, _) =>
        {
            if (_forms.Children[^1] != form)
            {
                _forms.Children.Move(_forms.Children.IndexOf(form), _forms.Children.Count - 1);
            }
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        bar.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(bar).Properties.IsLeftButtonPressed)
            {
                held = e.GetPosition(form);
                e.Pointer.Capture(bar);
            }
        };
        bar.PointerMoved += (_, e) =>
        {
            if (held is { } grab)
            {
                var at = e.GetPosition(_forms) - grab;
                Canvas.SetLeft(form, at.X);
                Canvas.SetTop(form, at.Y);
                Fit(form);
            }
        };
        bar.PointerReleased += (_, _) => held = null;
        bar.PointerCaptureLost += (_, _) => held = null;
    }

    private void Fit(Border form)
    {
        form.MaxWidth = _forms.Bounds.Width;
        form.MaxHeight = _forms.Bounds.Height;
        var size = form.DesiredSize;
        Canvas.SetLeft(form, Math.Clamp(Canvas.GetLeft(form), 0, Math.Max(0, _forms.Bounds.Width - size.Width)));
        Canvas.SetTop(form, Math.Clamp(Canvas.GetTop(form), 0, Math.Max(0, _forms.Bounds.Height - size.Height)));
    }
}
