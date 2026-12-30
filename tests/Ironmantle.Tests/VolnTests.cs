using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Tests;

public class VolnTests
{
    [Theory]
    [InlineData("Order of Voln: Rank 25", 25)]
    [InlineData("Order of Voln: Rank 1", 1)]
    [InlineData("Order of Voln: Rank 26", null)]
    [InlineData("Guardians of Sunfist: Rank 3", null)]
    public void The_rank_is_in_the_tasks_name(string task, int? rank) => Assert.Equal(rank, Voln.RankIn(task));

    // The wiki's own examples, and Lich's stepcost script for the rest.
    [Theory]
    [InlineData(25, 20, 8_500)]
    [InlineData(6, 11, 1_003)]
    [InlineData(1, 30, 1_600)]
    [InlineData(22, 58, 47_053)]
    [InlineData(25, 100, 152_500)]
    public void A_step_costs_what_the_wiki_says(int rank, int level, int cost) => Assert.Equal(cost, Voln.StepCost(rank, level));

    [Theory]
    [InlineData(15, 10, 10)]
    [InlineData(20, 20, 27)]
    [InlineData(63, 50, 210)]
    [InlineData(75, 80, 400)]
    [InlineData(100, 100, 667)]
    public void A_solo_release_gives_what_the_wiki_says(int level, int undead, int favor) => Assert.Equal(favor, Voln.Alone(level, undead));

    [Fact]
    public void Watching_gives_a_fifth()
    {
        Assert.Equal(8, Voln.Watching(40, 15));
        Assert.Equal(28_232, Voln.Left(47_053, 40));
        Assert.Equal(126, Voln.Kills(28_232, Voln.Alone(58, 58)));
    }

    [Theory]
    [InlineData("You hear a sound like a child weeping as a white glow separates itself from the lesser ghoul's body and rises into the heavens.", "lesser ghoul")]
    [InlineData("You hear a sound like a weeping child as a white glow separates itself from the wraith's body as it rises.", "wraith")]
    [InlineData("A white glow rushes away from you.", null)]
    public void Releases_are_recognized(string line, string? undead) => Assert.Equal(undead, Voln.ReleasedIn(line));

    // The game leaves out the first word of the name in the release line.
    [Theory]
    [InlineData("Citadel guardsman", 56)]
    [InlineData("Citadel herald", 60)]
    [InlineData("bestial swordsman", 62)]
    [InlineData("mage apprentice", 54)]
    [InlineData("waern", 49)]
    [InlineData("wraith", null)]
    [InlineData("nobody", null)]
    public void The_level_is_found_from_the_short_name(string released, int? level) => Assert.Equal(level, ArtLibrary.UndeadLevel(released, []));

    [Fact]
    public void The_room_tells_which_undead_it_was()
    {
        Assert.Equal(63, ArtLibrary.UndeadLevel("wraith", [new Foe("1", "mist wraith", "", false, false), new Foe("2", "wind wraith", "dead", false, false)]));
        Assert.Equal(56, ArtLibrary.UndeadLevel("Citadel guardsman", [new Foe("1", "decaying Citadel guardsman", "dead", false, false)]));
    }

    [Fact]
    public void An_unknown_undead_does_not_keep_the_level_of_the_last_hunt()
    {
        var pace = new VolnPace();
        pace.Release(49, 58, 1);
        pace.Release(null, 58, 1);
        Assert.Null(pace.Undead);
    }

