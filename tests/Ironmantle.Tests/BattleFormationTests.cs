using Avalonia;
using Ironmantle.Controls;

namespace Ironmantle.Tests;

public class BattleFormationTests
{
    [Theory]
    [InlineData(640, 280)]
    [InlineData(120, 120)]
    [InlineData(960, 180)]
    public void Creatures_match_the_current_party_and_only_their_side_shrinks_in_a_swarm(int width, int height)
    {
        var panel = new Size(width, height);
        var stage = Math.Min(width, height * 3.2);
        var natural = Math.Min(height * 0.62, stage * 0.3);
        var party = Enumerable.Range(1, 9).Select(i => new BattleScene.Actor($"ally{i}") { Ours = true }).ToList();
        var foe = new BattleScene.Actor("golem");
        List<BattleScene.Actor> actors = [];
        void Arrange() => BattleScene.ArrangeFormation(actors, panel, jump: false);

        Arrange();
        actors.AddRange(party);
        Arrange();
        var formation = party.Select(actor => (actor.Size, actor.Slot, actor.Goal)).ToArray();
        var person = party[0].Size;
        Assert.InRange(person, 0.01, natural - 0.01);
        Assert.Equal(width / 2.0 - stage * 0.07, party[^1].Goal.X + party[^1].Slot / 2, 6);

        actors.Add(foe);
        Arrange();
        Assert.Equal(person, foe.Size, 6);
        Assert.Equal(person * 0.85, foe.Slot, 6);
        Assert.Equal(width / 2.0 + stage * 0.28, foe.Goal.X, 6);
        Assert.Equal(foe.Goal, foe.Place);
        var first = foe.Place;

        actors.AddRange(Enumerable.Range(1, 17).Select(i => new BattleScene.Actor($"wolf{i}")));
        Arrange();
        Assert.Equal(formation, party.Select(actor => (actor.Size, actor.Slot, actor.Goal)));
        Assert.Equal(person / 2, foe.Size, 6);
        Assert.Equal(width / 2.0 + stage * 0.07, foe.Goal.X - foe.Slot / 2, 6);
        Assert.NotEqual(foe.Goal, foe.Place);
        Assert.Equal(first, foe.Place);

        actors.RemoveAll(actor => !actor.Ours && actor != foe);
        Arrange();
        Assert.Equal(formation, party.Select(actor => (actor.Size, actor.Slot, actor.Goal)));
        Assert.Equal(person, foe.Size, 6);
        Assert.Equal(first, foe.Goal);

        actors.RemoveAll(actor => actor.Ours && actor != party[0]);
        Arrange();
        Assert.Equal(natural, party[0].Size, 6);
        Assert.Equal(natural, foe.Size, 6);
        actors.Remove(party[0]);
        Arrange();
        Assert.Equal(natural, foe.Size, 6);
    }

    [Fact]
    public void A_smaller_formation_preserves_creature_heights_depth_and_even_spare_space()
    {
        var party = Enumerable.Range(1, 9).Select(i => new BattleScene.Actor($"ally{i}") { Ours = true }).ToList();
        var giant = new BattleScene.Actor("giant") { Entry = new("giant", "sun giant", null, null, "biped", "huge", null, null) };
        var rat = new BattleScene.Actor("rat") { Entry = new("rat", "sun rat", null, null, "quadruped", "tiny", null, null) };
        var guest = new BattleScene.Actor("guest") { Bystander = true };
        BattleScene.ArrangeFormation([.. party, guest, giant, rat], new Size(600, 240), jump: true);

        var person = party[0].Size;
        Assert.Equal(person * 1.45, giant.Size, 6);
        Assert.Equal(person * 0.5 * 0.9, rat.Size, 6);
        Assert.Equal(person * 0.8 * 0.8, guest.Size, 6);
        Assert.Equal(party[0].Place.Y, giant.Place.Y);
        Assert.Equal(party[1].Place.Y, rat.Place.Y);
        Assert.Equal(party[2].Place.Y, guest.Place.Y);
        var spare = giant.Place.X - giant.Slot / 2 - 600 * 0.57;
        Assert.True(spare > 0);
        Assert.Equal(spare, rat.Place.X - giant.Place.X - (giant.Slot + rat.Slot) / 2, 6);
        Assert.Equal(spare, 600 * 0.99 - guest.Place.X - guest.Slot / 2, 6);
    }
}
