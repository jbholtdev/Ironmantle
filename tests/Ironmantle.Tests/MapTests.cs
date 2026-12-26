using Avalonia.Headless.XUnit;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Tests;

public class MapTests
{
    private static string Database(string title) => $$"""[{"id":1,"title":["[{{title}}]"],"location":false,"uid":[7001]}]""";

    [AvaloniaTheory]
    [InlineData("GS3", "GSIV")]
    [InlineData("GS4", "GSIV")]
    [InlineData("GSX", "GSPlat")]
    [InlineData("GS4X", "GSPlat")]
    [InlineData("GSF", "GSF")]
    [InlineData("gst", "GST")]
    public void Folders_are_the_ones_Lich_uses(string instance, string folder) => Assert.Equal(folder, LichMapStore.FolderFor(instance));

    [AvaloniaTheory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData(@"..\GST")]
    [InlineData("C:")]
    [InlineData("GST\n")]
    public void Anything_that_is_not_a_games_code_is_ignored(string instance) => Assert.Null(LichMapStore.FolderFor(instance));

    [AvaloniaFact]
    public async Task Each_game_has_its_own_map()
    {
        var lich = Setup.Folder("lich");
        Setup.Write(lich, "data/GSIV/map-1000000001.json", Database("Town Square"));
        Setup.Write(lich, "data/GSF/map-1000000001.json", Database("Shattered Square"));

        Assert.Equal("Town Square", (await LichMapStore.ReadAsync(lich, "GSIV")).Rooms.Single().Title);
        Assert.Equal("Shattered Square", (await LichMapStore.ReadAsync(lich, "GSF")).Rooms.Single().Title);
        Assert.Empty((await LichMapStore.ReadAsync(lich, "GST")).Rooms);
    }

    [AvaloniaFact]
    public async Task The_number_in_the_name_decides_which_file_is_newest_not_its_date()
    {
        var lich = Setup.Folder("lich");
        Setup.Write(lich, "data/GSIV/map-1000000001.json", Database("Old"));
        Setup.Write(lich, "data/GSIV/map-1000000002.json", Database("New"));
        Setup.Write(lich, "data/GSIV/map-9999999999-copy.json", Database("Copy"));
        File.SetLastWriteTimeUtc(Path.Combine(lich, "data", "GSIV", "map-1000000002.json"), DateTime.UtcNow.AddDays(-30));

        Assert.Equal("New", (await LichMapStore.ReadAsync(lich, "GSIV")).Rooms.Single().Title);
    }

    [AvaloniaFact]
    public async Task The_game_itself_says_which_map_to_use()
    {
        var reader = new GameStreamReader(new GameState());
        reader.GameNamed += LichMapStore.Use;
        try
        {
            var before = await LichMapStore.LoadAsync();
            reader.Feed("<settingsInfo  client=\"1.0.1.28\" major=\"1\" crc='1' instance='GST'/>\n");

            Assert.Equal("GST", LichMapStore.Game);
            Assert.False(before.IsCurrent);
            Assert.Equal("GST", (await LichMapStore.LoadAsync()).Game);
        }
        finally
        {
            LichMapStore.Use("GS4");
        }
    }

    [Fact]
    public void A_favorite_map_is_still_found_after_it_was_redrawn()
    {
        var map = new MapFavorite("GSIV", "Moot Hall", "wl-moot_hall-1486755929.png");
        Assert.True(map.IsSameAs(map with { Picture = "wl-moot_hall-1999999999.png" }));
        Assert.False(map.IsSameAs(map with { Picture = "wl-gates-1486755929.png" }));
        Assert.False(map.IsSameAs(map with { Game = "GSPlat" }));
        Assert.False(new MapFavorite("GSIV", "A", Room: 1).IsSameAs(new MapFavorite("GSIV", "A", Room: 2)));
        Assert.Single(MapFavorites.Clean([map, null, new MapFavorite("GSIV", "Neither"), new MapFavorite(null!, "x", Room: 3)]));
    }
}
