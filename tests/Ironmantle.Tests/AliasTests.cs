using Ironmantle.Services;

namespace Ironmantle.Tests;

public class AliasTests
{
    [Fact]
    public void Characters_own_aliases_beat_shared_ones_and_the_longest_trigger_wins()
    {
        Aliases.Put(null, [new Alias("zz", "shared"), new Alias("zz top", "longer")]);
        Aliases.Put("Ann", [new Alias("zz", "own")]);

        Assert.Equal(["own"], Aliases.Expand("Ann", "zz"));
        Assert.Equal(["shared"], Aliases.Expand("Bob", "ZZ"));
        Assert.Equal(["longer"], Aliases.Expand("Ann", "zz top"));
        Assert.Equal(["zzz"], Aliases.Expand("Ann", "zzz"));
    }

    [Fact]
    public void What_follows_the_trigger_is_passed_on()
    {
        Aliases.Put(null, [new Alias("lk", "look"), new Alias("give", @"put \? in bag\rclose bag")]);

        Assert.Equal(["look table"], Aliases.Expand(null, "lk table"));
        Assert.Equal(["put gem in bag", "close bag"], Aliases.Expand(null, "give gem"));
    }

    [Theory]
    [InlineData("!im", "look")]
    [InlineData("!im group", "look")]
    [InlineData("", "look")]
    [InlineData("x", " ")]
    public void Some_aliases_are_not_allowed(string trigger, string commands) => Assert.Null(Aliases.Clean(trigger, commands));
}
