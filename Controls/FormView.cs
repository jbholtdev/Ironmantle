using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ironmantle.Models;

namespace Ironmantle.Controls;

/// <summary>
/// The contents of a dialog the game or a script sent: text, fields and buttons. A button's command names
/// fields as %id%, which are filled in when it is pressed.
/// </summary>
public sealed partial class FormView : UserControl
{
    private readonly FormPanel _panel = new();
    private readonly List<FormItem> _items = [];
    private readonly Dictionary<string, string> _texts = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, FormItem> _cleared = new(StringComparer.OrdinalIgnoreCase);
    private bool _refreshing;

    public FormView()
    {
        Content = new ScrollViewer
        {
            Content = _panel,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
    }

    /// <summary>A command to send, and what to show in the story for it, if anything.</summary>
    public event Action<string, string>? Send;

    /// <summary>A close button was pressed; its command has been sent by then.</summary>
    public event Action? CloseWanted;

    public bool IsEmpty => _items.Count == 0;

    /// <summary>Whether there is something to fill in or press, rather than only something to read.</summary>
    public bool IsForm => _items.Any(item => item.Read is not null || item.Tag is "cmdButton" or "closeButton");

    /// <summary>The size the sender asked for; the form grows if its contents need more.</summary>
    public void Ask(double width, double height)
    {
        _panel.AskedWidth = width;
        _panel.AskedHeight = height;
        _panel.InvalidateMeasure();
    }

    /// <summary>Takes in new or changed parts. What you have typed stays unless the sender changes that field.</summary>
    public void Update(IEnumerable<LichTag> tags, bool clear)
    {
        if (clear)
        {
            // Forms are often cleared and sent again whole; a field that comes back is the same field.
            _cleared = _items.ToDictionary(item => item.Id, StringComparer.OrdinalIgnoreCase);
            _items.Clear();
        }

        _refreshing = true;
        foreach (var tag in tags)
        {
            Take(tag);
        }

        _refreshing = false;
        _panel.Show(_items);
    }

    public bool HasText(string id) => _items.Any(item => item.Tag == "streamBox" && item.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Text for a read-only box, which the game sends after the form; null empties it.</summary>
    public void AddText(string id, string? text)
    {
        _texts[id] = text is null ? string.Empty : (_texts.GetValueOrDefault(id, string.Empty) + "\n" + text).Trim('\n');
        foreach (var item in _items.Where(item => item.Tag == "streamBox" && item.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
        {
            ((TextBlock)((ScrollViewer)((Border)item.Control).Child!).Content!).Text = _texts[id];
        }
    }

    /// <summary>Puts the keyboard in the field the form asks for, or its first one.</summary>
    public void FocusField()
    {
        var fields = _items.Where(item => item.Field is not null).ToList();
        (fields.Find(item => item.Attrs.ContainsKey("focus")) ?? fields.FirstOrDefault())?.Field!.Focus();
    }

    private void Take(LichTag tag)
    {
        if (tag.Name is not ("label" or "link" or "menuLink" or "cmdButton" or "closeButton" or "editBox" or "upDownEditBox" or
            "radio" or "checkBox" or "dropDownBox" or "progressBar" or "skin" or "image" or "streamBox"))
        {
            foreach (var child in tag.Children)
            {
                Take(child);
            }

            return;
        }

        var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in tag.Attrs)
        {
            attrs[key] = WebUtility.HtmlDecode(value);
        }

        if (!attrs.ContainsKey("value") && Inside(tag) is { Length: > 0 } text)
        {
            attrs["value"] = text;
        }

        string Attr(string key) => attrs.GetValueOrDefault(key, string.Empty);
        var id = Attr("id") is { Length: > 0 } named ? named : $"{tag.Name}|{Attr("name")}|{Attr("value")}|{Attr("top")}|{Attr("left")}";
        var at = _items.FindIndex(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        var old = at >= 0 ? _items[at] : _cleared.GetValueOrDefault(id);
        FormItem made;
        if (old?.Tag == tag.Name && Same(old.Attrs, attrs))
        {
            made = old;
        }
        else if (old?.Tag == tag.Name && old.Refresh is not null)
        {
            var before = old.Attrs;
            old.Attrs = attrs;
            old.Refresh(before);
            made = old;
        }
        else
        {
            made = Make(tag.Name, id, attrs);
        }

        if (at >= 0)
        {
            _items[at] = made;
        }
        else
        {
            _items.Add(made);
        }
    }

    private static string Inside(LichTag tag) =>
        tag.Name == ":text" ? WebUtility.HtmlDecode(tag.Text) : string.Concat(tag.Children.Select(Inside));

    private static bool Same(Dictionary<string, string> one, Dictionary<string, string> two) =>
        one.Count == two.Count && one.All(pair => two.TryGetValue(pair.Key, out var value) && value == pair.Value);

    private FormItem Make(string tag, string id, Dictionary<string, string> attrs)
    {
        var item = new FormItem(tag, id) { Attrs = attrs };
        var value = item.Attr("value");
        switch (tag)
        {
            case "cmdButton" or "closeButton":
                var button = new Button { Content = value, Classes = { "form-button" } };
                button.Click += (_, _) => Press(item);
                item.Control = button;
                break;

            case "link":
                var link = new Button { Content = value, Classes = { "toolbar-chip" }, FontSize = 14, HorizontalContentAlignment = HorizontalAlignment.Left };
                link.Click += (_, _) => Run(item);
                item.Control = link;
                break;

            case "editBox":
                item.Control = item.Field = Edit(item);
                item.Read = () => LineRegex().Replace(item.Field!.Text ?? string.Empty, " ").Trim();
                item.Refresh = before => Refill(item, before);
                break;

            case "upDownEditBox":
                MakeNumber(item);
                break;

            case "checkBox":
                var check = new CheckBox { Content = item.Attr("text"), IsChecked = attrs.ContainsKey("checked"), Classes = { "form-choice" } };
                item.Control = check;
                item.Read = () => item.Attr(check.IsChecked == true ? "checked_value" : "unchecked_value");
                item.Refresh = before =>
                {
                    check.Content = item.Attr("text");
                    if (before.ContainsKey("checked") != item.Attrs.ContainsKey("checked"))
                    {
                        check.IsChecked = item.Attrs.ContainsKey("checked");
                    }
                };
                break;

            case "radio":
                MakeRadio(item);
                break;

            case "dropDownBox":
                MakeChoice(item);
                break;

            case "progressBar":
                item.Control = MakeBar(item);
                break;

            case "skin":
                // A picture from the official client's own art, which we do not have.
                item.Control = new Border { BorderBrush = HudTheme.BrassDark, BorderThickness = new Thickness(1), ZIndex = -1, IsHitTestVisible = false };
                break;

            case "image":
                item.Control = MakeBadge(item);
                break;

            case "streamBox":
                item.Control = new Border
                {
                    Background = HudTheme.Trough,
                    BorderBrush = HudTheme.BrassDark,
                    BorderThickness = new Thickness(1),
                    Child = new ScrollViewer
                    {
                        Content = new TextBlock { Text = _texts.GetValueOrDefault(id, value), TextWrapping = TextWrapping.Wrap, Foreground = HudTheme.Ink, FontSize = 13, Margin = new Thickness(6, 3) }
                    }
                };
                break;

            default:
                item.Control = new TextBlock
                {
                    Text = value,
                    Foreground = HudTheme.Ink,
                    FontSize = 14,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    TextAlignment = item.Attr("align") is "n" or "s" or "c" or "center" ? TextAlignment.Center : TextAlignment.Left
                };
                break;
        }

        if (item.Attr("tooltip") is { Length: > 0 } tip)
        {
            ToolTip.SetTip(item.Control, tip);
        }

        return item;
    }

    private static TextBox Edit(FormItem item)
    {
        var box = new TextBox
        {
            Text = item.Attr("value"),
            MaxLength = item.Number("maxChars") is > 0 and var most ? (int)most : 0,
            Classes = { "form-field" }
        };
        if (item.IsTall)
        {
            box.TextWrapping = TextWrapping.Wrap;
            box.VerticalContentAlignment = VerticalAlignment.Top;
        }

        box.GotFocus += (_, e) =>
        {
            if (e.NavigationMethod != NavigationMethod.Pointer)
            {
                box.SelectAll();
            }
        };
        return box;
    }

    private static void Refill(FormItem item, Dictionary<string, string> before)
    {
        if (before.GetValueOrDefault("value", string.Empty) != item.Attr("value"))
        {
            item.Field!.Text = item.Attr("value");
        }
    }

    private void MakeNumber(FormItem item)
    {
        var box = item.Field = Edit(item);
        box.AddHandler(TextInputEvent, (_, e) => e.Handled = e.Text?.All(letter => char.IsAsciiDigit(letter) || letter == '-') != true, RoutingStrategies.Tunnel);
        long Now() => long.TryParse(DigitRegex().Replace(box.Text ?? string.Empty, string.Empty), out var now) ? now : 0;
        void Step(int by)
        {
            // Some come with no real limit filled in (0 to 0).
            var least = (long)(item.Number("min") ?? 0);
            var most = item.Number("max") is { } max && max > least ? (long)max : long.MaxValue;
            box.Text = Math.Clamp(Now() + by, least, most).ToString(CultureInfo.InvariantCulture);
        }

        RepeatButton Arrow(string mark, int by)
        {
            var arrow = new RepeatButton { Content = mark, Focusable = false, Classes = { "form-step" } };
            arrow.Click += (_, _) => Step(by);
            return arrow;
        }

        var up = Arrow("▲", 1);
        var down = Arrow("▼", -1);
        Grid.SetColumn(up, 1);
        Grid.SetColumn(down, 1);
        Grid.SetRow(down, 1);
        Grid.SetRowSpan(box, 2);
        item.Control = new Grid { ColumnDefinitions = new ColumnDefinitions("*,18"), RowDefinitions = new RowDefinitions("*,*"), Children = { box, up, down } };
        item.Read = () => Now().ToString(CultureInfo.InvariantCulture);
        item.Refresh = before => Refill(item, before);
        item.Step = Step;

        // One with a command of its own sends it once you stop changing the number.
        var settled = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        settled.Tick += (_, _) =>
        {
            settled.Stop();
            Run(item);
        };
        box.TextChanged += (_, _) =>
        {
            settled.Stop();
            if (!_refreshing && box.IsKeyboardFocusWithin && item.Attr("cmd").Length > 0)
            {
                settled.Start();
            }
        };
        box.DetachedFromVisualTree += (_, _) => settled.Stop();
    }

    private void MakeRadio(FormItem item)
    {
        var radio = new RadioButton
        {
            Content = item.Attr("text"),
            IsChecked = item.Attr("value") == "1",
            GroupName = $"form{GetHashCode()}-{item.Attr("group")}",
            Classes = { "form-choice" }
        };
        radio.Click += (_, _) => Run(item);
        item.Control = radio;
        item.Read = () => radio.IsChecked == true ? "1" : "0";
        item.Refresh = before =>
        {
            radio.Content = item.Attr("text");
            if (before.GetValueOrDefault("value") != item.Attr("value"))
            {
                radio.IsChecked = item.Attr("value") == "1";
            }
        };
    }

    private void MakeChoice(FormItem item)
    {
        var box = new ComboBox { Classes = { "form-field" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        string[] values = [];
        void Fill()
        {
            var texts = item.Attr("content_text").Split(',');
            values = item.Attrs.TryGetValue("content_value", out var given) ? given.Split(',') : texts;
            box.ItemsSource = texts;

            // The sender names the choice by its text; a few by its value.
            var chosen = Array.IndexOf(texts, item.Attr("value"));
            box.SelectedIndex = chosen >= 0 ? chosen : Array.IndexOf(values, item.Attr("value"));
        }

        Fill();
        item.Control = box;
        item.Read = () => box.SelectedIndex >= 0 && box.SelectedIndex < values.Length ? values[box.SelectedIndex] : string.Empty;
        item.Refresh = before =>
        {
            if (new[] { "value", "content_text", "content_value" }.Any(key => before.GetValueOrDefault(key) != item.Attrs.GetValueOrDefault(key)))
            {
                Fill();
            }
        };
        box.SelectionChanged += (_, _) =>
        {
            if (!_refreshing)
            {
                Run(item);
            }
        };
    }

    private static Panel MakeBar(FormItem item)
    {
        var fill = item.Id.ToLowerInvariant() switch
        {
            "health" => "#C62828",
            "mana" => "#1E5BFF",
            "stamina" => "#C79026",
            "spirit" => "#7F8C99",
            _ => "#8D7440"
        };
        return new Panel
        {
            Children =
            {
                new ProgressBar { Maximum = 100, MinWidth = 0, Value = Math.Clamp(item.Number("value") ?? 0, 0, 100), Foreground = HudTheme.Solid(fill), VerticalAlignment = VerticalAlignment.Stretch },
                new TextBlock
                {
                    Text = item.Attr("text") is { Length: > 0 } text ? text : item.Attr("value"),
                    FontSize = 12,
                    Foreground = HudTheme.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        };
    }

    private Border MakeBadge(FormItem item)
    {
        var name = item.Attr("name") is { Length: > 0 } given ? given : item.Id;
        var digits = string.Concat(name.Where(char.IsDigit));
        var badge = new Border
        {
            Background = HudTheme.Solid("#E57D22"),
            CornerRadius = new CornerRadius(9),
            Child = new TextBlock
            {
                Text = digits.Length > 0 ? digits : name[..1].ToUpperInvariant(),
                Foreground = HudTheme.White,
                FontSize = 10,
                FontWeight = FontWeight.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        if (item.Attr("cmd").Length > 0)
        {
            badge.Cursor = HudTheme.Hand;
            badge.PointerPressed += (_, _) => Run(item);
        }

        return badge;
    }

    private void Press(FormItem button)
    {
        Run(button);
        if (button.Tag == "closeButton")
        {
            CloseWanted?.Invoke();
        }
    }

    private void Run(FormItem item)
    {
        if (item.Attr("cmd") is { Length: > 0 } command)
        {
            Send?.Invoke(Fill(command), Fill(item.Attr("echo")));
        }
    }

    // In one pass, so what you typed is never read as a field name.
    private string Fill(string command) => FieldRegex().Replace(command, place =>
        _items.Find(item => item.Read is not null && item.Id.Equals(place.Groups[1].Value, StringComparison.OrdinalIgnoreCase))?.Read!() ?? place.Value);

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || _items.Find(item => item.Field?.IsKeyboardFocusWithin == true) is not { } item)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            var buttons = _items.Where(other => other.Tag is "cmdButton" or "closeButton").ToList();
            var using_ = buttons.Where(button => button.Attr("cmd").Contains($"%{item.Id}%", StringComparison.OrdinalIgnoreCase)).ToList();
            if (buttons.Find(button => button.Id.Equals(item.Attr("enterButton"), StringComparison.OrdinalIgnoreCase)) is { } named)
            {
                Press(named);
            }
            else if (using_.Count == 1)
            {
                // Not named, but only one button uses what you typed.
                Press(using_[0]);
            }
        }
        else if (e.Key is Key.Up or Key.Down && item.Step is not null)
        {
            e.Handled = true;
            item.Step(e.Key == Key.Up ? 1 : -1);
        }
    }

    [GeneratedRegex(@"%([^%\s]+)%")]
    private static partial Regex FieldRegex();

    [GeneratedRegex(@"\s*[\r\n\t]+\s*")]
    private static partial Regex LineRegex();

    [GeneratedRegex("[^0-9-]")]
    private static partial Regex DigitRegex();
}

/// <summary>One part of a form.</summary>
public sealed class FormItem(string tag, string id)
{
    public string Tag { get; } = tag;

    public string Id { get; } = id;

    public Dictionary<string, string> Attrs { get; set; } = [];

    public Control Control { get; set; } = null!;

    /// <summary>The text box in it, if it has one.</summary>
    public TextBox? Field { get; set; }

    /// <summary>What %id% stands for, if this holds a value.</summary>
    public Func<string>? Read { get; set; }

    /// <summary>Takes over changed attributes, given the old ones. Without this the control is made anew.</summary>
    public Action<Dictionary<string, string>>? Refresh { get; set; }

    public Action<int>? Step { get; set; }

    /// <summary>A text box with room for more than one line.</summary>
    public bool IsTall => Tag == "editBox" && Number("height") >= 40;

    public string Attr(string key) => Attrs.GetValueOrDefault(key, string.Empty);

    public double? Number(string key) =>
        double.TryParse(Attr(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>A distance in pixels or as a percentage of the whole.</summary>
    public double? Length(string key, double whole) =>
        Attr(key).EndsWith('%') && double.TryParse(Attr(key).TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var part) ? whole * part / 100 : Number(key);
}

/// <summary>
/// Places a form's parts the way the official client does: at an offset from another part, from the edge or
/// middle that "align" names, or from the top left. It grows where our larger text needs more room.
/// </summary>
public sealed class FormPanel : Panel
{
    private const double Gap = 6;
    private const double FieldHeight = 26;
    private const double FlowWidth = 340;
    private const double WidestText = 420;

    private List<FormItem> _items = [];
    private Rect[] _places = [];

    public double AskedWidth { get; set; }

    public double AskedHeight { get; set; }

    public void Show(List<FormItem> items)
    {
        _items = [.. items];
        var wanted = _items.Select(item => item.Control).ToList();
        if (!Children.SequenceEqual(wanted))
        {
            // Only what changed is moved, so a field you are typing in keeps the keyboard.
            foreach (var gone in Children.Except(wanted).ToList())
            {
                Children.Remove(gone);
            }

            for (var i = 0; i < wanted.Count; i++)
            {
                if (i < Children.Count && Children[i] == wanted[i])
                {
                    continue;
                }

                if (Children.Contains(wanted[i]))
                {
                    Children.Move(Children.IndexOf(wanted[i]), i);
                }
                else
                {
                    Children.Insert(i, wanted[i]);
                }
            }
        }

        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size available) => Lay(double.IsFinite(available.Width) ? available.Width : 0);

    protected override Size ArrangeOverride(Size final)
    {
        var size = Lay(final.Width);
        for (var i = 0; i < _items.Count; i++)
        {
            _items[i].Control.Arrange(_places[i]);
        }

        return new Size(Math.Max(size.Width, final.Width), Math.Max(size.Height, final.Height));
    }

    private Size Lay(double least)
    {
        if (_items.Count == 0)
        {
            _places = [];
            return default;
        }

        var width = Math.Max(Math.Max(AskedWidth, least), 60);
        var height = Math.Max(AskedHeight, 1);
        for (var round = 0; round < 12; round++)
        {
            _places = Place(width, height);
            var (wider, taller) = Short(width, height);
            if (wider < 0.5 && taller < 0.5)
            {
                break;
            }

            width += wider;
            height += taller;
        }

        if (Tangled())
        {
            (width, height) = Stack(Math.Max(least, Math.Max(AskedWidth, 260)));
        }

        return new Size(width, height);
    }

    private static (int X, int Y)? Edge(string align) => align.ToLowerInvariant() switch
    {
        "nw" => (-1, -1),
        "n" => (0, -1),
        "ne" => (1, -1),
        "w" => (-1, 0),
        "c" or "center" => (0, 0),
        "e" => (1, 0),
        "sw" => (-1, 1),
        "s" => (0, 1),
        "se" => (1, 1),
        _ => null
    };

    private Size Measured(FormItem item, double width, double height, double row)
    {
        var wide = item.Length("width", width) is > 0 and var asked ? asked : 0;
        var tall = item.Length("height", height) is > 0 and var askedTall ? askedTall : 0;
        if (item.Control is TextBlock text)
        {
            // Text with a set width but no height may run on; otherwise it is one line.
            var limit = wide > 0 && tall == 0 ? wide : WidestText;
            text.TextWrapping = wide == 0 || tall is 0 or > 34 ? TextWrapping.Wrap : TextWrapping.NoWrap;
            text.Measure(new Size(wide > 0 && tall is 0 or > 34 && wide > 0 ? wide : limit, double.PositiveInfinity));

            // Our letters are a little wider than the official client's, so a label may run over by a third.
            var need = tall is > 0 and <= 34 ? Math.Min(text.DesiredSize.Width, wide * 1.35) : 0;
            return new Size(wide > 0 ? Math.Max(wide, need) : text.DesiredSize.Width, Math.Max(tall > 0 ? tall : row, text.DesiredSize.Height));
        }

        (double usualWide, double usualTall) = item.Tag switch
        {
            "editBox" or "dropDownBox" => (140, FieldHeight),
            "upDownEditBox" => (100, FieldHeight),
            "progressBar" => (150, 18),
            "streamBox" => (200, 60),
            "skin" => (96, 120),
            "image" => (18, 18),
            _ => (0, 0)
        };
        if (usualWide == 0)
        {
            item.Control.Measure(Size.Infinity);
            return new Size(Math.Max(wide, item.Control.DesiredSize.Width), Math.Max(tall, item.Control.DesiredSize.Height));
        }

        var leastTall = item.Tag is "editBox" or "dropDownBox" or "upDownEditBox" ? FieldHeight : item.Tag == "progressBar" ? 16 : 0;
        var size = new Size(wide > 0 ? wide : usualWide, Math.Max(tall > 0 ? tall : usualTall, leastTall));
        item.Control.Measure(size);
        return size;
    }

    private Rect[] Place(double width, double height)
    {
        // Labels beside fields hang off each other in one column and the fields in another, so rows must match.
        var row = _items.Any(item => item.Field is not null || item.Tag == "dropDownBox") ? FieldHeight : 0;
        var sizes = _items.Select(item => Measured(item, width, height, row)).ToArray();
        var places = new Rect[_items.Count];
        var state = new int[_items.Count];
        int Find(string id) => id.Length == 0 ? -1 : _items.FindIndex(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

        Rect Settle(int index)
        {
            // A ring of parts that each hang off the next stops here.
            if (state[index] != 0)
            {
                return places[index];
            }

            state[index] = 1;
            var item = _items[index];
            var size = sizes[index];
            var top = item.Length("top", height);
            var left = item.Length("left", width);
            var above = Find(item.Attr("anchor_top"));
            var before = Find(item.Attr("anchor_left"));
            var after = Find(item.Attr("anchor_right"));
            var edge = Edge(item.Attr("align"));
            var follows = above < 0 && before < 0 && after < 0 && edge is null && top is null && left is null && index > 0;
            var previous = follows || (index > 0 && above < 0 && before < 0 && edge is null && top is null) ? Settle(index - 1) : default;
            if (follows)
            {
                // No position at all: along the row, then on to the next.
                var next = previous.Right + Gap;
                places[index] = next + size.Width <= Math.Max(width, FlowWidth) ? new Rect(new Point(next, previous.Y), size) : new Rect(new Point(0, previous.Bottom + 4), size);
                return places[index];
            }

            var y = above >= 0 ? Settle(above).Bottom + (top ?? 0)
                : edge is { } side ? side.Y switch
                {
                    -1 => top ?? 0,
                    0 => ((height - size.Height) / 2) + (top ?? 0),
                    _ => height - size.Height - Math.Abs(top ?? 0)
                }
                : top ?? (before >= 0 ? Settle(before).Y : after >= 0 ? Settle(after).Y : previous.Bottom);
            var x = before >= 0 ? Settle(before).Right + (left ?? 0)
                : after >= 0 ? Settle(after).X - size.Width - Math.Abs(left ?? 0)
                : edge is { } wall ? wall.X switch
                {
                    -1 => left ?? 0,
                    0 => ((width - size.Width) / 2) + (left ?? 0),
                    _ => width - size.Width - Math.Abs(left ?? 0)
                }
                : left ?? 0;
            return places[index] = new Rect(new Point(x, y), size);
        }

        for (var i = 0; i < _items.Count; i++)
        {
            Settle(i);
        }

        return places;
    }

    /// <summary>How much wider and taller it must be for nothing to stick out or run into what hangs off the far edges.</summary>
    private (double Wider, double Taller) Short(double width, double height)
    {
        double wider = 0, taller = 0;
        for (var i = 0; i < _items.Count; i++)
        {
            var place = _places[i];
            var edge = Edge(_items[i].Attr("align"));
            wider = Math.Max(wider, edge?.X == 0 ? 2 * Math.Max(-place.X, place.Right - width) : Math.Max(place.Right - width, edge?.X == 1 ? -place.X : 0));
            taller = Math.Max(taller, edge?.Y == 0 ? 2 * Math.Max(-place.Y, place.Bottom - height) : Math.Max(place.Bottom - height, edge?.Y == 1 ? -place.Y : 0));
            if (edge is null || _items[i].Tag == "skin")
            {
                continue;
            }

            for (var j = 0; j < _items.Count; j++)
            {
                var other = _places[j];
                var otherEdge = Edge(_items[j].Attr("align"));
                if (i == j || _items[j].Tag == "skin")
                {
                    continue;
                }

                // A row along the bottom goes below everything else, not up beside it.
                if (edge.Value.Y == 1 && otherEdge is null && other.Bottom > place.Y && _items[i].Attr("anchor_top").Length == 0)
                {
                    taller = Math.Max(taller, other.Bottom + 4 - place.Y);
                    continue;
                }

                if (!place.Intersects(other))
                {
                    continue;
                }

                if (edge.Value.X == 1 && otherEdge?.X != 1 && other.X < place.X)
                {
                    wider = Math.Max(wider, (other.Right + Gap - place.X) * (otherEdge?.X == 0 ? 2 : 1));
                }
                else if (edge.Value.Y == 1 && otherEdge?.Y != 1 && _items[i].Attr("anchor_top").Length == 0)
                {
                    taller = Math.Max(taller, (other.Bottom + 4 - place.Y) * (otherEdge?.Y == 0 ? 2 : 1));
                }
                else if (edge.Value.Y == 0 && otherEdge?.Y is null or -1 && other.Y < place.Y && _items[i].Attr("anchor_top").Length == 0)
                {
                    taller = Math.Max(taller, 2 * (other.Bottom + 2 - place.Y));
                }
            }
        }

        return (Math.Min(wider, 1200), Math.Min(taller, 1200));
    }

    /// <summary>Whether a field or button is partly under something else.</summary>
    private bool Tangled()
    {
        for (var i = 0; i < _items.Count; i++)
        {
            for (var j = 0; j < _items.Count; j++)
            {
                var shared = _places[i].Intersect(_places[j]);
                if (i != j && (_items[i].Read is not null || _items[i].Tag is "cmdButton" or "closeButton") &&
                    _items[j].Tag is not ("skin" or "image") && shared.Width > 8 && shared.Height > 8)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // A layout we have misread is still usable as a plain list, with the buttons in a row.
    private (double Width, double Height) Stack(double width)
    {
        double y = 0, x = 0, row = 0;
        for (var i = 0; i < _items.Count; i++)
        {
            var size = _places[i].Size;
            var isButton = _items[i].Tag is "cmdButton" or "closeButton";
            if (_items[i].Tag == "skin")
            {
                _places[i] = default;
                continue;
            }

            if (x > 0 && (!isButton || x + size.Width > width))
            {
                y += row + Gap;
                x = row = 0;
            }

            width = Math.Max(width, size.Width);
            _places[i] = new Rect(new Point(x, y), size);
            row = Math.Max(row, size.Height);
            x = isButton ? x + size.Width + Gap : width;
        }

        return (width, y + row);
    }
}
