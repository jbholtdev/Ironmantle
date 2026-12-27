using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Ironmantle.Models;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>
/// A bar of buttons you name and point at any command, each with a key of its own if you like. Rows of
/// wide buttons, or squares from left to right. Click sends; right-click edits.
/// </summary>
public sealed class ActionPad : Panel
{
    private const double RowHeight = 28;

    private readonly MainWindowViewModel _vm;
    private readonly Action<string> _send;
    private readonly HotBar _bar;

    public ActionPad(MainWindowViewModel vm, HotBar bar, Action<string> send)
    {
        _vm = vm;
        _bar = bar;
        _send = send;
        Margin = new Thickness(2, 2, 1, 1);
        Build();
    }

    private void Build()
    {
        Children.Clear();
        Children.AddRange(_bar.Shown.Select(Build));
        InvalidateMeasure();
    }

    private double Side => _bar.Side + 2;

    private int Columns(double width) => _bar.Squares ? Math.Max(1, (int)(width / Side)) : Math.Max(2, (int)(width / 118));

    /// <summary>Squares keep their size. Rows share the whole width.</summary>
    private Size Cell(double width) => _bar.Squares ? new Size(Side, Side) : new Size(width / Columns(width), RowHeight);

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsFinite(available.Width) ? available.Width : _bar.Squares ? Children.Count * Side : 240;
        var cell = Cell(width);
        foreach (var child in Children)
        {
            child.Measure(cell);
        }

        var columns = Columns(width);
        return new Size(width, (Children.Count + columns - 1) / columns * cell.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var columns = Columns(final.Width);
        var cell = Cell(final.Width);
        var gap = _bar.Squares ? 2 : 1;
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Arrange(new Rect(i % columns * cell.Width, i / columns * cell.Height, cell.Width - gap, cell.Height - gap));
        }

