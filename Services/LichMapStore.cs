using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Ironmantle.Services;

/// <summary>Where a room is on its map. Id is Lich's own number for it, which is what go2 takes.</summary>
public sealed record MapSpot(long Id, string Title, string ImagePath, double Left, double Top, double Right, double Bottom);

/// <summary>One map picture. Place is where most of its rooms are.</summary>
public sealed record MapPage(string ImagePath, string Name, string Region, string Place, List<MapSpot> Rooms);

/// <summary>Any room Lich knows. Spot is null when no map shows it; go2 can still walk there.</summary>
public sealed record MapRoom(long Id, string Title, string Place, string[] Tags, MapSpot? Spot);

public sealed class LichMaps
{
    /// <summary>The game these are for.</summary>
    public string Game { get; init; } = string.Empty;

    /// <summary>Read, and for the game being played now.</summary>
    public bool IsCurrent => Rooms.Count > 0 && Game == LichMapStore.Game;

    /// <summary>Rooms with a place on a map, by the game's own room number.</summary>
    public Dictionary<long, MapSpot> ByGameId { get; } = [];

    /// <summary>Lich's number for every room it knows, on a map or not, by the game's own number.</summary>
    public Dictionary<long, long> LichIds { get; } = [];

    /// <summary>Every map, by region and name.</summary>
    public List<MapPage> Pages { get; internal set; } = [];

    public List<MapRoom> Rooms { get; } = [];

    public MapPage? PageOf(string? imagePath) => Pages.Find(page => string.Equals(page.ImagePath, imagePath, StringComparison.OrdinalIgnoreCase));

    /// <summary>Maps whose name or place has every word. All of them for an empty search.</summary>
    public List<MapPage> FindPages(string search)
    {
        var words = Words(search);
        var whole = string.Join(' ', words);
        return Pages.Where(page => words.All(word => Has(page.Name, word) || Has(page.Region, word) || Has(page.Place, word)))
            .OrderByDescending(page => page.Name.Equals(whole, StringComparison.OrdinalIgnoreCase) ? 2 : Has(page.Name, whole) ? 1 : 0)
            .ToList();
    }

