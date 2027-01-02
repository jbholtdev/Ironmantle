using Avalonia.Headless.XUnit;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Tests;

public class AssistTests
{
    private static readonly DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static GroupMember Who(string name, string states = "", string mana = "100/100", params int[] spells) => new()
    {
        Name = name,
        RoomId = "1",
        ManaText = mana,
        Indicators = [.. states.Split(' ', StringSplitOptions.RemoveEmptyEntries)],
        Spells = [.. spells],
        Assists = true
    };

    private static string Plan(AssistSettings settings, GroupMember[] team, Dictionary<(string, AssistKind), AssistTry>? tried = null, GroupMember[]? guests = null)
    {
        settings.On = true;
        return string.Join(", ", AssistPlanner.Plan(settings, team, [.. team, .. guests ?? []], tried ?? [], Now).Select(move => $"{move.Helper} {move.Kind} {move.Patient}".Trim()));
    }

    [Fact]
    public void Nobody_helps_until_it_is_switched_on() =>
        Assert.Empty(AssistPlanner.Plan(new AssistSettings(), [Who("Ann")], [Who("Bob", "PRONE")], new Dictionary<(string, AssistKind), AssistTry>(), Now));

    [Fact]
    public void One_standing_character_pulls_up_one_who_is_down()
    {
        Assert.Equal("Ann Pull Bob", Plan(new(), [Who("Ann"), Who("Bob", "PRONE"), Who("Cid")]));
        Assert.Equal("Ann Pull Bob", Plan(new(), [Who("Ann"), Who("Bob", "SITTING")]));
        Assert.Equal("", Plan(new(), [Who("Ann", "SITTING"), Who("Bob", "PRONE")]));
        Assert.Equal("Ann Pull Dee", Plan(new(), [Who("Ann")], guests: [Who("Dee", "PRONE")]));
    }

    [Fact]
    public void Kneeling_is_left_alone_unless_ticked()
    {
        Assert.Equal("", Plan(new(), [Who("Ann"), Who("Bob", "KNEELING")]));
        Assert.Equal("Ann Pull Bob", Plan(new() { PullKneeling = true }, [Who("Ann"), Who("Bob", "KNEELING")]));
    }

    [Theory]
    [InlineData("STUNNED", 108, "Unstun")]
    [InlineData("WEBBED", 209, "Unweb")]
    [InlineData("POISONED", 114, "Unpoison")]
    [InlineData("DISEASED", 113, "Undisease")]
    [InlineData(GroupState.Overexerted, 1107, "Surge")]
    public void Whoever_knows_the_cure_casts_it(string state, int spell, string kind)
    {
        Assert.Equal($"Cid {kind} Bob", Plan(new(), [Who("Ann"), Who("Bob", state), Who("Cid", "", "50/50", spell)]));
        Assert.Equal("", Plan(new(), [Who("Bob", state), Who("Cid", "", "2/50", spell)]));
        Assert.Equal("", Plan(new(), [Who("Bob", state), Who("Cid", "", "50/50", spell) with { Preparing = "Fire Spirit" }]));
    }

    [Fact]
    public void A_stunned_character_is_not_pulled_and_cannot_help()
    {
        Assert.Equal("", Plan(new(), [Who("Ann"), Who("Bob", "STUNNED PRONE")]));
        Assert.Equal("", Plan(new(), [Who("Ann", "STUNNED"), Who("Bob", "PRONE")]));
    }

    [Fact]
    public void Those_who_are_excluded_busy_hidden_or_elsewhere_do_not_help()
    {
        var bob = Who("Bob", "PRONE");
        Assert.Equal("", Plan(new(), [Who("Ann") with { Assists = false }, bob]));
        Assert.Equal("", Plan(new(), [Who("Ann") with { RoundtimeEnds = Now.AddSeconds(2) }, bob]));
        Assert.Equal("", Plan(new(), [Who("Ann") with { CastEnds = Now.AddSeconds(2) }, bob]));
        Assert.Equal("", Plan(new(), [Who("Ann", "HIDDEN"), bob]));
        Assert.Equal("", Plan(new(), [Who("Ann") with { RoomId = "2" }, bob]));
        Assert.Equal("Ann Pull Bob", Plan(new(), [Who("Ann"), bob with { Assists = false }]));
    }

    [Fact]
    public void The_same_help_waits_and_then_somebody_else_goes()
    {
        GroupMember[] team = [Who("Ann"), Who("Bob", "PRONE"), Who("Cid")];
        AssistTry At(int seconds, int times = 1) => new("Ann", Now.AddSeconds(seconds), times);
        Assert.Equal("", Plan(new(), team, new() { [("Bob", AssistKind.Pull)] = At(5) }));
        Assert.Equal("Cid Pull Bob", Plan(new(), team, new() { [("Bob", AssistKind.Pull)] = At(-1) }));
        Assert.Equal("Eve Surge Bob", Plan(new(), [.. team, Who("Eve", "", "50/50", 1107)], new() { [("Bob", AssistKind.Pull)] = At(5, 2) }));
    }

