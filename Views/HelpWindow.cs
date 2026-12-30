using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Ironmantle.Controls;
using Ironmantle.Services;

namespace Ironmantle.Views;

/// <summary>The guides, in a window of their own so they can stay open next to the game.</summary>
public sealed class HelpWindow : Window
{
    private readonly Action<string> _openBrowser;
    private readonly TextBox _search = new() { Watermark = "Search the guides", Margin = new Thickness(12, 12, 12, 6) };
    private readonly StackPanel _list = new() { Margin = new Thickness(6, 0, 6, 12) };
    private readonly ScrollViewer _reader = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly Button _back;
    private readonly Stack<(HelpTopic Topic, double At)> _before = [];
    private readonly Dictionary<string, Bitmap?> _pictures = [];
    private HelpTopic? _topic;
    private MarkdownPage? _page;

    public HelpWindow(Action<string> openBrowser)
    {
        _openBrowser = openBrowser;
        Title = "Ironmantle Help";
        Width = 1080;
        Height = 820;
        MinWidth = 640;
        MinHeight = 360;
        Background = HudTheme.Ground;
        FontFamily = HudTheme.Body;
        FontSize = 14;

        _back = HudTheme.FlatButton("Back", GoBack, "login-secondary");
        _back.IsEnabled = false;
        _back.Margin = new Thickness(12, 12, 0, 6);
        _back.HorizontalAlignment = HorizontalAlignment.Left;

        var topics = new DockPanel { Children = { _search, new ScrollViewer { Content = _list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } } };
        DockPanel.SetDock(_search, Avalonia.Controls.Dock.Top);
        var rail = new Border { Child = topics, Background = HudTheme.Dock, BorderBrush = HudTheme.BrassLine, BorderThickness = new Thickness(0, 0, 1, 0) };
        var right = new DockPanel { Children = { _back, _reader } };
        DockPanel.SetDock(_back, Avalonia.Controls.Dock.Top);
        Grid.SetColumn(right, 1);
        Content = new Grid { ColumnDefinitions = new ColumnDefinitions("270,*"), Children = { rail, right } };

        _search.TextChanged += (_, _) => FillList();
        Opened += (_, _) => _search.Focus();
        Closed += (_, _) =>
        {
            foreach (var picture in _pictures.Values)
            {
                picture?.Dispose();
            }
        };
        // Before the search box, which takes the arrows for itself.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (string.IsNullOrEmpty(_search.Text))
                {
                    Close();
                }
                else
                {
                    _search.Text = string.Empty;
                }
            }
            else if ((e.Key == Key.Left && e.KeyModifiers == KeyModifiers.Alt) || e.Key == Key.BrowserBack)
            {
                e.Handled = true;
                GoBack();
            }
            else if (e.Key is Key.PageUp or Key.PageDown)
            {
                e.Handled = true;
                (e.Key == Key.PageUp ? (Action)_reader.PageUp : _reader.PageDown)();
            }
        }, RoutingStrategies.Tunnel);
        FillList();
    }

    internal HelpTopic? Topic => _topic;

    internal MarkdownPage? Page => _page;

    internal TextBox Search => _search;

    internal double At => _reader.Offset.Y;

    /// <param name="place">A guide's file, with #part to start at one of its headings.</param>
    public void Show(string place)
    {
        var parts = place.Split('#', 2);
        if (HelpLibrary.Find(parts[0]) is not { } topic)
        {
            return;
        }

        if (_topic is not null)
        {
            _before.Push((_topic, _reader.Offset.Y));
        }

        Open(topic, page => parts.Length > 1 ? page.PlaceOf(parts[1]) ?? 0 : 0);
    }

    private void GoBack()
    {
        if (_before.TryPop(out var before))
        {
            Open(before.Topic, _ => before.At);
        }
    }

    private void Open(HelpTopic topic, Func<MarkdownPage, double> at)
    {
        if (topic != _topic || _page is null)
        {
            _topic = topic;
            _page = new MarkdownPage(topic.Text, 15, follow: Follow, picture: source => PictureOf(topic, source))
            {
                MaxWidth = 860,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(24, 6, 28, 40)
            };
            _reader.Content = _page;
            FillList();
        }

        _back.IsEnabled = _before.Count > 0;
        // Headings only have a place once the page has been laid out.
        var page = _page;
        Dispatcher.UIThread.Post(() =>
        {
            if (page == _page)
            {
                _reader.UpdateLayout();
                _reader.Offset = new Vector(0, at(page));
            }
        }, DispatcherPriority.Loaded);
    }

    private void Follow(string link)
    {
        var (guide, address) = HelpLibrary.Follow(_topic!.File, link);
        if (guide is not null)
        {
            Show(guide);
        }
        else if (address is not null)
        {
            _openBrowser(address);
        }
    }

    private Bitmap? PictureOf(HelpTopic topic, string source)
    {
        if (!_pictures.TryGetValue(source, out var picture))
        {
            using var stream = HelpLibrary.Picture(topic.File, source);
            _pictures[source] = picture = stream is null ? null : new Bitmap(stream);
        }

        return picture;
    }

    /// <summary>All the guides, or what was found.</summary>
    private void FillList()
    {
        _list.Children.Clear();
        if (_search.Text?.Trim() is { Length: > 1 } wanted)
        {
            var found = HelpLibrary.Search(wanted);
            foreach (var part in found.Take(40))
            {
                Row(part.Heading, part.Heading == part.Topic.Title ? null : part.Topic.Title, false, $"{part.Topic.File}#{part.Anchor}");
            }

            if (found.Count == 0)
            {
                _list.Children.Add(new TextBlock { Text = "Nothing found. Try one word, such as disarmed.", Foreground = HudTheme.Muted, Margin = new Thickness(8, 6), TextWrapping = TextWrapping.Wrap });
            }

            return;
        }

        foreach (var shelf in HelpLibrary.Topics.GroupBy(topic => topic.Shelf))
        {
            _list.Children.Add(new TextBlock { Text = shelf.Key, Classes = { "caps-heading" }, Margin = new Thickness(8, 8, 0, 2) });
            foreach (var topic in shelf)
            {
                Row(topic.Title, null, topic == _topic, topic.File, topic.About);
            }
        }
    }

    private void Row(string title, string? under, bool on, string place, string? tip = null)
    {
        var text = new StackPanel { Children = { new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = on ? HudTheme.Gold : HudTheme.Ink, TextWrapping = TextWrapping.Wrap } } };
        if (under is not null)
        {
            text.Children.Add(new TextBlock { Text = under, FontSize = 13, Foreground = HudTheme.Dim, TextWrapping = TextWrapping.Wrap });
        }

        var row = new Button { Content = text, Focusable = false, Classes = { "hud-row" }, Height = double.NaN, Padding = new Thickness(8, 5) };
        ToolTip.SetTip(row, tip);
        row.Click += (_, _) => Show(place);
        _list.Children.Add(row);
    }
}
