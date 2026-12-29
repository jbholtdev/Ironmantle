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

    private static readonly IBrush Running = HudTheme.Solid("#43C878");

    private readonly MainWindowViewModel _vm;
    private readonly HotBar _bar;

    // The frame inside each Script Control button, and its script.
    private readonly List<(Border Frame, string Script)> _scripts = [];

    public ActionPad(MainWindowViewModel vm, HotBar bar)
    {
        _vm = vm;
        _bar = bar;
        Margin = new Thickness(2, 2, 1, 1);
        Build();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_scripts.Count > 0)
        {
            _vm.RunningScriptsChanged += ShowRunning;
            _vm.WatchRunningScripts(true);
            ShowRunning();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_scripts.Count > 0)
        {
            _vm.WatchRunningScripts(false);
            _vm.RunningScriptsChanged -= ShowRunning;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void ShowRunning()
    {
        foreach (var (frame, script) in _scripts)
        {
            frame.BorderBrush = _vm.IsScriptRunning(script) ? Running : HudTheme.Clear;
        }
    }

    private void Build()
    {
        _scripts.Clear();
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
                _ = _vm.PressAsync(slot);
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
            Text = empty ? "+" : slot.Label,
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
        var face = new DockPanel { Children = { key, name } };
        if (slot.IsScript && !empty)
        {
            var frame = new Border { Child = face, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(2), Margin = new Thickness(2), Padding = new Thickness(2, 0) };
            button.Padding = default;
            button.Content = frame;
            _scripts.Add((frame, slot.Command));
            ToolTip.SetTip(button, $"{(slot.Name.Length > 0 ? $"{slot.Name}\n" : string.Empty)}{slot.Command}\nStarts the script, or stops it if it is running{(slot.HasKey ? $"\n{slot.KeyText}" : string.Empty)}\nRight-click to edit");
            return;
        }

        button.Content = face;
        ToolTip.SetTip(button, empty ? "Add a button. Right-click for the bar's options." : $"{slot.Name}\n{slot.Command}{(slot.HasKey ? $"\n{slot.KeyText}" : string.Empty)}\nRight-click to edit".TrimStart('\n'));
    }

    private void Edit(Button button, HotButton slot) => EditForm(slot).ShowAt(button);

    internal Flyout EditForm(HotButton slot)
    {
        var name = new TextBox { Text = slot.Name, Watermark = "Search", MaxLength = 40 };
        var command = new TextBox { Text = slot.Command, Watermark = ";searchlichscript", MaxLength = 400 };
        var (scriptName, scriptParameters) = slot.IsScript ? MainWindowViewModel.SplitScript(slot.Command) : (string.Empty, string.Empty);
        var script = new TextBox { Text = scriptName, Watermark = "bigshot", MaxLength = 400 };
        var parameters = new TextBox { Text = scriptParameters, Watermark = "None", MaxLength = 400 };
        var isScript = slot.IsScript;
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

        var sends = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = "Sent command", Classes = { "field-label" } }, command,
                new TextBlock { Text = @"For several commands, put \r between them: stand\rhide", FontSize = 13, Foreground = HudTheme.Muted, TextWrapping = TextWrapping.Wrap }
            }
        };
        var toggles = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = "Script name", Classes = { "field-label" } }, script,
                new TextBlock { Text = "Parameters", Classes = { "field-label" } }, parameters,
                new TextBlock { Text = "Starts the script, or stops it if it is running. A green border shows that it is.", FontSize = 13, Foreground = HudTheme.Muted, TextWrapping = TextWrapping.Wrap }
            }
        };
        Button asCommand = null!, asScript = null!;
        void Show(bool scripted)
        {
            isScript = scripted;
            (sends.IsVisible, toggles.IsVisible) = (!scripted, scripted);
            name.Watermark = scripted ? "Same as the script" : "Search";
            asCommand.Classes.Set("on", !scripted);
            asScript.Classes.Set("on", scripted);
        }

        asCommand = HudTheme.FlatButton("Command", () => Show(false), "hud-choice");
        asScript = HudTheme.FlatButton("Script Control", () =>
        {
            Show(true);
            script.Focus();
        }, "hud-choice");
        Show(isScript);

        var form = new StackPanel { Width = 290, Spacing = 4 };
        form.Children.AddRange(
        [
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 0, 6), Children = { asCommand, asScript } },
            new TextBlock { Text = "Name", Classes = { "field-label" } }, name,
            new Border { Height = 2 },
            sends, toggles,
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

        // Parameters alone are no script, and the first of them must not be taken for one.
        string WholeScript() => MainWindowViewModel.ScriptNamed(script.Text ?? string.Empty) is { Length: > 0 } named ? $"{named} {parameters.Text?.Trim()}".Trim() : string.Empty;

        void Commit(bool clearing)
        {
            slot.IsScript = isScript && !clearing;
            slot.Name = clearing ? string.Empty : (name.Text ?? string.Empty).Trim();
            slot.Command = clearing ? string.Empty : isScript ? WholeScript() : (command.Text ?? string.Empty).Trim();
            flyout.Hide();
            _vm.SetButtonKey(slot, slot.Command.Length == 0 ? Key.None : key, modifiers);
        }

        save.Click += (_, _) => Commit(clearing: false);
        clear.Click += (_, _) => Commit(clearing: true);
        form.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && (e.Source == name || e.Source == command || e.Source == script || e.Source == parameters))
            {
                Commit(clearing: false);
                e.Handled = true;
            }
        };
        flyout.Opened += (_, _) => (isScript ? script : string.IsNullOrEmpty(slot.Name) ? name : command).Focus();
        return flyout;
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