    [Fact]
    public void A_half_second_wait_expires_at_500_milliseconds_if_the_helper_is_free()
    {
        var settings = new AssistSettings { On = true, Wait = 0.5 };
        var helper = Who("Mera");
        var patient = Who("Tirlen", "PRONE");
        var until = Now + AssistPlanner.Rest(settings, AssistKind.Pull, 1, isGuest: false);
        Assert.Equal(Now.AddMilliseconds(500), until);
        var tried = new Dictionary<(string, AssistKind), AssistTry> { [(patient.Name, AssistKind.Pull)] = new(helper.Name, until, 1) };
        Assert.Empty(AssistPlanner.Plan(settings, [helper], [patient], tried, until.AddTicks(-1)));
        Assert.Equal(AssistKind.Pull, Assert.Single(AssistPlanner.Plan(settings, [helper], [patient], tried, until)).Kind);
        Assert.Empty(AssistPlanner.Plan(settings, [helper with { RoundtimeEnds = until.AddSeconds(1) }], [patient], tried, until));
        Assert.Empty(AssistPlanner.Plan(settings, [helper with { CastEnds = until.AddSeconds(1) }], [patient], tried, until));
    }

    [Fact]
    public void A_short_retry_wait_keeps_the_other_timing_rules()
    {
        var settings = new AssistSettings { Wait = 0.5 };
        double Seconds(AssistKind kind, int times = 1, bool guest = false) => AssistPlanner.Rest(settings, kind, times, guest).TotalSeconds;

        Assert.Equal(1, AssistPlanner.Delay(AssistKind.Pull).TotalSeconds);
        Assert.Equal(0.25, AssistPlanner.Delay(AssistKind.Unstun).TotalSeconds);
        Assert.Equal(30, Seconds(AssistKind.Rally));
        Assert.Equal(11, Seconds(AssistKind.Surge));
        Assert.Equal(0.5, Seconds(AssistKind.Unstun, 3));
        Assert.Equal(0.5, Seconds(AssistKind.Unstun, 4));
        Assert.Equal(1, Seconds(AssistKind.Unstun, 1, guest: true));
        Assert.Equal(2, Seconds(AssistKind.Pull, 2, guest: true));
        settings.Wait = 7.25;
        Assert.Equal(4, Seconds(AssistKind.Unweb, 3));
        Assert.Equal(7.25, Seconds(AssistKind.Unweb, 4));
        Assert.Equal(300, Seconds(AssistKind.Pull, 8, guest: true));
    }

    [Fact]
    public void Each_helper_does_one_thing_at_a_time() =>
        Assert.Equal("Cid Unstun Ann, Dee Pull Bob", Plan(new(), [Who("Ann", "STUNNED"), Who("Bob", "PRONE"), Who("Cid", "", "50/50", 108), Who("Dee")]));

    [Fact]
    public void One_helper_pulls_everybody_up_without_long_rests()
    {
        GroupMember After(string kind, int milliseconds) => Who("Ann", "", "50/50", 108) with { Help = new("Bob", kind, Now.AddMilliseconds(-milliseconds), Now.AddSeconds(10)) };
        var cid = Who("Cid", "PRONE");
        Assert.Equal("", Plan(new(), [After("Pull", 100), cid]));
        Assert.Equal("Ann Pull Cid", Plan(new(), [After("Pull", 400), cid]));
        Assert.Equal("", Plan(new(), [After("Unstun", 400), cid]));
    }

    [Theory]
    [InlineData(AssistKind.Unstun)]
    [InlineData(AssistKind.Unweb)]
    [InlineData(AssistKind.Unpoison)]
    [InlineData(AssistKind.Undisease)]
    public void Cures_come_fast_and_are_repeated_three_times(AssistKind kind)
    {
        Assert.True(AssistPlanner.Delay(kind) < AssistPlanner.Delay(AssistKind.Pull));
        Assert.Equal([4, 4, 4, 10], Enumerable.Range(1, 4).Select(times => AssistPlanner.Rest(new(), kind, times, isGuest: false).TotalSeconds));
        Assert.Equal(20, AssistPlanner.Rest(new(), kind, 1, isGuest: true).TotalSeconds);
    }

    [Fact]
    public void Trouble_counts_even_while_nobody_can_help()
    {
        GroupMember[] down = [Who("Ann", "PRONE"), Who("Bob", "SITTING"), Who("Cid", "KNEELING")];
        Assert.Equal([("Ann", AssistKind.Pull), ("Bob", AssistKind.Pull)], AssistPlanner.Troubles(new(), down, new Dictionary<(string, AssistKind), AssistTry>()));
        Assert.Equal(
            [("Ann", AssistKind.Pull), ("Ann", AssistKind.Surge)],
            AssistPlanner.Troubles(new(), [down[0]], new Dictionary<(string, AssistKind), AssistTry> { [("Ann", AssistKind.Pull)] = new("Bob", Now, 2) }));
    }

