using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Ironmantle.Controls;
using Ironmantle.Services;

namespace Ironmantle.Views;

/// <summary>The Map panel's favorite maps and rooms.</summary>
public sealed partial class HudView
{
    private async void ShowFavorites(Control from, PlacementMode place)
    {
        if (_map is not { } map)
        {
            return;
        }

        var note = new TextBlock { Text = "Loading maps...", Foreground = HudTheme.Muted, FontSize = 13, TextWrapping = TextWrapping.Wrap };
        var adding = new WrapPanel { Orientation = Orientation.Horizontal };
        var rows = new StackPanel();
        var body = new StackPanel
        {
            Width = 340,
            Spacing = 6,
            Children = { adding, new ScrollViewer { MaxHeight = 420, Content = rows }, note }
        };
        var flyout = IronFlyout(body);
        flyout.Placement = place;
        flyout.ShowAt(from);
        LichMaps maps;
        try
        {
            maps = await LichMapStore.LoadAsync();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            note.Text = "The maps could not be read.";
            return;
        }

        Fill();

        void Fill()
        {
            adding.Children.Clear();
            rows.Children.Clear();
            var favorites = MapFavorites.Load().Where(favorite => favorite.IsCurrent).OrderBy(favorite => favorite.Room is not null).ThenBy(favorite => favorite.Name, StringComparer.OrdinalIgnoreCase).ToList();
            void Offer(string text, MapFavorite favorite)
            {
                if (favorites.Exists(favorite.IsSameAs))
                {
                    return;
                }

                var add = HudTheme.FlatButton(text, () => Toggle(favorite), "hud-choice");
                add.Margin = new Thickness(0, 0, 6, 0);
                ToolTip.SetTip(add, favorite.Name);
                adding.Children.Add(add);
            }

            if (long.TryParse(_game.RoomId, out var id) && maps.LichIds.TryGetValue(id, out var number) && maps.Rooms.Find(room => room.Id == number) is { } here)
            {
                Offer("+ This room", MapFavorite.Of(here));
            }

            if (maps.PageOf(map.ShownImage) is { } shown)
            {
                Offer("+ This map", MapFavorite.Of(shown));
            }

            adding.IsVisible = adding.Children.Count > 0;
            foreach (var favorite in favorites)
            {
                rows.Children.Add(Row(favorite));
            }

            note.Text = maps.Rooms.Count == 0 ? "No maps found. The Map panel lets you choose a folder."
                : favorites.Count == 0 ? "No favorites yet. You can also right-click a room on the map, or use the star in Find."
                : string.Empty;
            note.IsVisible = note.Text.Length > 0;
        }

        void Toggle(MapFavorite favorite)
        {
            if (ToggleFavorite(from, favorite) is not null)
            {
                Fill();
            }
        }

        Control Row(MapFavorite favorite)
        {
            var room = favorite.Room is { } id ? maps.Rooms.Find(room => room.Id == id) : null;
            var page = favorite.Room is null ? maps.Pages.Find(page => LichMapStore.IsSamePicture(Path.GetFileName(page.ImagePath), favorite.Picture)) : maps.PageOf(room?.Spot?.ImagePath);
            void Open()
            {
                flyout.Hide();
                _ = map.OpenAsync(page!, room?.Spot);
            }

            var name = HudTheme.FlatButton(favorite.Room is { } shownId ? $"{favorite.Name} - {shownId}" : favorite.Name, Open, "hud-flat");
            name.HorizontalAlignment = HorizontalAlignment.Stretch;
            name.HorizontalContentAlignment = HorizontalAlignment.Left;
            name.Foreground = favorite.Room is null ? HudTheme.Gold : HudTheme.White;
            name.IsEnabled = page is not null;
            ToolTip.SetShowOnDisabled(name, true);
            ToolTip.SetTip(name, $"{favorite.Name}\n{(page is null ? "Not on a map" : favorite.Room is null ? "Open this map" : $"Show it on {page.Name}")}");
            var go = HudTheme.FlatButton("Go", () =>
            {
                if (favorite.Room is { } to)
                {
                    flyout.Hide();
                    _vm.TravelTo(to, favorite.Name);
                }
                else
                {
                    Open();
                }
            }, "hud-choice");
            go.Margin = new Thickness(6, 1, 0, 1);
            // Walking is Lich's work. Without it a click on the name still shows the room.
            go.IsVisible = favorite.Room is null || _vm.IsThroughLich;
            go.IsEnabled = favorite.Room is not null || page is not null;
            ToolTip.SetTip(go, favorite.Room is null ? "Open this map" : "Walk there");
            var remove = HudTheme.FlatButton("×", () => Toggle(favorite));
            ToolTip.SetTip(remove, "Remove from favorites");
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Height = 26, Children = { name, go, remove } };
            Grid.SetColumn(go, 1);
            Grid.SetColumn(remove, 2);
            return row;
        }
    }

    /// <summary>Whether it is a favorite now, or null if that could not be saved.</summary>
    private static bool? ToggleFavorite(Control from, MapFavorite favorite)
    {
        try
        {
            return MapFavorites.Toggle(favorite);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice(from, $"Favorites could not be saved: {ex.Message}");
            return null;
        }
    }

    private MenuItem FavoriteItem(MapFavorite favorite, string what) =>
        Item(MapFavorites.Has(favorite) ? $"Remove {what} from favorites" : $"Add {what} to favorites", () => ToggleFavorite(this, favorite));
}
