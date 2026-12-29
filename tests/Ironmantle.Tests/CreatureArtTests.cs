using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Tests;

public class CreatureArtTests
{
    [Fact]
    public void Every_spell_and_flare_picture_is_there_and_used()
    {
        // The real Library beside the tests, not the empty one they run with.
        var library = Path.Combine(SourceFolder(), "..", "..", "Library");
        string[] Names(string folder) => Directory.GetFiles(Path.Combine(library, folder), "*.png").Select(file => Path.GetFileNameWithoutExtension(file)).Order(StringComparer.Ordinal).ToArray();
        IEnumerable<string> Listed(string file, string field)
        {
            using var list = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(library, file)));
            return list.RootElement.EnumerateArray().Select(item => item.GetProperty(field).ToString()).ToList();
        }

        Assert.Equal(Listed("Spells/spells.json", "id").Concat([ArtLibrary.AnySpell, "bind", "vines"]).Distinct().Order(StringComparer.Ordinal), Names("Spells"));
        Assert.Equal(Listed("Flares/triggers.json", "effect").Distinct().Order(StringComparer.Ordinal), Names("Flares"));
    }

    private static string SourceFolder([System.Runtime.CompilerServices.CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;

    [Fact]
    public void Every_creature_keeps_its_own_picture_and_flare_when_names_overlap()
    {
        var folder = Path.Combine(SourceFolder(), "..", "..", "Library", "Creatures");
        using var index = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "creatures.json")));
        var state = new GameState();
        var battle = new BattleReader(state);
        foreach (var row in index.RootElement.EnumerateArray())
        {
            var id = row.GetProperty("id").GetString()!;
            var name = row.GetProperty("name").GetString()!;
            state.Creatures.Add(new Foe(id, name, "", false, false));
            foreach (var pose in new[] { "idle", "attack", "prone" })
                Assert.True(File.Exists(Path.Combine(folder, "creatures", id, pose + ".png")), $"{id}/{pose}");
        }
        foreach (var foe in state.Creatures)
        {
            var name = $"a seasoned {foe.Name}";
            Assert.Equal(foe.Id, ArtLibrary.FindCreature(name)?.Id);
            Assert.Equal(foe.Id, battle.FlareFoe(name));
        }
    }

    [Fact]
    public void An_unlinked_flare_does_not_guess_between_identical_foes()
    {
        var state = new GameState();
        var battle = new BattleReader(state);
        state.Creatures.Add(new Foe("1", "kobold", "", false, false));
        state.Creatures.Add(new Foe("2", "big ugly kobold", "", false, false));
        Assert.Equal("2", battle.FlareFoe("the BIG UGLY KOBOLD"));
        state.Creatures.Add(new Foe("3", "big ugly kobold", "", false, false));
        Assert.Null(battle.FlareFoe("the big ugly kobold"));
        Assert.Null(battle.FlareFoe("the pseudokobold"));
        Assert.Equal("1", battle.FlareFoe("the kobold"));
    }

    [Fact]
    public void A_spell_without_a_picture_gets_the_one_for_any_spell() =>
        Assert.Equal(ArtLibrary.AnySpell, ArtLibrary.EffectOf(new SpellEntry(99999, "New Spell", "", "fire")));

    [Theory]
    [InlineData("a half-krolvin marauder", "half_krolvin_marauder")]
    [InlineData("halfling highwayman", "halfling_highwayman")]
    [InlineData("seasoned half-elven highwayman", "half_elven_highwayman")]
    [InlineData("seasoned gnoll thief", "gnoll_thief")]
    [InlineData("shan rogue", "shan_rogue")]
    [InlineData("weathered Grimswarm orc hunter", "grimswarm_orc_hunter")]
    public void A_specific_picture_wins_over_a_shared_one(string name, string id) =>
        Assert.Equal(id, ArtLibrary.FindCreature(name)?.Id);

    [Fact]
    public void All_bandit_names_have_art()
    {
        string[] races = ["dwarven", "elven", "halfling", "erithian", "human", "giantman", "half-krolvin", "gnomish", "half-elven"];
        string[] jobs = ["thief", "rogue", "bandit", "mugger", "outlaw", "highwayman", "marauder", "brigand", "thug", "robber"];
        foreach (var race in races)
        foreach (var job in jobs)
        {
            Assert.Equal("Humanoid", ArtLibrary.FindCreature($"seasoned {race} {job}")?.Family);
        }
    }

    [Theory]
    [InlineData("mugger", "human_thief")]
    [InlineData("dwarven thug", "human_brigand")]
    [InlineData("halfling robber", "halfling_highwayman")]
    [InlineData("seasoned half-krolvin bandit", "half_krolvin_marauder")]
    [InlineData("battle-scarred Grimswarm orc marauder", "grimswarm_orc_raider")]
    [InlineData("GRIMSWARM ORC WIZARD", "grimswarm_orc_sorceress")]
    [InlineData("a Grimswarm troll mage", "grimswarm_troll_shaman")]
    [InlineData("Grimswarm troll sniper", "grimswarm_troll_ranger")]
    [InlineData("veteran Grimswarm giant healer", "grimswarm_giant_shaman")]
    [InlineData("Grimswarm giant warchief", "grimswarm_giant_skirmisher")]
    [InlineData("Grimswarm warrior", "grimswarm")]
    [InlineData("dark-clad rogue", null)]
    [InlineData("human thief's shield", null)]
    public void Shared_pictures_follow_the_faction_and_role(string name, string? id) =>
        Assert.Equal(id, ArtLibrary.FindCreature(name)?.Id);
}
