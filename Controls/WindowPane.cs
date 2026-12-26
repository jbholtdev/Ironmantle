using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;
using Ironmantle.Services;

namespace Ironmantle.Controls;

/// <summary>
/// Where the window of a Lich script goes: it is kept over this panel, as big as the panel. One that cannot get
/// that small is cut off at the panel's edges and gets scroll bars.
/// </summary>
public sealed class WindowPane : OverlayPane
{
    private const double BarSize = 14;

    private readonly LichWindow _window;
    private readonly LichWindows _all;
    private Window? _host;
    private readonly ScrollBar _down = new() { Width = BarSize, MinWidth = 0, Orientation = Orientation.Vertical, AllowAutoHide = false, IsVisible = false, SmallChange = 40 };
    private readonly ScrollBar _across = new() { Height = BarSize, MinHeight = 0, Orientation = Orientation.Horizontal, AllowAutoHide = false, IsVisible = false, SmallChange = 40 };
    private (double Down, double Across, double Width, double Height) _bars;
    private bool _placing;

    public WindowPane(LichWindow window, LichWindows all)
    {
        _window = window;
        _all = all;
        Background = HudTheme.Dock;
        MinHeight = 60;
        Grid.SetColumn(_down, 1);
        Grid.SetRow(_across, 1);
        Child = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("*,Auto"), Children = { _down, _across } };
        _down.ValueChanged += (_, _) => Place();
        _across.ValueChanged += (_, _) => Place();
    }

    /// <summary>The window it is in now, or was in last.</summary>
    public nint Host => _host?.TryGetPlatformHandle()?.Handle ?? 0;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Leave();
        _host = TopLevel.GetTopLevel(this) as Window;
        if (_host is not null)
        {
            _host.PositionChanged += OnMoved;
            _host.Activated += OnStirred;
            _host.PropertyChanged += OnHostChanged;
            if (OperatingSystem.IsWindows())
            {
                Win32Properties.AddWndProcHookCallback(_host, LichWindow.OnHostMessage);
            }
        }

        _all.Stirred += Place;
        PlaceSoon();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _all.Stirred -= Place;
        PlaceSoon();
    }

    private void Leave()
    {
        if (_host is null)
        {
            return;
        }

        _host.PositionChanged -= OnMoved;
        _host.Activated -= OnStirred;
        _host.PropertyChanged -= OnHostChanged;
        if (OperatingSystem.IsWindows())
        {
            Win32Properties.RemoveWndProcHookCallback(_host, LichWindow.OnHostMessage);
        }
    }

    protected override void OnLayoutUpdated(object? sender, EventArgs e)
    {
        base.OnLayoutUpdated(sender, e);
        Place();
    }

    private void OnMoved(object? sender, PixelPointEventArgs e) => Place();

    private void OnStirred(object? sender, EventArgs e) => Place();

    private void OnHostChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty)
        {
            PlaceSoon();
        }
    }

    /// <summary>Panels are taken out and put back when the docks change; only where it ends up counts.</summary>
    private void PlaceSoon()
    {
        if (!_placing)
        {
            _placing = true;
            Dispatcher.UIThread.Post(() =>
            {
                _placing = false;
                Place();
            }, DispatcherPriority.Loaded);
        }
    }

    private void SetBars()
    {
        (_down.IsVisible, _across.IsVisible) = (_bars.Down > 0, _bars.Across > 0);
        (_down.ViewportSize, _across.ViewportSize) = (_bars.Height, _bars.Width);
        (_down.LargeChange, _across.LargeChange) = (_bars.Height, _bars.Width);
        (_down.Maximum, _across.Maximum) = (_bars.Down, _bars.Across);
    }

    protected override void Place()
    {
        if (_placing)
        {
            return;
        }

        if (VisualRoot is null || _host is not { WindowState: not WindowState.Minimized } host || !IsEffectivelyVisible || IsBlocked || Bounds.Width < 1)
        {
            _window.Tuck(Host);
            return;
        }

        // Measured, because the window's own scale lags behind while it goes from one monitor to another.
        var (corner, end) = (this.PointToScreen(default), this.PointToScreen(new Point(Bounds.Width, Bounds.Height)));
        var scale = (end.X - corner.X) / Bounds.Width;
        var (width, height) = (_window.Least.Width / scale, _window.Least.Height / scale);

        // One bar takes space that can make the other needed.
        var tall = height > Bounds.Height + 1;
        var wide = width > Bounds.Width - (tall ? BarSize : 0) + 1;
        tall = height > Bounds.Height - (wide ? BarSize : 0) + 1;
        var (seenWidth, seenHeight) = (Bounds.Width - (tall ? BarSize : 0), Bounds.Height - (wide ? BarSize : 0));
        var bars = (Down: tall ? Math.Max(0, height - seenHeight) : 0, Across: wide ? Math.Max(0, width - seenWidth) : 0, Width: seenWidth, Height: seenHeight);
        if (bars != _bars)
        {
            // Not during a layout, which would start over.
            _bars = bars;
            Dispatcher.UIThread.Post(SetBars, DispatcherPriority.Loaded);
        }

        var view = new PixelRect(corner, new PixelSize(Math.Max(1, (int)Math.Round(seenWidth * scale)), Math.Max(1, (int)Math.Round(seenHeight * scale))));
        var spot = new PixelRect(
            corner.X - (int)Math.Round(Math.Min(_across.Value, bars.Across) * scale), corner.Y - (int)Math.Round(Math.Min(_down.Value, bars.Down) * scale),
            wide ? Math.Max(view.Width, _window.Least.Width) : view.Width, tall ? Math.Max(view.Height, _window.Least.Height) : view.Height);
        _window.Show(host.TryGetPlatformHandle()?.Handle ?? 0, spot, tall || wide ? view : null);
    }
}
