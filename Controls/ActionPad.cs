using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Ironmantle.Models;

namespace Ironmantle.Controls;

/// <summary>Ten buttons you name and point at any command. Click sends; right-click edits.</summary>
public sealed class ActionPad : Panel
{
    private const double RowHeight = 28;

    private readonly HudSettings _settings;
    private readonly Action<string> _send;
    private readonly Action _save;

    public ActionPad(HudSettings settings, Action<string> send, Action save)
    {
        _settings = settings;
        _send = send;
        _save = save;
        Margin = new Thickness(2, 2, 1, 1);
        foreach (var slot in settings.Buttons)
        {
            Children.Add(Build(slot));
        }
    }

    private static int Columns(double width) => Math.Max(2, (int)(width / 118));

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsFinite(available.Width) ? available.Width : 240;
        var columns = Columns(width);
        foreach (var child in Children)
        {
            child.Measure(new Size(width / columns, RowHeight));
        }

        return new Size(width, (Children.Count + columns - 1) / columns * RowHeight);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var columns = Columns(final.Width);
        var step = final.Width / columns;
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Arrange(new Rect(i % columns * step, i / columns * RowHeight, step - 1, RowHeight - 1));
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

    private static void Label(Button button, HotButton slot)
    {
        var empty = string.IsNullOrWhiteSpace(slot.Command);
        button.Classes.Set("empty", empty);
        button.Content = new TextBlock
        {
            Text = empty ? "+" : string.IsNullOrWhiteSpace(slot.Name) ? slot.Command : slot.Name,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        ToolTip.SetTip(button, empty ? "Add a button" : $"{slot.Command}\nRight-click to edit");
    }

    private void Edit(Button button, HotButton slot)
    {
        var name = new TextBox { Text = slot.Name, Watermark = "Search", MaxLength = 40 };
        var command = new TextBox { Text = slot.Command, Watermark = ";searchlichscript", MaxLength = 400 };
        var save = new Button { Content = "Save", Classes = { "iron-primary" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        var clear = new Button { Content = "Clear", Classes = { "iron" } };
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        Grid.SetColumn(clear, 1);
        actions.Children.AddRange([save, clear]);

        var form = new StackPanel { Width = 270, Spacing = 4 };
        form.Children.AddRange(
        [
            new TextBlock { Text = "Name", Classes = { "field-label" } }, name,
            new TextBlock { Text = "Sent command", Classes = { "field-label" }, Margin = new Thickness(0, 6, 0, 0) }, command,
            actions
        ]);

        var flyout = new Flyout { Content = form, Placement = PlacementMode.Top };
        flyout.FlyoutPresenterClasses.Add("iron");

        void Commit(string newName, string newCommand)
        {
            slot.Name = newName.Trim();
            slot.Command = newCommand.Trim();
            Label(button, slot);
            _save();
            flyout.Hide();
        }

        save.Click += (_, _) => Commit(name.Text ?? string.Empty, command.Text ?? string.Empty);
        clear.Click += (_, _) => Commit(string.Empty, string.Empty);
        form.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && e.Source is TextBox)
            {
                Commit(name.Text ?? string.Empty, command.Text ?? string.Empty);
                e.Handled = true;
            }
        };
        flyout.Opened += (_, _) => (string.IsNullOrEmpty(slot.Name) ? name : command).Focus();
        flyout.ShowAt(button);
    }
}
