using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Ironmantle.Controls;
using Ironmantle.Services;

namespace Ironmantle.Views;

/// <summary>The Map panel, and the box for finding maps and rooms.</summary>
public sealed partial class HudView
{
    private const int MostRooms = 200;

    private MapView? _map;
    private string _mapSearch = string.Empty;

    /// <summary>A line in the finder: a map to open, or a room to look at or walk to.</summary>
    private sealed record Found(string Name, string Detail, MapPage? Page, MapRoom? Room);

    private Control BuildMap()
    {
        var map = _map = new MapView(_game);
        map.TravelRequested += room =>
        {
            if (_vm.Hud.MapTravel)
            {
                _vm.TravelTo(room.Id, room.Title);
            }
        };
        map.MenuRequested += (room, click) =>
        {
            var at = click.GetPosition(this);
            var walks = _vm.IsThroughLich;
            var toggle = Item("Double-click walks there", () => _vm.SetMapTravel(!_vm.Hud.MapTravel));
            toggle.ToggleType = MenuItemToggleType.CheckBox;
            toggle.IsChecked = _vm.Hud.MapTravel;
            List<Control> items = room is null ? [] : [Note(room.Title.Length > 0 ? room.Title : $"Room {room.Id}")];
            if (room is not null && walks)
            {
                items.Add(Item("Walk here", () => _vm.TravelTo(room.Id, room.Title)));
            }

            if (room is not null)
            {
                items.Add(FavoriteItem(MapFavorite.Of(room), "this room"));
            }

            if (map.ShownPage is { } page)
            {
                items.Add(FavoriteItem(MapFavorite.Of(page), "this map"));
            }

            if (walks)
            {
                items.Add(Item("Stop walking", () => Send(";kill go2")));
            }

            items.Add(Item("Find a map or room...", () => ShowFinder(map, PlacementMode.Center)));
            if (map.Opened is not null)
            {
                items.Add(Item("Back to my map", map.Follow));
            }

            if (LichMapStore.PickedFolder is not null)
            {
                items.Add(Item("Stop using the map folder I picked", () => UnpickMaps(map)));
            }
            else if (map.HasNoMaps)
            {
                items.Add(Item("Choose a map folder...", () => _ = PickMapsAsync(map)));
            }

            OpenMenu(at, walks ? [.. items, new Separator(), toggle] : items);
        };

        var back = HudTheme.FlatButton("Back to my map", map.Follow, "hud-choice");
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.VerticalAlignment = VerticalAlignment.Top;
        back.Margin = new Thickness(4);
        back.IsVisible = false;
        map.OpenedChanged += () =>
        {
            back.IsVisible = map.Opened is not null;
            ToolTip.SetTip(back, map.Opened is { } page ? $"Showing {page.Name}" : null);
        };
        var pick = HudTheme.FlatButton("Choose a map folder...", () => _ = PickMapsAsync(map), "hud-choice");
        pick.HorizontalAlignment = HorizontalAlignment.Left;
        pick.VerticalAlignment = VerticalAlignment.Top;
        pick.Margin = new Thickness(6, 24, 6, 0);
        pick.IsVisible = map.HasNoMaps;
        ToolTip.SetTip(pick, "The maps are Lich's. Without Lich, pick a copy of its folder, or one with its data and maps folders in it.");
        map.MapsRead += () => pick.IsVisible = map.HasNoMaps;
        return new Panel { Children = { map, back, pick } };
    }

    private async Task PickMapsAsync(MapView map)
    {
        if (await FilePick.FolderAsync(this, "Choose a folder with Lich's maps") is { } folder)
        {
            await UseMapsAsync(map, folder);
        }
    }

    private async Task UseMapsAsync(MapView map, string folder)
    {
        try
        {
            if (!await LichMapStore.PickAsync(folder))
            {
                Notice(map, $"No maps for this game in {folder}. It needs Lich's map file (map- and a number, .json) in data\\{LichMapStore.Game}, and the pictures in a folder named maps.");
                return;
            }

            map.Reload();
        }
        catch (Exception ex) when (ex is System.IO.IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            Notice(map, $"Those maps could not be used: {ex.Message}");
        }
    }

    private static void UnpickMaps(MapView map)
    {
        try
        {
            LichMapStore.Unpick();
            map.Reload();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Notice(map, $"That did not work: {ex.Message}");
        }
    }