        return final;
    }

    private Button Build(HotButton slot)
    {
        var button = new Button
        {
            Focusable = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        button.Classes.Add("hud-action");
        button.Classes.Set("square", _bar.Squares);
        Label(button, slot);
        button.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(slot.Command))
            {
                Edit(button, slot);
            }
            else
            {
                _send(slot.Command);
            }
        };
        button.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(button).Properties.IsRightButtonPressed)
            {
                Edit(button, slot);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        return button;
    }

    private void Label(Button button, HotButton slot)
    {
        var empty = string.IsNullOrWhiteSpace(slot.Command);
        button.Classes.Set("empty", empty);
        var name = new TextBlock
        {
            Text = empty ? "+" : string.IsNullOrWhiteSpace(slot.Name) ? slot.Command : slot.Name,
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var key = new TextBlock
        {
            Text = _bar.ShowKeys && !empty ? slot.ShortKey : string.Empty,
            FontSize = 11,
            Foreground = HudTheme.Brass,
            IsVisible = _bar.ShowKeys && !empty && slot.HasKey
        };
        if (_bar.Squares)
        {
            name.TextWrapping = TextWrapping.Wrap;
            name.TextAlignment = TextAlignment.Center;
            name.FontSize = 12;
            name.LineHeight = 13;
            name.MaxLines = Math.Max(1, (int)((_bar.Side - (key.IsVisible ? 16 : 4)) / 13));
            key.HorizontalAlignment = HorizontalAlignment.Right;
            DockPanel.SetDock(key, Avalonia.Controls.Dock.Top);
        }
        else
        {
            key.VerticalAlignment = VerticalAlignment.Center;
            key.Margin = new Thickness(4, 0, 2, 0);
            DockPanel.SetDock(key, Avalonia.Controls.Dock.Right);
        }

        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.VerticalContentAlignment = VerticalAlignment.Stretch;
        button.Content = new DockPanel { Children = { key, name } };
        ToolTip.SetTip(button, empty ? "Add a button. Right-click for the bar's options." : $"{slot.Name}\n{slot.Command}{(slot.HasKey ? $"\n{slot.KeyText}" : string.Empty)}\nRight-click to edit".TrimStart('\n'));
    }

    private void Edit(Button button, HotButton slot)
    {
        var name = new TextBox { Text = slot.Name, Watermark = "Search", MaxLength = 40 };
        var command = new TextBox { Text = slot.Command, Watermark = ";searchlichscript", MaxLength = 400 };
        var (key, modifiers) = (slot.Key, slot.Modifiers);
        var press = new TextBox { Text = slot.KeyText, Watermark = "Click here and press a key", IsReadOnly = true };
        var note = new TextBlock { FontSize = 13, Foreground = HudTheme.Muted, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var none = new Button { Content = "None", Classes = { "iron" } };
        var keyRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { press, none } };
        Grid.SetColumn(none, 1);
        var save = new Button { Content = "Save", Classes = { "iron-primary" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        var clear = new Button { Content = "Clear", Classes = { "iron" } };
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        Grid.SetColumn(clear, 1);
        actions.Children.AddRange([save, clear]);

        var form = new StackPanel { Width = 290, Spacing = 4 };
        form.Children.AddRange(
        [
            new TextBlock { Text = "Name", Classes = { "field-label" } }, name,
            new TextBlock { Text = "Sent command", Classes = { "field-label" }, Margin = new Thickness(0, 6, 0, 0) }, command,
            new TextBlock { Text = @"For several commands, put \r between them: stand\rhide", FontSize = 13, Foreground = HudTheme.Muted, TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = "Key", Classes = { "field-label" }, Margin = new Thickness(0, 6, 0, 0) }, keyRow, note,
            actions,
            new Border { Height = 1, Background = HudTheme.BrassDark, Margin = new Thickness(0, 10, 0, 4) }
        ]);

        var flyout = new Flyout { Content = form, Placement = PlacementMode.Top };
        flyout.FlyoutPresenterClasses.Add("iron");
        AddOptions(form, flyout);

        void SetKey(Key newKey, KeyModifiers newModifiers)
        {
            (key, modifiers) = (newKey, newModifiers);
            press.Text = newKey == Key.None ? string.Empty : HotkeyFormatter.Format(newKey, newModifiers);
            Say(newKey == Key.None ? null : _vm.KeyUse(newKey, newModifiers, slot));
        }

        void Say(string? text)
        {
            note.Text = text;
            note.IsVisible = text is not null;
        }

        press.AddHandler(KeyDownEvent, (_, e) =>
        {
            var pressed = HotkeyFormatter.KeyOf(e);
            if (pressed is Key.Tab or Key.Escape || HotkeyFormatter.IsModifierOnly(pressed))
            {
                return;
            }

            e.Handled = true;
            if (HotkeyFormatter.IsTyping(pressed, e.KeyModifiers))
            {
                Say($"{HotkeyFormatter.Format(pressed, e.KeyModifiers)} is for typing. Hold Ctrl or Alt with it, or pick another key such as F5.");
                return;
            }

            SetKey(pressed, HotkeyFormatter.Normalize(e.KeyModifiers));
        }, RoutingStrategies.Tunnel);
        none.Click += (_, _) => SetKey(Key.None, KeyModifiers.None);

        void Commit(string newName, string newCommand)
        {
            slot.Name = newName.Trim();
            slot.Command = newCommand.Trim();
            flyout.Hide();
            _vm.SetButtonKey(slot, slot.Command.Length == 0 ? Key.None : key, modifiers);
        }

        save.Click += (_, _) => Commit(name.Text ?? string.Empty, command.Text ?? string.Empty);
        clear.Click += (_, _) => Commit(string.Empty, string.Empty);
        form.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && (e.Source == name || e.Source == command))
            {
                Commit(name.Text ?? string.Empty, command.Text ?? string.Empty);
                e.Handled = true;
            }
        };
        flyout.Opened += (_, _) => (string.IsNullOrEmpty(slot.Name) ? name : command).Focus();
        flyout.ShowAt(button);
    }

    /// <summary>How the whole bar looks. A change shows at once.</summary>
    private void AddOptions(StackPanel form, Flyout flyout)
    {
        form.Children.Add(new TextBlock { Text = "This bar", Classes = { "field-label" } });
        form.Children.Add(Choices("Layout", [("Rows", false), ("Squares", true)], _bar.Squares, value => _bar.Squares = value));
        form.Children.Add(Choices("Buttons", HotBar.Counts.Select(count => (count.ToString(), count)), _bar.Count, value => _bar.Count = value));
        form.Children.Add(Choices("Square size", [("Small", 44), ("Medium", 56), ("Large", 68)], _bar.Side, value => _bar.Side = value));
        form.Children.Add(Choices("Show keys", [("Yes", true), ("No", false)], _bar.ShowKeys, value => _bar.ShowKeys = value));

        Control Choices<T>(string title, IEnumerable<(string Text, T Value)> choices, T now, Action<T> pick)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { new TextBlock { Text = title, Width = 84, VerticalAlignment = VerticalAlignment.Center } } };
            foreach (var (text, value) in choices)
            {
                var choice = HudTheme.FlatButton(text, () =>
                {
                    pick(value);
                    flyout.Hide();
                    _vm.ButtonsWereChanged();
                }, "hud-choice");
                choice.Classes.Set("on", EqualityComparer<T>.Default.Equals(value, now));
                row.Children.Add(choice);
            }

            return row;
        }
    }
}