    // The wiki's text. The one for 90% in River's Rest was also seen in the game.
    [Theory]
    [InlineData(0, "After a few moments of prayer and reflection you see a vision of a flower that has not yet begun to open.")]
    [InlineData(10, "After a few moments of prayer and reflection you see a vision of a baby eagle barely hatched from its egg.")]
    [InlineData(20, "After a few moments of prayer and reflection you see a vision of a butterfly drying its wings on a leaf.")]
    [InlineData(30, "After a few moments of prayer and reflection you see a vision of the headwaters of a mighty river. Here it has joined with several other streams and is growing quickly.")]
    [InlineData(40, "After a few moments of prayer and reflection you see a vision of a weaver on a loom, nearly half way in the creation of an intricate tapestry.")]
    [InlineData(50, "After a few moments of prayer and reflection you see a brief vision of twin bowls of wine. You reach out and empty the contents of one into the other filling it up. You have a sudden desire to fill up the empty bowl too.")]
    [InlineData(60, "After a few moments of prayer and reflection you see a vision of a hiker as he clears the peak of a hill and begins to descend the other side.")]
    [InlineData(70, "After a few moments of prayer and reflection you see a vision of a lute, finely crafted, but missing a third of its strings.")]
    [InlineData(80, "After a few moments of prayer and reflection you see a vision of a rainbow forming as a thunder storm begins to abate.")]
    [InlineData(90, "After a few moments of prayer and reflection you see a vision of a path as it winds its way through a forest and to the edge of a clear pool. You have a sudden desire to jump in but cannot.")]
    [InlineData(100, "After a few moments of prayer and reflection you see a vision of a pool of clear water. You dive in and swim to the bottom where you find a gold coin engraved with the image of Voln. An overwhelming feeling makes you realize that you are indeed ready to take the next step along the Path to Enlightenment.")]
    [InlineData(0, "After a few moments of prayer and reflection, you see a vision of a monastery built of riverstone and timber and a messenger running to approach the nearest monk.   The messenger exclaims, \"A call has gone out from Nydds.  The Order is needed in the South!  Make fast your preparations to begin.  Lord Voln calls!\"")]
    [InlineData(10, "After a few moments of prayer and reflection, you see a vision of a Grandmaster walking before an assembly of monks outfitted for war and travel.  He blesses each monk separately before saying, \"Now is the time to heed Lord Voln's call.  Go forth, do good, and know Torre awaits your return.\"")]
    [InlineData(20, "After a few moments of prayer and reflection, you see a vision of a column of monks marching over a hill, under banners of blue and gold and black and white.  In the distance behind them, a great river stretches toward a brilliant shining sea and at its mouth, a turtle-egg shaped island.")]
    [InlineData(30, "After a few moments of prayer and reflection, you see a vision of a company of dust-covered monks sitting around campfires.  Traveling equipment lies around them, and you hear talk of Selanthia and Tamzyrr.  One subdued voice says, \"It's not too late to turn back.\"")]
    [InlineData(40, "After a few moments of prayer and reflection, you see a vision of a single monk standing atop a hill at the edge of a road, gazing at a great stone city with a mountain peak looming behind it.  Merchant caravans pass her on the road, and another monk appears at her side saying, \"The center of it all, and we must pass it, nearly halfway to Elstreth.\"")]
    [InlineData(50, "After a few moments of prayer and reflection, you see a vision of a company of monks marching, surrounded by dry heat and hot dust.  Word passes up and down the column of Chastonia reached and Aldora not far ahead.  One monk quips, \"Lets hope the next half of this journey has better rations than the last.\"")]
    [InlineData(60, "After a few moments of prayer and reflection, you see a vision of a column of monks standing on the side of a road allowing caravans of merchants and refugees to pass them by.  Murmurs pass through the column of a battle at an Aldoran town known as Tyllan, and the monks gaze determinedly to the south.")]
    [InlineData(70, "After a few moments of prayer and reflection, you see a vision of a band of monks silhouetted against the radiant sky at sunset, and beyond them, columns of black smoke rise from unseen sources.  A voice whispers softly, \"It's begun, we are nearly there!\"")]
    [InlineData(80, "After a few moments of prayer and reflection, you see a vision of a company of monks marching quickly down a road.  Several pointing ahead, others slinging shields onto their arms, and some beginning to chant spells through ragged breaths of exertion.  Someone shouts, \"Rally!  We're almost there!\"")]
    [InlineData(90, "After a few moments of prayer and reflection, you see a vision of a great walled city and a host of undead moving swiftly towards it.  On the opposite side of the city, you see a column of monks under banners of blue and gold and black and white, racing to intercept the undead, their journey nearly complete.")]
    [InlineData(100, "After a few moments of prayer and reflection, you see a vision of an undead host charging across a plain before the gates of a great walled city.  Directly before them stands a company of monks underneath flowing banners of blue and gold and black and white.  They gaze stoically toward the undead until a voice from high above upon the city wall shouts, \"Are you Torre?  Have you arrived at last?\"  Their eyes narrow with accompanying confident expressions, and a single monk quietly says, \"Aye,\" which is followed by the crushing sound of metal upon metal.")]
    [InlineData(null, "You kneel down and begin your prayers.")]
    [InlineData(null, "Alice says, \"a pool of clear water\"")]
    public void A_vision_tells_how_far_along_you_are(int? percent, string line) => Assert.Equal(percent, Voln.VisionIn(line));

    // Level 58 at rank 22: the step costs 47,053, and a level 55 undead is worth 213.
    private static VolnPace At(int percent, int rank = 22)
    {
        var pace = new VolnPace();
        pace.Tell(rank, percent, 58);
        return pace;
    }

    private static void Release(VolnPace pace, int times, int people = 1)
    {
        for (var i = 0; i < times; i++)
        {
            pace.Release(55, 58, people);
        }
    }

    [Fact]
    public void Each_release_moves_the_bar()
    {
        var pace = At(40);
        Assert.Equal(40, pace.Now(58));
        Release(pace, 100);
        Assert.Equal(40 + (21_300 * 100.0 / 47_053), pace.Now(58), 6);
        Assert.Equal(100, pace.Since);
    }

