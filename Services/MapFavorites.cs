using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Ironmantle.Services;

/// <summary>A map or a room to come back to. A map by its picture's file name, a room by Lich's number.</summary>
public sealed record MapFavorite(string Game, string Name, string? Picture = null, long? Room = null)
{
    public bool IsSameAs(MapFavorite other) =>
        Game.Equals(other.Game, StringComparison.OrdinalIgnoreCase) && Room == other.Room && LichMapStore.IsSamePicture(Picture, other.Picture);

    /// <summary>For the game being played: the same number is another room in the other games.</summary>
    public bool IsCurrent => Game.Equals(LichMapStore.Game, StringComparison.OrdinalIgnoreCase);

    public static MapFavorite Of(MapPage page) => new(LichMapStore.Game, page.Name, Path.GetFileName(page.ImagePath));

    public static MapFavorite Of(MapSpot room) => new(LichMapStore.Game, room.Title, Room: room.Id);

    public static MapFavorite Of(MapRoom room) => new(LichMapStore.Game, room.Title, Room: room.Id);
}

/// <summary>Favorite maps and rooms, shared by all characters.</summary>
public static class MapFavorites
{
    private static string FilePath => Path.Combine(AppPaths.Root, "favorites.json");

    /// <summary>Those of every game. Read each time: another window may have added one.</summary>
    public static List<MapFavorite> Load()
    {
        try
        {
            return File.Exists(FilePath) ? Clean(JsonSerializer.Deserialize<List<MapFavorite>>(File.ReadAllText(FilePath))) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    /// <summary>Without whatever is neither a map nor a room.</summary>
    public static List<MapFavorite> Clean(IEnumerable<MapFavorite?>? all) =>
        (all ?? []).OfType<MapFavorite>().Where(one => one is { Game: not null, Name: not null } && one.Room is null != string.IsNullOrEmpty(one.Picture)).ToList();

    public static bool Has(MapFavorite favorite) => Load().Exists(favorite.IsSameAs);

    /// <summary>Adds it, or takes it off if it was there. Says which.</summary>
    public static bool Toggle(MapFavorite favorite)
    {
        var all = Load();
        var added = all.RemoveAll(favorite.IsSameAs) == 0;
        if (added)
        {
            all.Add(favorite);
        }

        Save(all);
        return added;
    }

    public static void Add(IEnumerable<MapFavorite> more)
    {
        var all = Load();
        all.AddRange(more.Where(favorite => !all.Exists(favorite.IsSameAs)).ToList());
        Save(all);
    }

    private static void Save(List<MapFavorite> all) => AppPaths.WriteWhole(FilePath, JsonSerializer.Serialize(all));
}
