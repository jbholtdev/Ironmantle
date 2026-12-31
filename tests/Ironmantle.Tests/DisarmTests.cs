using Avalonia.Headless.XUnit;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Tests;

public class DisarmTests
{
    private static readonly DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly HeldItem Sword = new("1", "sword", "steel sword");
    private static readonly HeldItem Other = new("2", "sword", "iron sword");
    private const string Knocked = "Your steel sword is knocked from your grasp and out of sight!";
    private const string Reminder = "[Use the RECOVER ITEM command while in the appropriate room to regain your item.]";

    [Theory]
    [InlineData(Knocked)]
    [InlineData("You drop your steel sword into the shadows!")]
    [InlineData("Your steel sword tears free from your hands and floats away!")]
    [InlineData("You swing your steel sword at a golem.  The weapon rebounds off of the hardened crust and is wrenched from your hand.  It slides along the ground and disappears into the shadows!")]
    [InlineData("Your steel sword strikes one of the bony protrusions on a beast's back and it is wrenched out of your grasp!")]
    [InlineData("The webbing entangles your steel sword, rendering it useless")]
    public void A_disarm_is_kept_with_its_room(string line)
    {
        var watch = new DisarmWatch();
        Assert.True(watch.Read(line, [Sword], [Sword], "77", Now));
        Assert.False(watch.Read(Reminder, [], [], "77", Now));
        Assert.Equal([new GroupDisarm("steel sword", "77", Now)], watch.Missing);
    }

    [Theory]
    [InlineData("Bob says, \"Your steel sword is knocked from your grasp!\"")]
    [InlineData("Bob's steel sword is knocked from his grasp!")]
    [InlineData("You swing your steel sword at a golem.")]
    public void Other_lines_are_not_disarms(string line) => Assert.False(new DisarmWatch().Read(line, [Sword], [Sword], "77", Now));

    [Theory]
    [InlineData("1")]
    [InlineData("99")]
    public void A_weapon_that_returns_by_itself_clears_it(string id)
    {
        var watch = new DisarmWatch();
        watch.Read(Knocked, [Sword], [Sword], "77", Now);
        watch.Look([Sword], Now.AddSeconds(0.4));
        watch.Look([], Now.AddSeconds(1));
        watch.Look([new("5", "shield", "shield")], Now.AddSeconds(2));
        Assert.Single(watch.Missing);
        Assert.True(watch.Look([Sword with { Id = id }], Now.AddSeconds(5)));
        Assert.Empty(watch.Missing);
    }

    [Fact]
    public void One_that_never_left_the_hand_clears_after_a_moment()
    {
        var watch = new DisarmWatch();
        watch.Read(Knocked, [Sword], [Sword], "77", Now);
        Assert.False(watch.Look([Sword], Now.AddSeconds(1)));
        Assert.True(watch.Look([Sword], Now.AddSeconds(4)));
    }

    [Fact]
    public void The_other_sword_is_not_the_lost_one()
    {
        var watch = new DisarmWatch();
        watch.Read(Knocked, [Sword], [Sword, Other], "77", Now);
        watch.Look([Other], Now.AddSeconds(1));
        watch.Look([Other], Now.AddSeconds(60));
        Assert.Single(watch.Missing);
        watch.Look([Other, Sword with { Id = "3" }], Now.AddSeconds(61));
        Assert.Empty(watch.Missing);
    }

    [Fact]
    public void Two_lost_need_two_back()
    {
        var watch = new DisarmWatch();
        watch.Read(Knocked, [Sword], [Sword, Other], "77", Now);
        watch.Read("Your iron sword is knocked from your grasp and out of sight!", [Other], [Other], "78", Now);
        watch.Look([], Now.AddSeconds(1));
        watch.Look([Sword], Now.AddSeconds(5));
        watch.Look([Sword], Now.AddSeconds(6));
        Assert.Equal("78", Assert.Single(watch.Missing).RoomId);
        Assert.True(watch.Read("You spy an iron sword and recover it!", [Other], [Sword], "78", Now.AddSeconds(9)));
        Assert.Empty(watch.Missing);
    }

    // The itchy curse. The hands are empty before the game says why.
    [Theory]
    [InlineData("mace", "shield")]
    [InlineData("shield", "mace")]
    public void One_line_can_empty_both_hands(string first, string second)
    {
        HeldItem mace = new("11", "mace", "mace"), shield = new("12", "shield", "shield");
        var watch = new DisarmWatch();
        watch.Look([mace, shield], Now);
        Assert.True(watch.Read("You drop your mace and shield into the shadows!", [mace, shield], [], "77", Now));
        Assert.False(watch.Read(Reminder, [], [], "77", Now));
        Assert.Equal(["mace", "shield"], watch.Missing.Select(lost => lost.Item));

        // They come back under new ids, one at a time.
        Assert.True(watch.Look([new("21", first, "steel " + first)], Now.AddSeconds(5)));
        watch.Look([new("21", first, "steel " + first)], Now.AddSeconds(60));
        Assert.Equal(second, Assert.Single(watch.Missing).Item);
        Assert.True(watch.Read($"You spy a steel {second} and recover it!", [new("22", second, "steel " + second)], [new("21", first, "steel " + first)], "77", Now.AddSeconds(61)));
        Assert.Empty(watch.Missing);
    }

    [Fact]
    public void Two_alike_dropped_at_once_need_two_back()
    {
        HeldItem one = new("11", "dagger", "dagger"), two = new("12", "dagger", "dagger");
        var watch = new DisarmWatch();
        watch.Read("You drop your dagger and dagger into the shadows!", [one, two], [], "77", Now);
        Assert.Equal(2, watch.Missing.Count);
        watch.Look([two], Now.AddSeconds(1));
        Assert.Single(watch.Missing);
        watch.Look([two, one], Now.AddSeconds(2));
        Assert.Empty(watch.Missing);
    }

    [AvaloniaFact]
    public void The_offhand_shows_from_the_games_own_line()
    {
        using var vm = new MainWindowViewModel([]);
        vm.ReceiveText("<right exist=\"11\" noun=\"mace\">steel mace</right><left exist=\"12\" noun=\"pavis\">oak pavis</left>\n<right>Empty</right><left>Empty</left>\n" +
            "You drop your <preset id='link'><a exist=\"11\" noun=\"mace\">mace</a></preset> and <preset id='link'><a exist=\"12\" noun=\"pavis\">pavis</a></preset> into the shadows!\n<prompt time=\"1\">&gt;</prompt>\n");
        var watch = (DisarmWatch)typeof(MainWindowViewModel).GetField("_disarms", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(vm)!;
        Assert.Equal(["mace", "pavis"], watch.Missing.Select(lost => lost.Item));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_reminder_alone_is_enough(bool handFirst)
    {
        var watch = new DisarmWatch();
        watch.Look([Sword], Now);
        Assert.True(watch.Read(Reminder, [], handFirst ? [] : [Sword], "77", Now));
        watch.Look([], Now.AddSeconds(1));
        Assert.Equal("steel sword", Assert.Single(watch.Missing).Item);
        watch.Look([Sword], Now.AddSeconds(5));
        Assert.Empty(watch.Missing);
    }

    [AvaloniaFact]
    public void Hands_are_read_with_their_ids()
    {
        var state = new GameState();
        var reader = new GameStreamReader(state);
        reader.Feed("<right exist=\"1\" noun=\"sword\">steel sword</right><left>Empty</left>\n");
        Assert.Equal(Sword, state.RightItem);
        Assert.Null(state.LeftItem);
        reader.Feed("<right>Empty</right>\n");
        Assert.Null(state.RightItem);
    }
}
