using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Ironmantle.Services;

namespace Ironmantle.Views;

/// <summary>Puts a window where it was when its character last played in one, and remembers where it goes from there.</summary>
internal sealed class PlaceKeeper
{
    /// <summary>How much of the title bar has to be on a screen to get hold of the window.</summary>
    private const int Reach = 80;

    private readonly Window _window;
    private readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private string? _character;
    private WindowPlace? _known;

    public PlaceKeeper(Window window)
    {
        _window = window;
        _soon.Tick += (_, _) => Remember();
        window.PositionChanged += (_, _) => Wait();
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == TopLevel.ClientSizeProperty || e.Property == Window.WindowStateProperty)
            {
                Wait();
            }
        };
        window.Closing += (_, _) => Remember();
    }

    /// <summary>The window now belongs to this character. Logging in again as the same one leaves it alone.</summary>
    public void Use(string? character)
    {
        if (string.IsNullOrWhiteSpace(character) || character.Equals(_character, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // The last character's window was here until now.
        Remember();
        _character = character;
        _known = null;
        if (WindowPlaces.On && WindowPlaces.Load(character) is { } place && IsInReach(place))
        {
            _known = place;
            Put(place);
            if (!_window.IsVisible)
            {
                // Until it is open its size is rounded for the main screen, which can be a pixel off on another.
                _window.Opened += Again;
            }

            void Again(object? sender, EventArgs e)
            {
                _window.Opened -= Again;
                Put(place);
            }
        }
        else
        {
            Wait();
        }
    }

    private void Put(WindowPlace place)
    {
        _window.WindowStartupLocation = WindowStartupLocation.Manual;
        if (_window.WindowState != WindowState.Normal)
        {
            _window.WindowState = WindowState.Normal;
        }

        // First to its screen, for the size depends on how that is scaled.
        _window.Position = new PixelPoint(place.X, place.Y);
        (_window.Width, _window.Height) = (place.Width, place.Height);
        _window.Position = new PixelPoint(place.X, place.Y);
        if (place.Maximized)
        {
            _window.WindowState = WindowState.Maximized;
        }
    }

    /// <summary>False if the screen it was on is gone.</summary>
    private bool IsInReach(WindowPlace place)
    {
        var bar = new PixelRect(place.X, place.Y, (int)place.Width, 30);
        return _window.Screens.All.Count == 0 || _window.Screens.All.Any(screen => screen.WorkingArea.Intersect(bar) is { Height: > 8 } seen && seen.Width >= Reach);
    }

    /// <summary>Not on every step of a drag. By then it is also known whether a move was the window being maximized.</summary>
    private void Wait()
    {
        _soon.Stop();
        if (_character is not null)
        {
            _soon.Start();
        }
    }

    private void Remember()
    {
        _soon.Stop();
        if (_character is null || !_window.IsVisible || !WindowPlaces.On)
        {
            return;
        }

        var (at, size) = (_window.Position, _window.ClientSize);
        var now = _window.WindowState switch
        {
            WindowState.Normal => new WindowPlace(at.X, at.Y, size.Width, size.Height),

            // Where it goes when it is no longer maximized stays as it was.
            WindowState.Maximized or WindowState.FullScreen when _known is not null && IsOnSameScreen(_known, at) => _known with { Maximized = true },
            WindowState.Maximized or WindowState.FullScreen => new WindowPlace(at.X + 60, at.Y + 60, 1200, 800, Maximized: true),
            _ => null
        };
        if (now is not null && now != _known)
        {
            _known = now;
            WindowPlaces.Save(_character, now);
        }
    }

    private bool IsOnSameScreen(WindowPlace place, PixelPoint at) =>
        _window.Screens.ScreenFromPoint(new PixelPoint(place.X + Reach, place.Y + 20)) is not { } before ||
        _window.Screens.ScreenFromPoint(new PixelPoint(at.X + Reach, at.Y + 20)) is not { } now || before.Bounds == now.Bounds;
}
