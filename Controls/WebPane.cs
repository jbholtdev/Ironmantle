using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.Controls;

/// <summary>
/// A web page and nothing around it. The page is a window of the system's own browser laid over the panel, so it
/// covers anything drawn there: it is taken off screen while something else in the window needs the space.
/// </summary>
public sealed class WebPane : Border
{
    private readonly NativeWebView _page = new();
    private readonly TextBlock _note = new() { Foreground = HudTheme.Dim, FontSize = 13, Margin = new Thickness(6, 2), TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly DispatcherTimer _again = new() { Interval = TimeSpan.FromSeconds(4) };
    private Uri _address;
    private IDisposable? _held;
    private int _holds;
    private bool _failed;
    private bool _masked;
    private bool _covered;

    public WebPane(Uri address, Action<string> openBrowser)
    {
        _address = address;
        Background = HudTheme.Dock;
        Child = new Panel { Children = { _note, _page } };
        _page.EnvironmentRequested += (_, e) =>
        {
            e.EnableDevTools = false;
            if (e is WindowsWebView2EnvironmentRequestedEventArgs windows)
            {
                // Otherwise it goes beside the program, which may not be writable.
                windows.UserDataFolder = Path.Combine(AppPaths.Root, "webview");
            }
        };
        _page.NewWindowRequested += (_, e) =>
        {
            // A link that wants its own window gets one in the usual browser.
            e.Handled = true;
            if (e.Request is { } link && WebPanel.IsWeb(link))
            {
                openBrowser(link.AbsoluteUri);
            }
        };
        _page.NavigationCompleted += (_, e) => Show(failed: !e.IsSuccess);

        // The script that serves the page may not be running yet.
        _again.Tick += (_, _) => Reload();
        _page.Source = address;
    }

    /// <summary>Off screen while a panel is dragged, so the drop marks can be seen.</summary>
    public bool Masked
    {
        get => _masked;
        set
        {
            _masked = value;
            Place();
        }
    }

    public Uri Address
    {
        get => _address;
        set
        {
            _address = value;
            Reload();
        }
    }

    public void Reload()
    {
        _again.Stop();
        if (VisualRoot is not null)
        {
            _page.Navigate(_address);
        }
        else
        {
            _page.Source = _address;
        }
    }

    /// <summary>Keeps the page alive while the pane moves from one place to another, until every hold is let go.</summary>
    public IDisposable Hold() => new PageHold(this);

    private sealed class PageHold : IDisposable
    {
        private readonly WebPane _pane;

        public PageHold(WebPane pane)
        {
            _pane = pane;
            if (_pane._holds++ == 0)
            {
                _pane._held = _pane._page.BeginReparenting(false);
            }
        }

        public void Dispose()
        {
            if (--_pane._holds == 0)
            {
                _pane._held?.Dispose();
                _pane._held = null;
                _pane.StopIfGone();
            }
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LayoutUpdated += OnLayoutUpdated;
        _again.IsEnabled = _failed;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        LayoutUpdated -= OnLayoutUpdated;
        _again.Stop();
        base.OnDetachedFromVisualTree(e);
        StopIfGone();
    }

    /// <summary>
    /// Ends the page once its panel is closed. The web view leaves its browser running when it is taken out of the
    /// window, and starts another one when it comes back.
    /// </summary>
    private void StopIfGone()
    {
        if (_holds > 0 || VisualRoot is not null || _page.TryGetPlatformHandle() is not { } browser)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (VisualRoot is null || !ReferenceEquals(_page.TryGetPlatformHandle(), browser))
            {
                (browser as IDisposable)?.Dispose();
            }
        });
    }

    private void Show(bool failed)
    {
        _failed = failed;
        _note.Text = $"Waiting for {(_address.IsFile ? _address.LocalPath : _address.GetLeftPart(UriPartial.Authority))}. The page shows as soon as it answers.";
        _again.IsEnabled = failed && VisualRoot is not null;
        Place();
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        var covered = IsCovered();
        if (covered != _covered)
        {
            _covered = covered;
            Place();
        }
    }

    private void Place()
    {
        _note.IsVisible = _failed;
        _page.IsVisible = !_failed && !_masked && !_covered;
    }

    /// <summary>True if the panel list, the login screen or anything else lies over part of the pane.</summary>
    private bool IsCovered()
    {
        if (!IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { } top || BoxIn(this, top) is not { } mine)
        {
            return false;
        }

        // Neighbours only touch the edges.
        mine = mine.Deflate(3);
        // Above the window's content are only Avalonia's own layers, which are there all the time.
        var last = (top as ContentControl)?.Content;
        for (Visual at = this; at != last && at.GetVisualParent() is { } parent; at = parent)
        {
            var layers = parent.GetVisualChildren().ToList();
            var own = layers.IndexOf(at);
            if (layers.Where((layer, index) => layer != at && (layer.ZIndex, index).CompareTo((at.ZIndex, own)) > 0)
                .Any(layer => Covers(layer, mine, top)))
            {
                return true;
            }
        }

        return false;
    }

    // A panel with no background is only a place for other things: it covers where they do.
    private static bool Covers(Visual layer, Rect area, Visual top) =>
        layer is InputElement { IsVisible: true, IsHitTestVisible: true } &&
        (layer is Panel { Background: null } holder ? holder.Children.Any(child => Covers(child, area, top)) : BoxIn(layer, top) is { } box && box.Intersects(area));
    private static Rect? BoxIn(Visual visual, Visual top) =>
        visual.TranslatePoint(default, top) is { } corner && visual.Bounds is { Width: > 0, Height: > 0 } bounds ? new Rect(corner, bounds.Size) : null;
}
