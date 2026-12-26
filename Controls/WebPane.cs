using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.Controls;

/// <summary>A web page and nothing around it. The page is a window of the system's own browser.</summary>
public sealed class WebPane : OverlayPane
{
    private readonly NativeWebView _page = new();
    private readonly TextBlock _note = new() { Foreground = HudTheme.Dim, FontSize = 13, Margin = new Thickness(6, 2), TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly DispatcherTimer _again = new() { Interval = TimeSpan.FromSeconds(4) };
    private Uri _address;
    private IDisposable? _held;
    private int _holds;
    private bool _failed;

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
        _again.IsEnabled = _failed;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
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

    protected override void Place()
    {
        _note.IsVisible = _failed;
        _page.IsVisible = !_failed && !IsBlocked;
    }
}
