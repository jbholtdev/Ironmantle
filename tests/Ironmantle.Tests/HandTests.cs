using System.Text.Json;
using Ironmantle.Models;

namespace Ironmantle.Tests;

public class HandTests
{
    private static HudSettings From(string json) => JsonSerializer.Deserialize<HudSettings>(json)!.Repair();

    [Fact]
    public void An_empty_hand_readies_and_a_full_one_stows()
    {
        var hands = From("{}");
        Assert.Equal(("stow left", "ready shield"), (hands.LeftHandCommand, hands.LeftEquipCommand));
        Assert.Equal(("stow right", "ready weapon"), (hands.RightHandCommand, hands.RightEquipCommand));
    }

    [Fact]
    public void A_command_from_before_there_were_two_still_works_for_both()
    {
        var hands = From("""{"LeftHandCommand":";toggle left"}""");
        Assert.Equal((";toggle left", ";toggle left"), (hands.LeftHandCommand, hands.LeftEquipCommand));
        Assert.Equal("ready weapon", hands.RightEquipCommand);
    }

    [Fact]
    public void Both_commands_are_kept()
    {
        var hands = From("""{"RightHandCommand":"sheath","RightEquipCommand":"get my sword"}""");
        Assert.Equal(("sheath", "get my sword"), (hands.RightHandCommand, hands.RightEquipCommand));
    }
}
