using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ironmantle.Controls;
using Ironmantle.Services;

namespace Ironmantle.Views;

/// <summary>New versions of Ironmantle and its artwork: a button that shows up when there is one (on the login screen too), and its window.</summary>
public sealed partial class HudView
{
    private readonly Button _updateButton = HudTheme.FlatButton(string.Empty, () => { }, "hud-plate");
    private readonly StackPanel _updateCard = new() { Focusable = true, Width = 380, Spacing = 8, Margin = new Thickness(4) };
    private readonly TextBlock _loginUpdateText = new() { Foreground = HudTheme.Gold, FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _loginCheckLink = new() { Classes = { "hud-flat" }, VerticalAlignment = VerticalAlignment.Center, Content = new TextBlock { Text = "Check for updates", Foreground = HudTheme.Gold, TextDecorations = TextDecorations.Underline } };
    private readonly Button _loginUpdateButton = new() { Classes = { "iron-primary" }, VerticalAlignment = VerticalAlignment.Center };
    private Flyout? _updateFlyout;
    private DispatcherTimer? _updateTimer;
    private CancellationTokenSource? _fetching;
    private UpdateOffer? _offer;
    private string _updateNote = string.Empty;
    private string? _installer;
    private bool _checking;
    private double _fetched;

    /// <summary>The version and the same offer for the login screen, which covers the top bar.</summary>
    public Control LoginUpdateNotice { get; private set; } = new Panel();

    private Control BuildUpdateButton()
    {
        _updateFlyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight, Content = _updateCard };
        _updateFlyout.FlyoutPresenterClasses.Add("iron");
        _updateButton.IsVisible = false;
        _updateButton.Click += (_, _) => _updateFlyout.ShowAt(_updateButton);
        _loginUpdateButton.Click += (_, _) => _updateFlyout.ShowAt(LoginUpdateNotice);
        _loginCheckLink.Click += (_, _) => AskForUpdates(LoginUpdateNotice);
        LoginUpdateNotice = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = $"Version {AppUpdates.Version}", Foreground = HudTheme.Muted, VerticalAlignment = VerticalAlignment.Center },
                _loginCheckLink,
                _loginUpdateText,
                _loginUpdateButton
            }
        };
        ShowUpdateButton();
        return _updateButton;
    }

    /// <summary>Looks for updates now and every few hours, unless that is switched off.</summary>
    public void WatchForUpdates()
    {
        void Look()
        {
            if (AppUpdates.Automatic && _fetching is null && _installer is null)
            {
                _ = CheckForUpdatesAsync(asked: false);
            }
        }

        _updateTimer = new DispatcherTimer(TimeSpan.FromHours(6), DispatcherPriority.Background, (_, _) => Look());
        _updateTimer.Start();
        Look();
    }

    private void AskForUpdates(Control from)
    {
        _updateFlyout!.ShowAt(from);
        if (_fetching is null && _installer is null)
        {
            _ = CheckForUpdatesAsync(asked: true);
        }
        else
        {
            FillUpdateCard();
        }
    }

    private async Task CheckForUpdatesAsync(bool asked)
    {
        if (_checking)
        {
            return;
        }

        _checking = true;
        _updateNote = string.Empty;
        FillUpdateCard();
        try
        {
            _offer = await AppUpdates.CheckAsync(force: asked, CancellationToken.None);
            _updateNote = _offer is null ? "Nothing has been released yet." : _offer.HasAnything ? string.Empty : "You have the newest version.";
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            _updateNote = "Could not look for updates: " + ex.Message;
        }

        _checking = false;
        FillUpdateCard();
    }

    private static bool IsExpected(Exception ex) =>
        ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or JsonException or OperationCanceledException or TimeoutException
            or System.Collections.Generic.KeyNotFoundException or InvalidOperationException or System.ComponentModel.Win32Exception;

    private void FillUpdateCard()
    {
        ShowUpdateButton();

        // What had the focus is about to go, and without it Escape would no longer close this.
        if (_updateCard.IsKeyboardFocusWithin)
        {
            _updateCard.Focus();
        }

        _updateCard.Children.Clear();
        Say(_offer is { Installer: not null } newer ? $"Ironmantle {newer.Version} is out" : $"Ironmantle {AppUpdates.Version}", HudTheme.Gold, 16);
        if (_checking)
        {
            Say("Looking for updates...");
        }
        else if (_fetching is not null)
        {
            _updateCard.Children.Add(new ProgressBar { Classes = { "iron" }, Maximum = 1, Value = _fetched, Height = 10 });
            Say("You can close this and keep playing while it downloads.");
            Press("Stop", () => _fetching?.Cancel());
        }
        else if (_installer is not null)
        {
            Say("It is ready to install. Close your other Ironmantle windows first. This one then closes, installs the update and opens again.");
            Press("Close this window and install", InstallUpdate, first: true);
        }
        else
        {
            if (_offer?.Installer is { } installer)
            {
                if (_offer.Notes.Trim() is { Length: > 0 } notes)
                {
                    _updateCard.Children.Add(new ScrollViewer { MaxHeight = 220, Content = ReleaseNotes.Build(notes) });
                }

                if (AppUpdates.CanInstall)
                {
                    Press($"Download the update ({AppUpdates.Size(installer.Size)})", () => _ = FetchAsync(installer.Size, async (progress, cancel) => _installer = await AppUpdates.FetchInstallerAsync(installer, progress, cancel)), first: true);
                }
                else
                {
                    Press("Open the download page", () => _vm.OpenBrowser(_offer.Page), first: true);
                }
            }

            if (_offer?.Art is { } art)
            {
                Say(art.First ? "The artwork for the Battlefield has not been downloaded yet." : "There is new artwork.");
                Press($"{(art.First ? "Download the artwork" : "Download the new artwork")} ({AppUpdates.Size(art.Size)})", () => _ = FetchAsync(art.Size, async (progress, cancel) =>
                {
                    await AppUpdates.InstallArtAsync(art, progress, cancel);
                    _offer = _offer! with { Art = null };
                    _updateNote = "The artwork is in place. Other open Ironmantle windows show it once they are opened again.";
                    ArtLibrary.Reload();
                }), first: _offer.Installer is null);
            }
        }

        if (_updateNote.Length > 0)
        {
            Say(_updateNote);
        }

        var check = new CheckBox { Content = "Look for updates by itself", IsChecked = AppUpdates.Automatic };
        check.IsCheckedChanged += (_, _) =>
        {
            try
            {
                AppUpdates.Automatic = check.IsChecked == true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _updateNote = "Could not save that: " + ex.Message;
                FillUpdateCard();
            }
        };
        _updateCard.Children.Add(check);

        void Say(string text, IBrush? color = null, double size = 13) =>
            _updateCard.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, Foreground = color ?? HudTheme.Ink });

        void Press(string text, Action action, bool first = false)
        {
            var button = new Button { Content = text, Classes = { first ? "iron-primary" : "iron" }, HorizontalAlignment = HorizontalAlignment.Stretch };
            button.Click += (_, _) => action();
            _updateCard.Children.Add(button);
        }
    }

    private void ShowUpdateButton()
    {
        _updateButton.IsVisible = _fetching is not null || _installer is not null || _offer is { HasAnything: true };
        _updateButton.Content = _fetching is not null ? $"Downloading {_fetched:P0}"
            : _installer is not null ? "Install update"
            : _offer?.Installer is not null ? "Update"
            : _offer?.Art is { First: true } ? "Get artwork" : "New artwork";

        _loginCheckLink.IsVisible = !_updateButton.IsVisible;
        _loginUpdateText.IsVisible = _loginUpdateButton.IsVisible = _updateButton.IsVisible;
        _loginUpdateButton.Content = _updateButton.Content;
        _loginUpdateText.Text = _offer switch
        {
            { Installer: not null } when _installer is not null => $"Ironmantle {_offer.Version} is ready to install",
            { Installer: not null } => $"Ironmantle {_offer.Version} is out",
            { Art.First: true } => "The Battlefield needs its artwork",
            _ => "There is new artwork"
        };
    }

    private async Task FetchAsync(long size, Func<Action<long>, CancellationToken, Task> fetch)
    {
        if (_fetching is not null)
        {
            return;
        }

        using var stop = _fetching = new CancellationTokenSource();
        _fetched = 0;
        _updateNote = string.Empty;
        FillUpdateCard();
        try
        {
            await fetch(done => Dispatcher.UIThread.Post(() =>
            {
                // Pieces arrive far more often than anyone can see.
                var share = size > 0 ? Math.Min(1, (double)done / size) : 1;
                if (_fetching == stop && share - _fetched >= 0.005)
                {
                    _fetched = share;
                    ShowUpdateButton();
                    if (_updateCard.Children.Count > 1 && _updateCard.Children[1] is ProgressBar bar)
                    {
                        bar.Value = share;
                    }
                }
            }), stop.Token);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            _updateNote = "Stopped. What was already finished is kept.";
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            _updateNote = ex.Message;
        }

        _fetching = null;
        FillUpdateCard();
    }

    /// <summary>Tests put something else here.</summary>
    internal Func<int> OthersOpen { get; set; } = AppUpdates.OthersOpen;

    private void InstallUpdate()
    {
        if (OthersOpen() is > 0 and var others)
        {
            var names = _vm.GroupMembers.Select(member => member.Name).Where(name => name.Length > 0).ToList();
            _updateNote = $"Not yet: {others} other Ironmantle {(others == 1 ? "window is" : "windows are")} still open{(names.Count > 0 ? $" ({string.Join(", ", names)})" : string.Empty)}. Close {(others == 1 ? "it" : "them")}, then press this again.";
            FillUpdateCard();
            return;
        }

        if (!File.Exists(_installer))
        {
            _installer = null;
            _updateNote = "The downloaded installer is gone. A virus scanner may have removed it. Download it again, or get it from the download page.";
            FillUpdateCard();
            return;
        }

        AppUpdates.InstallOnExit(_installer);
        _updateFlyout!.Hide();
        (TopLevel.GetTopLevel(this) as Window)?.Close();
    }
}
