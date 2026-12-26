using Ironmantle.Services;

namespace Ironmantle.Tests;

public class ExperienceRateTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static DateTime At(double minutes) => Start.AddMinutes(minutes);

    [Fact]
    public void Nothing_is_shown_until_a_minute_has_passed()
    {
        var rate = new ExperienceRate();
        Assert.Null(rate.Now(At(0)));
        Assert.Null(rate.Gained);
        rate.Note(1_000_000, At(0));
        Assert.Equal(0, rate.Gained);
        rate.Note(1_000_050, At(0.5));

        Assert.Null(rate.Now(At(0.9)));
        Assert.Equal(50, rate.Now(At(1)));
    }

    [Fact]
    public void A_steady_pulse_reads_the_same_early_and_late()
    {
        var rate = new ExperienceRate();
        for (var minute = 0; minute <= 45; minute++)
        {
            rate.Note(5_000 + (minute * 80), At(minute));
            if (minute > 0)
            {
                Assert.Equal(80, rate.Now(At(minute)));
            }
        }
    }

    [Fact]
    public void It_falls_to_zero_ten_minutes_after_the_last_gain_but_the_session_remembers()
    {
        var rate = new ExperienceRate();
        rate.Note(100, At(0));
        rate.Note(1_100, At(20));

        Assert.Equal(100, rate.Now(At(25)));
        Assert.Equal(0, rate.Now(At(31)));
        Assert.Equal(1_000, rate.Gained);
        Assert.Equal(25, rate.Session(At(40)));
    }

    [Fact]
    public void A_lower_total_takes_nothing_from_the_session()
    {
        var rate = new ExperienceRate();
        rate.Note(9_000, At(0));
        rate.Note(9_300, At(2));
        rate.Note(500, At(5));
        Assert.Equal(300, rate.Gained);

        rate.Note(900, At(7));
        Assert.Equal(700, rate.Gained);
        Assert.Equal(100, rate.Now(At(7)));
    }
}