    /// <summary>
    /// Rooms by number, by what they are tagged (bank, gemshop, a herb), or by words in their title and
    /// place. Best matches first, and among equals those on the map you are looking at.
    /// </summary>
    public List<MapRoom> FindRooms(string search, string? nearImage)
    {
        var words = Words(search);
        if (words.Length == 0)
        {
            return [];
        }

        var whole = string.Join(' ', words);
        var number = long.TryParse(whole.TrimStart('u', 'U'), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : -1;
        var byGame = number >= 0 ? ByGameId.GetValueOrDefault(number) : null;
        return Rooms.Select(room => (Room: room, Score: Score(room)))
            .Where(found => found.Score > 0)
            .OrderByDescending(found => found.Score)
            .ThenByDescending(found => found.Room.Spot is not null && string.Equals(found.Room.Spot.ImagePath, nearImage, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(found => found.Room.Spot is not null)
            .ThenBy(found => found.Room.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(found => found.Room.Id)
            .Select(found => found.Room)
            .ToList();

        int Score(MapRoom room)
        {
            if (room.Id == number || (byGame is not null && byGame.Id == room.Id))
            {
                return 5;
            }

            if (Array.Exists(room.Tags, tag => tag.Equals(whole, StringComparison.OrdinalIgnoreCase)))
            {
                return 4;
            }

            if (words.All(word => Has(room.Title, word)))
            {
                return room.Title.StartsWith(whole, StringComparison.OrdinalIgnoreCase) ? 3 : 2;
            }

            return words.All(word => Has(room.Title, word) || Has(room.Place, word)) ? 1 : 0;
        }
    }

    private static string[] Words(string search) => search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool Has(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads Lich's own map database and finds its map pictures.</summary>
public static partial class LichMapStore
{
    // What the map makers put in front of a picture's name.
    private static readonly Dictionary<string, string> Regions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["wl"] = "Wehnimer's Landing",
        ["wo"] = "Wehnimer's Landing",
        ["imt"] = "Icemule Trace",
        ["en"] = "Elven Nations",
        ["vo"] = "Solhaven",
        ["ti"] = "Teras Isle",
        ["teras"] = "Teras Isle",
        ["rr"] = "River's Rest",
        ["ifw"] = "Four Winds",
        ["fwi"] = "Four Winds",
        ["kf"] = "Kraken's Fall",
        ["osa"] = "Open Sea",
        ["fest"] = "Festivals",
        ["quest"] = "Quests"
    };

    private static Task<LichMaps>? _loading;

    /// <summary>
    /// The folder in Lich's data for the game being played. Room numbers mean something else in the other
    /// games (Platinum, Shattered, Test), so their maps must not be mixed up.
    /// </summary>
    public static string Game { get; private set; } = "GSIV";

    /// <summary>Takes the game's code, as the login or the game itself gives it.</summary>
    public static void Use(string instance)
    {
        if (FolderFor(instance) is { } game && game != Game)
        {
            Game = game;
            Forget();
        }
    }

    /// <summary>Named as Lich names them. Null for what cannot be a game's code: this ends up in a path.</summary>
    internal static string? FolderFor(string instance) => instance.ToUpperInvariant() switch
    {
        "GS3" or "GS4" => "GSIV",
        "GSX" or "GS4X" => "GSPlat",
        var other => CodeRegex().IsMatch(other) ? other : null
    };

    /// <summary>Reads the database once, on a background thread, the first time a map is shown.</summary>
    public static Task<LichMaps> LoadAsync() => _loading ??= Load(PickedFolder, AppPaths.FindLichRoot(), Game);

    /// <summary>A folder picked by hand goes before Lich's, unless it has nothing for this game.</summary>
    private static Task<LichMaps> Load(string? picked, string? lich, string game) => Task.Run(async () =>
        picked is not null && await ReadAsync(picked, game) is { Rooms.Count: > 0 } maps ? maps : await ReadAsync(lich, game));

    private static string PickedFile => Path.Combine(AppPaths.Root, "map-folder.txt");

    /// <summary>A folder with Lich's map files, for playing without Lich. Null if none was picked or it is gone.</summary>
    public static string? PickedFolder
    {
        get
        {
            try
            {
                return File.Exists(PickedFile) && File.ReadAllText(PickedFile).Trim() is { Length: > 0 } folder && Directory.Exists(folder) ? folder : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    /// <summary>Uses the maps in this folder, or in one of the two it sits in. False, with nothing changed, if there are none for this game.</summary>
    public static async Task<bool> PickAsync(string folder)
    {
        var from = new DirectoryInfo(folder);
        for (var tries = 0; from is not null && tries < 3; tries++, from = from.Parent)
        {
            var root = from.FullName;
            var game = Game;
            var maps = await Task.Run(() => ReadAsync(root, game));
            // The file alone is not enough: in data\GSIV it lies apart from its pictures, which are further up.
            if (maps.Pages.Count > 0)
            {
                AppPaths.WriteWhole(PickedFile, root);
                _loading = game == Game ? Task.FromResult(maps) : null;
                return true;
            }
        }

        return false;
    }

    /// <summary>Back to Lich's own maps.</summary>
    public static void Unpick()
    {
        File.Delete(PickedFile);
        Forget();
    }

    private static readonly EnumerationOptions Quietly = new() { IgnoreInaccessible = true };

    // Lich keeps it in data/GSIV. A copy may have the game's folder alone, or the file by itself, which can only be the main game's.
    private static FileInfo? DatabaseIn(string root, string game) =>
        new[] { Path.Combine(root, "data", game), Path.Combine(root, game), game == "GSIV" ? root : null }
            .Where(Directory.Exists)
            // The number in the name decides, as it does for Lich. A copied or restored file has a new date.
            .Select(folder => new DirectoryInfo(folder!).GetFiles("map-*.json", Quietly).Where(info => DatabaseRegex().IsMatch(info.Name)).MaxBy(info => info.Name, StringComparer.OrdinalIgnoreCase))
            .FirstOrDefault(file => file is not null);

    /// <summary>Has the next look read the database again, after Lich's folder changed.</summary>
    public static void Forget() => _loading = null;

    internal static async Task<LichMaps> ReadAsync(string? root, string game)
    {
        var maps = new LichMaps { Game = game };
        if (root is null || DatabaseIn(root, game) is not { } file)
        {
            return maps;
        }

        var images = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var pages = new Dictionary<string, (List<MapSpot> Rooms, List<string> Places)>(StringComparer.OrdinalIgnoreCase);

        // The same few names come up thousands of times; keep one copy of each.
        var names = new Dictionary<string, string>();
        string Once(string text) => names.TryGetValue(text, out var known) ? known : names[text] = text;

        await using var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        await foreach (var room in JsonSerializer.DeserializeAsyncEnumerable<Room>(stream))
        {
            if (room is null)
            {
                continue;
            }

            var title = room.Titles?.FirstOrDefault()?.Trim('[', ']', ' ') ?? string.Empty;
            var place = room.Location.ValueKind == JsonValueKind.String ? Once(room.Location.GetString()!) : string.Empty;
            foreach (var uid in room.Uids ?? [])
            {
                maps.LichIds.TryAdd(uid, room.Id);
            }

            MapSpot? spot = null;
            if (room.Image is not null && room.Coords is { Length: 4 } box && PathOf(room.Image) is { } path)
            {
                spot = new MapSpot(room.Id, title, path, box[0], box[1], box[2], box[3]);
                if (!pages.TryGetValue(path, out var page))
                {
                    pages[path] = page = ([], []);
                }

                page.Rooms.Add(spot);
                page.Places.Add(place);
                foreach (var uid in room.Uids ?? [])
                {
                    maps.ByGameId.TryAdd(uid, spot);
                }
            }

            if (title.Length > 0)
            {
                var tags = room.Tags?.Where(tag => tag is not null && !tag.StartsWith("meta:", StringComparison.Ordinal)).Select(Once).ToArray() ?? [];
                maps.Rooms.Add(new MapRoom(room.Id, title, place, tags, spot));
            }
        }

        maps.Pages = pages.Select(page => Describe(page.Key, page.Value.Rooms, page.Value.Places))
            .OrderBy(page => page.Region.Length == 0)
            .ThenBy(page => page.Region, StringComparer.OrdinalIgnoreCase)
            .ThenBy(page => page.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return maps;

        string? PathOf(string image)
        {
            if (!images.TryGetValue(image, out var path))
            {
                images[image] = path = new[] { "maps-dark", "maps", string.Empty }
                    .Select(folder => Path.Combine(root, folder, Path.GetFileName(image)))
                    .FirstOrDefault(File.Exists);
            }

            return path;
        }
    }

    /// <summary>The number at the end of a picture's name changes when the map is redrawn.</summary>
    public static bool IsSamePicture(string? one, string? other) =>
        string.Equals(StampRegex().Replace(Path.GetFileNameWithoutExtension(one) ?? string.Empty, string.Empty), StampRegex().Replace(Path.GetFileNameWithoutExtension(other) ?? string.Empty, string.Empty), StringComparison.OrdinalIgnoreCase);

    /// <summary>"wl-moot_hall-1486755929.png" is Moot Hall, in Wehnimer's Landing.</summary>
    private static MapPage Describe(string path, List<MapSpot> rooms, List<string> places)
    {
        var name = StampRegex().Replace(Path.GetFileNameWithoutExtension(path), string.Empty);
        var region = string.Empty;
        var dash = name.IndexOfAny(['-', '_']);
        if (dash > 0 && dash < name.Length - 1 && Regions.TryGetValue(name[..dash], out var known))
        {
            region = known;
            name = name[(dash + 1)..];
        }

        name = string.Join(' ', name.Split(['-', '_', ' '], StringSplitOptions.RemoveEmptyEntries).Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
        var place = places.Where(place => place.Length > 0).GroupBy(place => place).MaxBy(group => group.Count())?.Key ?? string.Empty;
        return new MapPage(path, name.Length > 0 ? name : Path.GetFileName(path), region, place, rooms);
    }

    private sealed class Room
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }

        [JsonPropertyName("title")]
        public string[]? Titles { get; set; }

        /// <summary>A name, or false when Lich checked and found none.</summary>
        [JsonPropertyName("location")]
        public JsonElement Location { get; set; }

        [JsonPropertyName("tags")]
        public string[]? Tags { get; set; }

        [JsonPropertyName("image")]
        public string? Image { get; set; }

        [JsonPropertyName("image_coords")]
        public double[]? Coords { get; set; }

        [JsonPropertyName("uid")]
        public long[]? Uids { get; set; }
    }

    [GeneratedRegex(@"^map-\d+\.json\z", RegexOptions.IgnoreCase)]
    private static partial Regex DatabaseRegex();

    [GeneratedRegex(@"^[A-Z0-9]{2,8}\z")]
    private static partial Regex CodeRegex();

    [GeneratedRegex(@"-\d{6,}$")]
    private static partial Regex StampRegex();
}