    [Fact]
    public void Only_the_game_or_a_vision_says_it_is_done()
    {
        var pace = At(90);
        Release(pace, 100);
        Assert.Equal(99, pace.Now(58));
        pace.Tell(22, 100, 58);
        Assert.Equal(100, pace.Now(58));

        // Between this step and the next nothing counts.
        Release(pace, 5);
        Assert.Equal(0, pace.Since);
    }

    [Fact]
    public void A_new_step_starts_at_exactly_nothing()
    {
        var pace = At(100);
        pace.Tell(23, 0, 58);
        Assert.Equal((23, 0.0, true, 0), (pace.Rank, pace.Now(58), pace.Exact, pace.Since));
        Release(pace, 10);
        Assert.Equal(2_130 * 100.0 / Voln.StepCost(23, 58), pace.Now(58), 6);

        // Somebody we never saw before can be anywhere in the first tenth.
        Assert.False(At(0).Exact);
    }

    [Fact]
    public void A_login_that_agrees_keeps_the_count()
    {
        var pace = At(40);
        Release(pace, 30);
        var before = pace.Now(58);
        pace.Tell(22, 50, 58);
        Assert.Equal((before, 30, 50), (pace.Now(58), pace.Since, pace.Percent));
    }

    [Theory]
    [InlineData(80, 80)]
    [InlineData(40, 49.9)]
    public void A_login_that_does_not_agree_wins(int told, double now)
    {
        var pace = At(40);
        Release(pace, 60);
        pace.Tell(22, told, 58);
        Assert.Equal(now, pace.Now(58), 6);
        Assert.Equal(0, pace.Since);
    }

    [Fact]
    public void It_learns_your_part_in_a_group()
    {
        var pace = At(100, 21);
        pace.Tell(22, 0, 58);
        Release(pace, 100, people: 2);
        Assert.Equal(10_650 * 100.0 / 47_053, pace.Now(58), 6);

        // It was at least 40%, so more than half was yours.
        pace.Tell(22, 40, 58);
        Assert.Equal(0.4 * 47_053 / 21_300, pace.Share!.Value, 6);

        // And here at most 50%, though ours said more.
        Release(pace, 100, people: 2);
        pace.Tell(22, 40, 58);
        Assert.Equal(0.1 * 47_053 / 21_300, pace.Share!.Value, 6);
    }

    [Fact]
    public void In_a_big_group_a_release_gives_a_fifth_at_least()
    {
        var pace = At(40);
        Release(pace, 10, people: 9);
        Assert.Equal(40 + (426 * 100.0 / 47_053), pace.Now(58), 6);
    }

    [Fact]
    public void A_new_level_makes_the_same_favor_less_of_the_step()
    {
        var pace = At(40);
        Assert.Equal(40.0 * 47_053 / Voln.StepCost(22, 59), pace.Now(59), 6);
        pace.Tell(22, 30, 59);
        Assert.Equal(30, pace.Percent);
        Assert.Null(pace.Share);
    }

    [Fact]
    public void The_number_can_come_before_your_level()
    {
        var pace = new VolnPace();
        pace.Tell(22, 40, null);
        Assert.Equal(40, pace.Now(null));
        Assert.Equal(40, pace.Now(58));
        Release(pace, 100);
        Assert.InRange(pace.Now(58), 85, 86);
        pace.Tell(22, 80, null);
        Assert.InRange(pace.Now(58), 85, 86);
    }

    [Fact]
    public void Settings_from_before_go_on_from_their_number()
    {
        var pace = System.Text.Json.JsonSerializer.Deserialize<VolnPace>("""{"Rank":22,"Percent":90,"Told":90,"Started":true,"Since":7,"Releases":29,"Tenths":1,"Undead":55}""")!;
        Assert.Equal(90, pace.Now(58));
        Release(pace, 10);
        Assert.InRange(pace.Now(58), 94, 95);
    }

    [Fact]
    public void A_vision_is_not_undone_by_the_games_old_number()
    {
        var pace = At(70);
        Release(pace, 3);
        pace.See(90, 58);
        Assert.Equal((90, 0, 90.0), (pace.Percent, pace.Since, pace.Now(58)));

        pace.Tell(22, 70, 58);
        pace.Tell(22, 80, 58);
        Assert.Equal(90, pace.Percent);

        // A new level makes the step cost more, and a new step starts over.
        pace.Tell(22, 70, 58);
        Assert.Equal(70, pace.Percent);
        pace.Tell(23, 0, 58);
        Assert.Equal((23, 0), (pace.Rank, pace.Percent));
    }

    [Fact]
    public void The_pace_needs_a_few_releases()
    {
        var pace = At(40);
        Release(pace, 4);
        Assert.Null(pace.ToGo(21_300));
        Release(pace, 1);
        Assert.Equal(100, pace.ToGo(21_300));
    }
}
