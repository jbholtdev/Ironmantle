using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>
/// Lich's map of the area, centred on your room. The wheel zooms, dragging looks around until you next
/// move, and a double-click asks to walk to a room. Other maps can be opened; those stay until you
/// ask for your own again, or walk onto the one shown.
/// </summary>
public sealed class MapView(GameState game) : HudWidget(game, HudTopic.Room)
{
    private const double Smallest = 0.15;

    private static readonly IPen Ring = new Pen(HudTheme.Solid("#8A6322"), 2);

    private static readonly IPen HoverRing = new Pen(HudTheme.Solid("#E0FFFFFF"), 2);
    private static readonly IBrush Plate = HudTheme.Solid("#D00B0E13");

    private LichMaps? _maps;
    private MapSpot? _hover;
    private MapSpot? _openedAt;
    private Point _center;
    private double _ownZoom = 1;
    private Point? _grabbed;
    private bool _dragging;
    private MapSpot? _spot;
    private Bitmap? _image;
    private string? _imagePath;
    private string _message = "Loading map...";
    private double _zoom = 1;
    private int _request;

    /// <summary>A room was double-clicked.</summary>
    public event Action<MapSpot>? TravelRequested;

    /// <summary>The map was right-clicked, on a room or beside one.</summary>
    public event Action<MapSpot?, PointerEventArgs>? MenuRequested;

    protected override Size MeasureOverride(Size available) => new(Finite(available.Width, 200), Finite(available.Height, 150));

    /// <summary>The map opened by hand, or null while it follows you.</summary>
    public MapPage? Opened { get; private set; }

    /// <summary>Looked for maps and found none, from Lich or a picked folder.</summary>
    public bool HasNoMaps { get; private set; }

    public event Action? MapsRead;

    /// <summary>Reads the maps again, after another folder was picked.</summary>
    public void Reload()
    {
        _maps = null;
        _spot = null;
        if (Opened is not null)
        {
            StopBrowsing();
        }

        _ = LocateAsync(++_request);
    }

    /// <summary>The picture on show.</summary>
    public string? ShownImage => Showing ? _imagePath : null;

    public MapPage? ShownPage => _maps?.PageOf(ShownImage);

    /// <summary>A map was opened, or it follows you again.</summary>
    public event Action? OpenedChanged;

    protected override void OnGameChanged() => _ = LocateAsync(++_request);

    /// <summary>Shows a whole map, or the part around one of its rooms.</summary>
    public async Task OpenAsync(MapPage page, MapSpot? room)
    {
        var request = ++_request;
        if (Opened is null)
        {
            _ownZoom = _zoom;
        }

        Opened = page;
        _openedAt = room;
        OpenedChanged?.Invoke();
        try
        {
            if (!await ShowImageAsync(page.ImagePath, request))
            {
                return;
            }

            // A step taken meanwhile has already been and gone, so look up where you are again.
            _spot = Here();
            _hover = room;
            var pixels = _image!.PixelSize;
            _center = room is not null ? Middle(room) : new Point(pixels.Width / 2.0, pixels.Height / 2.0);
            _zoom = room is not null ? Math.Max(_ownZoom, 1) : Math.Clamp(Math.Min(Bounds.Width / pixels.Width, Bounds.Height / pixels.Height), 0.03, 1);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _message = "The map could not be read";
        }

        InvalidateVisual();
    }

    /// <summary>Back to your own map.</summary>
    public void Follow()
    {
        if (Opened is not null)
        {
            StopBrowsing();
            _spot = null;
            _ = LocateAsync(++_request);
        }
    }

    private void StopBrowsing()
    {
        Opened = null;
        _zoom = _ownZoom;
        OpenedChanged?.Invoke();
    }

    private MapSpot? Here() => long.TryParse(Game.RoomId, out var id) ? _maps?.ByGameId.GetValueOrDefault(id) : null;

    /// <summary>False if something newer was asked for meanwhile.</summary>
    private async Task<bool> ShowImageAsync(string path, int request)
    {
        if (path == _imagePath)
        {
            return true;
        }

        var image = await Task.Run(() => new Bitmap(path));
        if (request != _request)
        {
            image.Dispose();
            return false;
        }

        _image?.Dispose();
        _image = image;
        _imagePath = path;
        return true;
    }