    private Control BuildMapTools()
    {
        Button find = null!;
        find = HudTheme.FlatButton("Find", () => ShowFinder(find, PlacementMode.BottomEdgeAlignedRight));
        ToolTip.SetTip(find, "Open another map, or search for a room");
        Button favorites = null!;
        favorites = HudTheme.FlatButton("Favorites", () => ShowFavorites(favorites));
        ToolTip.SetTip(favorites, "Maps and rooms you come back to");
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { favorites, find } };
    }

    private async void ShowFinder(Control from, PlacementMode place)
    {
        if (_map is not { } map)
        {
            return;
        }

        Flyout flyout = null!;
        var starred = MapFavorites.Load();
        var search = new TextBox { Text = _mapSearch, Watermark = "Map, room, number or tag, such as bank", Margin = new Thickness(0, 0, 0, 6) };
        var list = new ListBox { Classes = { "rows" }, Height = 420, ItemTemplate = new FuncDataTemplate<Found>((found, _) => found is null ? null : FoundRow(found)) };
        var count = new TextBlock { Text = "Loading maps...", Foreground = HudTheme.Muted, FontSize = 13, Margin = new Thickness(0, 6, 0, 0) };
        var body = new DockPanel { Width = 424, Children = { search, count, list } };
        DockPanel.SetDock(search, Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(count, Avalonia.Controls.Dock.Bottom);
        flyout = new Flyout { Placement = place, Content = body, FlyoutPresenterClasses = { "iron" } };
        LichMaps? maps = null;
        search.TextChanged += (_, _) =>
        {
            _mapSearch = search.Text ?? string.Empty;
            Fill();
        };
        search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && list.ItemCount > 0)
            {
                list.SelectedIndex = 0;
                list.ContainerFromIndex(0)?.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && list.ItemCount > 0)
            {
                Open((Found)list.Items[0]!);
                e.Handled = true;
            }
        };
        list.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && list.SelectedItem is Found found)
            {
                Open(found);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        list.Tapped += (_, e) =>
        {
            if ((e.Source as StyledElement)?.DataContext is Found found && e.Source is Visual source && !IsInButton(source))
            {
                Open(found);
            }
        };
        flyout.Opened += (_, _) =>
        {
            search.Focus();
            search.SelectAll();
        };
        flyout.ShowAt(from);
        try
        {
            maps = await LichMapStore.LoadAsync();
        }
        catch (Exception ex) when (ex is System.IO.IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            count.Text = "The maps could not be read.";
            return;
        }

        Fill();

        void Fill()
        {
            if (maps is null)
            {
                return;
            }

            var pages = maps.FindPages(_mapSearch);
            var rooms = maps.FindRooms(_mapSearch, map.ShownImage);
            var rows = pages.Select(page => new Found(page.Name, page.Region.Length > 0 ? page.Region : page.Place, page, null))
                .Concat(rooms.Take(MostRooms).Select(room => new Found($"{room.Title} - {room.Id}", room.Place, null, room)))
                .ToList();
            list.ItemsSource = rows;
            if (rows.Count > 0)
            {
                list.ScrollIntoView(0);
            }

            count.Text = maps.Rooms.Count == 0 ? "No maps found. The Map panel lets you choose a folder."
                : rows.Count == 0 ? "Nothing found."
                : _mapSearch.Trim().Length == 0 ? $"{pages.Count} maps. Type to search rooms too."
                : $"{pages.Count} maps, {rooms.Count:N0} rooms{(rooms.Count > MostRooms ? $", showing the first {MostRooms}" : string.Empty)}";
        }

        void Open(Found found)
        {
            var page = found.Page ?? maps?.PageOf(found.Room?.Spot?.ImagePath);
            if (page is null)
            {
                count.Text = _vm.IsThroughLich ? "No map shows that room, but Walk can still take you there." : "No map shows that room.";
                return;
            }

            flyout.Hide();
            _ = map.OpenAsync(page, found.Room?.Spot);
        }

        Control FoundRow(Found found)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), Height = 24, Background = Brushes.Transparent };
            var name = new TextBlock { Text = found.Name, Foreground = found.Page is not null ? HudTheme.Gold : HudTheme.White, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var detail = new TextBlock { Text = found.Detail, Foreground = HudTheme.Muted, FontSize = 13, MaxWidth = 135, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            ToolTip.SetTip(row, found.Room is { Spot: null } ? $"{found.Name}\nNot on a map" : found.Page is { Place.Length: > 0 } page ? $"{found.Name}\n{page.Place}, {page.Rooms.Count} rooms" : found.Name);
            Grid.SetColumn(detail, 1);
            row.Children.Add(name);
            row.Children.Add(detail);
            var favorite = found.Page is { } own ? MapFavorite.Of(own) : MapFavorite.Of(found.Room!);
            Button star = null!;
            star = HudTheme.FlatButton(string.Empty, () =>
            {
                if (ToggleFavorite(star, favorite) is { } added)
                {
                    Mark(added);
                    starred = MapFavorites.Load();
                }
            });
            Mark(starred.Exists(favorite.IsSameAs));
            Grid.SetColumn(star, 3);
            row.Children.Add(star);
            void Mark(bool on)
            {
                star.Content = on ? "★" : "☆";
                star.Foreground = on ? HudTheme.Gold : HudTheme.Muted;
                ToolTip.SetTip(star, on ? "Remove from favorites" : "Add to favorites");
            }

            if (found.Room is { } room && _vm.IsThroughLich)
            {
                var walk = HudTheme.FlatButton("Walk", () =>
                {
                    flyout.Hide();
                    _vm.TravelTo(room.Id, room.Title);
                }, "hud-choice");
                walk.Margin = new Thickness(8, 1, 0, 1);
                Grid.SetColumn(walk, 2);
                row.Children.Add(walk);
            }

            return row;
        }
    }

    private static bool IsInButton(Visual? part)
    {
        for (; part is not null and not ListBoxItem; part = Avalonia.VisualTree.VisualExtensions.GetVisualParent(part))
        {
            if (part is Button)
            {
                return true;
            }
        }

        return false;
    }
}
