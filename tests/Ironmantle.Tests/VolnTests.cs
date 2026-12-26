using Ironmantle.Services;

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

    [Fact]
    public void The_pace_is_counted_only_over_whole_tenths()
    {
        var pace = new VolnPace();
        pace.Meter(22, 40);
        Release(pace, 7);
        pace.Meter(22, 50);
        Assert.Null(pace.ToGo());

        Release(pace, 20);
        pace.Meter(22, 60);
        Assert.Equal(80, pace.ToGo());

        Release(pace, 5);
        Assert.Equal(75, pace.ToGo());
        Release(pace, 50);
        Assert.Equal(60, pace.ToGo());
    }

    [Fact]
    public void A_new_step_or_level_starts_the_count_again()
    {
        var pace = new VolnPace();
        pace.Meter(22, 40);
        pace.Meter(22, 50);
        Release(pace, 20);
        pace.Meter(22, 60);
        pace.Meter(22, 50);
        Assert.Null(pace.ToGo());

        pace.Meter(23, 0);
        Assert.Equal((0, false), (pace.Since, pace.Started));
    }

    private static void Release(VolnPace pace, int times)
    {
        for (var i = 0; i < times; i++)
        {
            pace.Release(50);
        }
    }
}