    private async Task LocateAsync(int request)
    {
        try
        {
            if (_maps is not { IsCurrent: true })
            {
                _maps = await LichMapStore.LoadAsync();
                HasNoMaps = _maps.Rooms.Count == 0;
                MapsRead?.Invoke();
            }

            var spot = Here();
            if (request != _request)
            {
                return;
            }

            if (Opened is not null)
            {
                if (spot == _spot || spot?.ImagePath != Opened.ImagePath)
                {
                    // Still looking at another map while you walk.
                    _spot = spot;
                    if (_imagePath == Opened.ImagePath)
                    {
                        Dispatcher.UIThread.Post(InvalidateVisual);
                    }
                    else
                    {
                        await OpenAsync(Opened, _openedAt);
                    }

                    return;
                }

                StopBrowsing();
            }

            if (spot is not null && !await ShowImageAsync(spot.ImagePath, request))
            {
                return;
            }

            if (spot != _spot)
            {
                _hover = null;
                _spot = spot;
                if (spot is not null)
                {
                    _center = Middle(spot);
                }
            }

            _message = _maps.ByGameId.Count == 0 ? "No maps found"
                : Game.RoomId.Length == 0 ? "Waiting for a room"
                : "No map for this room";
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            _spot = null;
            _message = "The map could not be read";
        }

        Dispatcher.UIThread.Post(InvalidateVisual);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(HudTheme.Clear, new Rect(Bounds.Size));
        if (!Showing)
        {
            HudTheme.Text(context, _message, HudTheme.Regular, 13, HudTheme.Dim, 6, 10, Bounds.Width - 12);
            return;
        }

        // Map images are positioned in pixels, so ignore whatever DPI the file claims.
        var pixels = _image!.PixelSize;
        var corner = ToScreen(default);
        var target = new Rect(corner.X, corner.Y, pixels.Width * _zoom, pixels.Height * _zoom);
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
        {
            context.DrawImage(_image, new Rect(_image.Size), target);
        }

        if (_spot is not null && _spot.ImagePath == _imagePath)
        {
            Circle(_spot, HudTheme.Solid("#80FFE09A"), Ring);
        }

        if (_hover is not { } hover)
        {
            return;
        }

        Circle(hover, null, HoverRing);
        var name = HudTheme.Label(hover.Title.Length > 0 ? $"{hover.Title} - {hover.Id}" : hover.Id.ToString(), HudTheme.Semi, 13, HudTheme.Gold, Math.Max(40, Bounds.Width - 12));
        context.FillRectangle(Plate, new Rect(0, Bounds.Height - name.Height - 4, Bounds.Width, name.Height + 4));
        context.DrawText(name, new Point(6, Bounds.Height - name.Height - 2));

        void Circle(MapSpot spot, IBrush? fill, IPen pen)
        {
            var radius = Math.Max(6, Math.Max(spot.Right - spot.Left, spot.Bottom - spot.Top) * _zoom / 2);
            context.DrawEllipse(fill, pen, ToScreen(Middle(spot)), radius, radius);
        }
    }

    /// <summary>There is a map to draw: one opened by hand, or the one you are on.</summary>
    private bool Showing => _image is not null && _imagePath == (Opened?.ImagePath ?? _spot?.ImagePath);

    private static Point Middle(MapSpot spot) => new((spot.Left + spot.Right) / 2, (spot.Top + spot.Bottom) / 2);

    /// <summary>From a pixel of the map to a point on this control.</summary>
    private Point ToScreen(Point map) =>
        new Point(Bounds.Width / 2, Bounds.Height / 2) + ((Vector)(map - _center) * _zoom);

    /// <summary>The room at a point, allowing a little for small squares and big fingers.</summary>
    private MapSpot? RoomAt(Point point)
    {
        if (!Showing || _maps?.PageOf(_imagePath) is not { } page)
        {
            return null;
        }

        MapSpot? best = null;
        var least = double.MaxValue;
        foreach (var room in page.Rooms)
        {
            var distance = Point.Distance(point, ToScreen(Middle(room)));
            var reach = Math.Max(6, 3 + (Math.Max(room.Right - room.Left, room.Bottom - room.Top) * _zoom / 2));
            if (distance <= reach && distance < least)
            {
                (best, least) = (room, distance);
            }
        }

        return best;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetCurrentPoint(this);
        if (at.Properties.IsRightButtonPressed)
        {
            MenuRequested?.Invoke(RoomAt(at.Position), e);
            e.Handled = true;
        }
        else if (at.Properties.IsLeftButtonPressed)
        {
            e.Handled = true;
            if (e.ClickCount == 2)
            {
                _grabbed = null;
                if (RoomAt(at.Position) is { } room && room != _spot)
                {
                    TravelRequested?.Invoke(room);
                }

                return;
            }

            _grabbed = at.Position;
            e.Pointer.Capture(this);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        if (_grabbed is { } from && (_dragging || Point.Distance(from, at) > 5))
        {
            _dragging = true;
            _center -= (at - from) / _zoom;
            _grabbed = at;
            InvalidateVisual();
            return;
        }

        Hover(RoomAt(at));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        LetGo();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        LetGo();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover(null);
    }

    private void LetGo()
    {
        _grabbed = null;
        _dragging = false;
    }

    private void Hover(MapSpot? room)
    {
        if (_hover != room)
        {
            _hover = room;
            Cursor = room is null ? Cursor.Default : HudTheme.Hand;
            InvalidateVisual();
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        _zoom = Math.Clamp(_zoom * (e.Delta.Y > 0 ? 1.2 : 1 / 1.2), Math.Min(Smallest, _zoom), 4);
        InvalidateVisual();
        e.Handled = true;
    }
}
