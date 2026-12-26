using Ironmantle.Services;

namespace Ironmantle.Tests;

public class CreatureArtTests
{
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
