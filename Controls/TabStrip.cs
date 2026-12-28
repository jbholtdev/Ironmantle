using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;

namespace Ironmantle.Controls;

/// <summary>A row of tabs. When they don't all fit, an arrow at each end moves to the ones out of sight.</summary>
public sealed class TabStrip : Grid
{
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal };
    private readonly ScrollViewer _viewer;
    private readonly Button _back;
    private readonly Button _on;
    private readonly Control? _open;

    public TabStrip(IEnumerable<Control> tabs, Control? open)
    {
        _open = open;
        _tabs.Children.AddRange(tabs);
        _viewer = new ScrollViewer
        {
            Content = _tabs,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        _back = Arrow(true, "Tabs to the left", () => Move(-1));
        _on = Arrow(false, "Tabs to the right", () => Move(1));
        ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto");
        SetColumn(_viewer, 1);
        SetColumn(_on, 2);
        Children.AddRange([_back, _viewer, _on]);
        _viewer.ScrollChanged += (_, _) => Refresh();
        SizeChanged += (_, _) =>
        {
            Refresh();
            ShowOpen();
        };
        Loaded += (_, _) => ShowOpen();
    }

    private double Furthest => Math.Max(0, _tabs.DesiredSize.Width - _viewer.Viewport.Width);

    private static Button Arrow(bool left, string name, Action click)
    {
        var button = HudTheme.TabArrow(left, name, click);
        button.IsVisible = false;
        return button;
    }

    /// <summary>Goes by the width of the whole strip, so showing the arrows can't change whether they are needed.</summary>
    private void Refresh()
    {
        var crowded = _tabs.DesiredSize.Width > Bounds.Width + 0.5;
        if (_on.IsVisible != crowded)
        {
            _back.IsVisible = _on.IsVisible = crowded;

            // The arrows take room, which can cover the open tab.
            Dispatcher.UIThread.Post(ShowOpen, DispatcherPriority.Loaded);
        }

        _back.IsEnabled = _viewer.Offset.X > 0.5;
        _on.IsEnabled = _viewer.Offset.X < Furthest - 0.5;
    }

    private void ShowOpen() => _open?.BringIntoView();

    /// <summary>The first tab that is cut off on that side goes to the other end, with the ones after it.</summary>
    private void Move(int way)
    {
        var (from, room) = (_viewer.Offset.X, _viewer.Viewport.Width);
        double to;
        if (way > 0)
        {
            if (_tabs.Children.FirstOrDefault(tab => tab.Bounds.Right > from + room + 0.5) is not { } next)
            {
                return;
            }

            to = next.Bounds.X > from + 0.5 ? next.Bounds.X : next.Bounds.Right - room;
        }
        else
        {
            if (_tabs.Children.LastOrDefault(tab => tab.Bounds.X < from - 0.5) is not { } next)
            {
                return;
            }

            to = Math.Min(next.Bounds.X, next.Bounds.Right - room);
        }

        _viewer.Offset = new Vector(Math.Clamp(to, 0, Furthest), 0);
    }
}