    [Fact]
    public void Rally_is_off_by_default_and_saved_for_when_it_pays()
    {
        var bard = Who("Bard", "", "90/90", 1040);
        var cleric = Who("Cleric", "", "90/90", 108);
        GroupMember[] one = [bard, cleric, Who("Ann", "STUNNED")];
        GroupMember[] two = [bard, cleric, Who("Ann", "STUNNED"), Who("Bob", "WEBBED")];
        Assert.Equal("Cleric Unstun Ann", Plan(new(), two));
        Assert.Equal("Cleric Unstun Ann", Plan(new() { Rally = true }, one));
        Assert.Equal("Bard Rally", Plan(new() { Rally = true }, [bard, Who("Ann", "STUNNED")]));
        Assert.Equal("Bard Rally", Plan(new() { Rally = true }, two));
        Assert.Equal("Cleric Unstun Ann", Plan(new() { Rally = true }, two, new() { [("", AssistKind.Rally)] = new("Bard", Now.AddSeconds(20), 1) }));
    }

    [Theory]
    [InlineData("Bob tried to hold your hand, but your group status is closed.  Click GROUP OPEN to let him hold your hand.", "Bob")]
    [InlineData("Ann tried to join your group, but your group status is closed.  Click GROUP OPEN to let her join you.", "Ann")]
    [InlineData("Ann says, \"Bob tried to join your group, but your group status is closed.\"", null)]
    [InlineData("Your group status is now closed.", null)]
    public void Those_turned_away_from_a_closed_group_are_seen(string line, string? name) => Assert.Equal(name, MainWindowViewModel.TurnedAway(line));

    [AvaloniaFact]
    public void Only_those_in_an_im_group_with_you_are_let_in()
    {
        using var vm = new MainWindowViewModel([]);
        SavedGroups.Change(null, "openers", "Ann", true);
        SavedGroups.Change(null, "openers", "Bob", true);
        SavedGroups.Change(null, "others", "Eve", true);
        try
        {
            Assert.True(vm.IsInImGroup("Ann", "bob"));
            Assert.False(vm.IsInImGroup("Ann", "Eve"));
            Assert.False(vm.IsInImGroup("Ann", "Stranger"));
        }
        finally
        {
            SavedGroups.Change(null, "openers", "Ann", false);
            SavedGroups.Change(null, "openers", "Bob", false);
            SavedGroups.Change(null, "others", "Eve", false);
        }
    }

    [Fact]
    public void The_dead_are_left_alone() =>
        Assert.Equal("", Plan(new() { Rally = true, PullKneeling = true }, [Who("Ann", "", "90/90", 108, 1040, 1107), Who("Bob", "DEAD PRONE STUNNED")]));

    [Fact]
    public void People_without_an_Ironmantle_are_tried_less_and_less_often()
    {
        var rest = Enumerable.Range(1, 8).Select(times => AssistPlanner.Rest(new(), AssistKind.Pull, times, isGuest: true).TotalSeconds).ToList();
        Assert.Equal(20, rest[0]);
        Assert.Equal(300, rest[^1]);
        Assert.Equal(10, AssistPlanner.Rest(new(), AssistKind.Pull, 5, isGuest: false).TotalSeconds);
    }

    [AvaloniaFact]
    public void The_room_says_how_everyone_is()
    {
        var state = new GameState();
        new GameStreamReader(state).Feed(
            "<component id='room players'>Also here: <a exist=\"-1\" noun=\"Ann\">Lady Ann</a> who is sitting, the body of <a exist=\"-2\" noun=\"Bob\">Bob</a> who is lying down, " +
            "a stunned <a exist=\"-3\" noun=\"Cid\">Cid</a> (kneeling), <a exist=\"-4\" noun=\"Dee\">Dee</a> and <a exist=\"-5\" noun=\"Eve\">Eve</a> who is sleeping.</component>\n");

        Assert.Equal(
            ["Ann -1 SITTING", "Bob -2 DEAD,PRONE", "Cid -3 STUNNED,KNEELING", "Dee -4 ", "Eve -5 SLEEPING,PRONE"],
            RoomPeople.Read(state.RoomParts["players"]).Select(person => $"{person.Name} {person.Id} {string.Join(',', person.States)}"));
    }

    [AvaloniaFact]
    public void Known_spells_are_read_and_replaced()
    {
        var state = new GameState();
        var reader = new GameStreamReader(state);
        reader.Feed("<clearStream id=\"Spells\"/><stream id=\"Spells\">Minor Spirit\n  <a exist=\"9\" noun=\"108\">Stun Relief</a>\n  <a exist=\"9\" noun=\"114\">Unpoison</a>\n</stream><a noun=\"5\">x</a>\n");
        Assert.Equal([108, 114], state.KnownSpells.Order());
        reader.Feed("<clearStream id=\"Spells\"/><stream id=\"Spells\"><a noun=\"108\">Stun Relief</a></stream>\n");
        Assert.Equal([108], state.KnownSpells);
    }
}
