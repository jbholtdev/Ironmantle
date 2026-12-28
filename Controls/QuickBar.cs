using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Ironmantle.Models;

namespace Ironmantle.Controls;

/// <summary>
/// One line of text and links in the title bar, for what scripts send to the official client's quick bar. foreach shows
/// there how far along it is.
/// </summary>
public sealed class QuickBar : Border
{
    private readonly List<Part> _parts = [];
    private readonly DockPanel _row = new();
    private readonly Button _close;
    private string _shape = string.Empty;

    public QuickBar(string title)
    {
        Child = _row;
        ClipToBounds = true;
        BorderBrush = HudTheme.BrassDark;
        BorderThickness = new Thickness(1, 0);
        Margin = new Thickness(0, 2);
        _close = HudTheme.FlatButton("×", () => CloseWanted?.Invoke(), "hud-fold");
        ToolTip.SetTip(_close, "Hide this. The script goes on.");
        Avalonia.Automation.AutomationProperties.SetName(_close, $"Hide {title}");
        DockPanel.SetDock(_close, Avalonia.Controls.Dock.Right);
    }

    private enum Kind
    {
        Text,
        Link,
        Divider
    }

    private sealed class Part(string id, Kind kind)
    {
        public string Id { get; } = id;

        public Kind Kind { get; } = kind;

        public string Text { get; init; } = string.Empty;

        public string Command { get; init; } = string.Empty;

        public string Echo { get; init; } = string.Empty;

        public Control? Control { get; set; }
    }

    /// <summary>A command to send, and what to show in the story for it, if anything.</summary>
    public event Action<string, string>? Send;

    public event Action? CloseWanted;

    /// <summary>What it says, for tests and screen readers.</summary>
    public string Text => string.Join(" ", _parts.Where(part => part.Text.Length > 0).Select(part => part.Text));

    public void Update(IEnumerable<LichTag> tags, bool clear)
    {
        var old = _parts.ToList();
        if (clear)
        {
            _parts.Clear();
        }

        foreach (var part in tags.SelectMany(Read))
        {
            var at = part.Id.Length > 0 ? _parts.FindIndex(other => other.Id.Equals(part.Id, StringComparison.OrdinalIgnoreCase)) : -1;
            if (at >= 0)
            {
                _parts[at] = part;
            }
            else
            {
                _parts.Add(part);
            }
        }

        // Only the words change most of the time. The same controls stay, so a click is not lost to an update.
        var shape = string.Concat(_parts.Select(part => (int)part.Kind));
        if (shape == _shape && old.Count == _parts.Count)
        {
            for (var i = 0; i < _parts.Count; i++)
            {
                _parts[i].Control ??= old[i].Control;
                Fill(_parts[i]);
            }

            return;
        }

        _shape = shape;
        Build();
    }

    private static IEnumerable<Part> Read(LichTag tag)
    {
        string Attr(string key) => WebUtility.HtmlDecode(tag.Attrs.GetValueOrDefault(key, string.Empty));
        var value = Attr("value");
        switch (tag.Name)
        {
            case "link" or "cmdButton" when Attr("cmd").Length > 0:
                return [new Part(Attr("id"), Kind.Link) { Text = value, Command = Attr("cmd"), Echo = Attr("echo") }];

            // foreach puts words in a separator.
            case "sep" when value.Length == 0:
                return [new Part(Attr("id"), Kind.Divider)];

            case "label" or "sep" or "link" or "menuLink" or "cmdButton":
                return [new Part(Attr("id"), Kind.Text) { Text = value }];

            case "progressBar":
                return [new Part(Attr("id"), Kind.Text) { Text = Attr("text") is { Length: > 0 } text ? text : $"{value}%" }];

            default:
                return tag.Children.SelectMany(Read);
        }
    }

    private void Build()
    {
        _row.Children.Clear();
        _row.Children.Add(_close);

        // The last words get the room that is left, and are cut short when it is too little.
        var words = _parts.LastOrDefault() is { Kind: Kind.Text } last ? last : null;
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(line, Avalonia.Controls.Dock.Left);
        _row.Children.Add(line);
        for (var i = 0; i < _parts.Count; i++)
        {
            var part = _parts[i];
            part.Control = Make(part);
            Fill(part);
            if (part == words)
            {
                _row.Children.Add(part.Control);
            }
            else if (part.Kind != Kind.Divider || Divides(i))
            {
                line.Children.Add(part.Control);
            }
        }

        if (words is null)
        {
            _row.Children.Add(new Panel());
        }
    }

    // Buttons have a frame of their own.
    private bool Divides(int i) => i > 0 && i < _parts.Count - 1 && _parts[i - 1].Kind == Kind.Text && _parts[i + 1].Kind == Kind.Text;

    private Control Make(Part part)
    {
        switch (part.Kind)
        {
            case Kind.Link:
                Button button = null!;
                button = HudTheme.FlatButton(part.Text, () =>
                {
                    if (button.Tag is Part now)
                    {
                        Send?.Invoke(now.Command, now.Echo);
                    }
                }, "hud-choice");
                button.Padding = new Thickness(6, 0);
                button.Margin = new Thickness(2, 0);
                return button;

            case Kind.Divider:
                return new Rectangle { Width = 1, Height = 14, Fill = HudTheme.BrassDark, Margin = new Thickness(5, 0) };

            default:
                return new TextBlock
                {
                    FontSize = 14,
                    Foreground = HudTheme.Ink,
                    Margin = new Thickness(3, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
        }
    }

    private static void Fill(Part part)
    {
        if (part.Control is Button button)
        {
            button.Content = part.Text;
            button.Tag = part;
        }
        else if (part.Control is TextBlock text)
        {
            text.Text = part.Text;
            ToolTip.SetTip(text, part.Text.Length > 30 ? part.Text : null);
        }
    }
}
