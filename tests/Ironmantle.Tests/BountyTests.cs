using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

public class BountyTests
{
    private const string Cull = "You have been tasked to suppress troll activity in the Darkstone Castle near Wehnimer's Landing. You need to kill {0} of them to complete your task.";
    private const string Child = "You have made contact with the child you are to rescue and you must get him back alive to the guard captain.";
    private const string Heirloom = "You have located an ivory comb and should bring it back to the guard captain.";
    private const string Succeeded = "You have succeeded in your task and can return to the Adventurer's Guild to receive your reward.";

    private static GroupBounty Shared(BountyProgress progress) => new(progress.Bounty.State, progress.Bounty.Kind, progress.Bounty.Target, progress.Done, progress.Total);

    [Fact]
    public void The_ring_fills_with_the_count_and_closes_when_done()
    {
        var tally = new BountyTally();
        Assert.Equal(0, GroupBanner.BountyPart(Shared(tally.Read(string.Format(Cull, 20), null))));
        var some = Shared(tally.Read(string.Format(Cull, 5), null));
        Assert.Equal(0.75, GroupBanner.BountyPart(some));
        Assert.Equal("Bounty: Cull, troll, 15 of 20", GroupBanner.BountyText(some));
        var done = Shared(tally.Read(Succeeded, null));
        Assert.Equal((BountyState.Done, 1.0), (done.State, GroupBanner.BountyPart(done)));
    }

    [Fact]
    public void The_games_own_total_counts_when_it_is_there()
    {
        var listed = new Objective("1", "BOUNTY", true, "Cull", "", "", "");
        listed.Tasks.Add(new ObjectiveTask("Kill trolls", 12, 24, false));
        var now = new BountyTally().Read(string.Format(Cull, 12), listed);
        Assert.Equal((12, 24, true), (now.Done, now.Total, now.Listed));
    }

    [Fact]
    public void One_thing_to_do_stays_empty_until_done()
    {
        var child = Shared(new BountyTally().Read(Child, null));
        Assert.Equal((BountyState.Active, 0.0), (child.State, GroupBanner.BountyPart(child)));
        var listed = new Objective("1", "BOUNTY", true, "Rescue", "", "", "");
        listed.Tasks.Add(new ObjectiveTask("Rescue the child", 0, 1, false));
        Assert.Equal(0, GroupBanner.BountyPart(Shared(new BountyTally().Read(Child, listed))));
        var found = Shared(new BountyTally().Read(Heirloom, null));
        Assert.Equal((BountyState.Done, 1.0), (found.State, GroupBanner.BountyPart(found)));
    }

    [AvaloniaFact]
    public async Task Other_windows_hear_of_a_bounty()
    {
        await using var here = new LocalGroup();
        await using var there = new LocalGroup();
        here.Start();
        there.Start();
        here.Publish(new GroupMember { Name = "Ann", Bounty = new GroupBounty(BountyState.Active, "Cull", "troll", 3, 20) });
        GroupMember? ann = null;
        for (var turn = 0; turn < 300 && ann is null; turn++)
        {
            await Task.Delay(50);
            ann = there.Everyone().FirstOrDefault(member => member.Name == "Ann");
        }

        Assert.Equal(new GroupBounty(BountyState.Active, "Cull", "troll", 3, 20), ann?.Bounty);
    }

    [AvaloniaFact]
    public void The_window_reads_its_own_bounty_from_the_game()
    {
        using var vm = new MainWindowViewModel([]);
        void Say(int left) => vm.ReceiveText($"<clearStream id=\"bounty\"/><pushStream id=\"bounty\"/>{string.Format(Cull, left)}\n<popStream/><prompt time=\"1\">&gt;</prompt>\n");
        Say(10);
        Assert.Equal((0, 10), (vm.ReadBounty().Done, vm.ReadBounty().Total));
        Say(4);
        Assert.Equal((6, 10), (vm.ReadBounty().Done, vm.ReadBounty().Total));
    }

    private static FeedLineViewModel Line(string text) => new(string.Empty, text, Brushes.White);

    [Fact]
    public void Search_keeps_up_with_new_and_dropped_lines()
    {
        var all = new ObservableCollection<FeedLineViewModel> { Line("a blue gem"), Line("a wand"), Line("a red gem") };
        var search = new LineSearch(all);
        string[] Found() => [.. search.Found.Select(line => line.Segments[0].Text)];
        Assert.Equal(3, Found().Length);
        search.Find("GEM ");
        Assert.Equal(["a blue gem", "a red gem"], Found());
        all.Add(Line("a gem, green"));
        all.Add(Line("a scroll"));
        all.RemoveAt(0);
        all.RemoveAt(0);
        Assert.Equal(["a red gem", "a gem, green"], Found());
        search.Find("gem green");
        Assert.Equal(["a gem, green"], Found());
        search.Find("");
        Assert.Equal(["a red gem", "a gem, green", "a scroll"], Found());
        all.Clear();
        Assert.Empty(Found());
    }

    [AvaloniaFact]
    public void The_loot_panel_has_a_search()
    {
        using var vm = new MainWindowViewModel([]);
        var panel = new HudView(vm).Panels.First(panel => panel.Id == "loot");
        var window = new Window { Content = panel.Content, Width = 300, Height = 200 };
        window.Show();
        vm.StreamLines("loot").Add(Line("a blue gem"));
        vm.StreamLines("loot").Add(Line("a wand"));
        Dispatcher.UIThread.RunJobs();
        var page = window.GetVisualDescendants().OfType<StoryPage>().Single();
        Assert.Equal(2, page.Count);
        window.GetVisualDescendants().OfType<TextBox>().Single().Text = "gem";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, page.Count);
        window.Close();
    }
}
