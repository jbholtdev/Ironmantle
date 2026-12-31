using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Headless.XUnit;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

public class UnifiedStoryTests
{
    private static readonly DateTime Start = DateTime.UnixEpoch.AddYears(60);

    private readonly StoryMerger _merger = new();
    private double _seconds;

    // Everybody has been heard before, as they are while they play.
    public UnifiedStoryTests()
    {
        foreach (var name in new[] { "Ann", "Bob", "Cid" })
        {
            Tell(name, $"{name} test line {name.GetHashCode()}");
        }

        _seconds = 10;
    }

    private static StoryBlock Block(string who, string room, params string[] lines) => new(who, room, 0, lines.Select(line => new ToldLine(line, new FeedLineViewModel(string.Empty, line, FeedColors.Text))).ToList());

    private MergedBlock? Tell(string who, params string[] lines) => _merger.Add(Block(who, "7120", lines), Start.AddSeconds(_seconds));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_the_one_who_acts_tells_of_it(bool first)
    {
        string[] own = ["You swing a sword at a kobold!", "  AS: +100 vs DS: +20 with AvD: +30 + d100 roll: +50 = +160", "   ... and hit for 30 points of damage!", "Roundtime: 5 sec."];
        string[] others = ["Ann swings a sword at a kobold!", "  AS: +100 vs DS: +20 with AvD: +30 + d100 roll: +50 = +160", "   ... and hits for 30 points of damage!"];
        var shown = first ? Tell("Ann", own) : null;
        Assert.Null(Tell("Bob", others));
        shown ??= Tell("Ann", own);
        Assert.Null(Tell("Cid", others));
        Assert.Equal(["Ann"], shown!.Who);
        Assert.True(shown.SaysYou);
        Assert.Equal(4, shown.Lines.Count);
    }

    [Fact]
    public void Every_blow_is_shown_however_much_alike()
    {
        Assert.NotNull(Tell("Ann", "A troll swings a club at you!", "  AS: +200 vs DS: +90 with AvD: +30 + d100 roll: +50 = +190", "   ... and hits for 40 points of damage!"));
        Assert.Null(Tell("Bob", "A troll swings a club at Ann!", "  AS: +200 vs DS: +90 with AvD: +30 + d100 roll: +50 = +190", "   ... and hits for 40 points of damage!"));
        Assert.NotNull(Tell("Bob", "A troll swings a club at you!", "  AS: +200 vs DS: +90 with AvD: +30 + d100 roll: +51 = +191", "   ... and hits for 40 points of damage!"));
        Assert.NotNull(Tell("Ann", "A troll swings a club at you!", "  AS: +200 vs DS: +90 with AvD: +30 + d100 roll: +50 = +190", "   ... and hits for 40 points of damage!"));
        // The very same words a little later are another blow.
        _seconds += 2;
        Assert.NotNull(Tell("Cid", "A troll swings a club at you!", "  AS: +200 vs DS: +90 with AvD: +30 + d100 roll: +50 = +190", "   ... and hits for 40 points of damage!"));
    }

    [Fact]
    public void What_everybody_sees_shows_once()
    {
        var shown = Tell("Bob", "A blue wolf pads in.");
        Assert.False(shown!.SaysYou);
        Assert.Null(Tell("Ann", "A blue wolf pads in."));
        Assert.Null(Tell("Cid", "A blue wolf pads in."));
        Assert.NotNull(Tell("Cid", "A blue wolf pads in."));
    }

    [Fact]
    public void The_same_you_line_gets_all_their_names()
    {
        var told = 0;
        _merger.MoreTold += _ => told++;
        var shown = Tell("Ann", "You feel sick to your stomach.");
        Assert.Null(Tell("Cid", "You feel sick to your stomach."));
        Assert.Equal(["Ann", "Cid"], shown!.Who);
        Assert.Equal(1, told);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_only_you_are_told_is_never_lost_in_somebody_elses_story(bool first)
    {
        string[] own = ["You raise your hands.", "A storm rips through the room!", "  A kobold takes 20 damage!"];
        if (first)
        {
            Tell("Ann", own);
        }

        var yours = Tell("Bob", "Ann raises her hands.", "A storm rips through the room!", "  A kobold takes 20 damage!", "A bolt hits you!", "   ... 40 points of damage!", "   Your arm is broken!", "A kobold falls over.", "[You have 13 kills remaining.]", "You are stunned!", "Your wolf followed.");
        Assert.Equal(["Bob"], yours!.Who);
        Assert.True(yours.SaysYou);
        Assert.Equal(["A bolt hits you!", "   ... 40 points of damage!", "   Your arm is broken!", "[You have 13 kills remaining.]", "You are stunned!"], yours.Lines.Select(line => line.Text));
        if (!first)
        {
            Assert.Equal(3, Tell("Ann", own)!.Lines.Count);
        }

        // Hers has it from her side.
        Assert.Null(Tell("Cid", "Ann pulls you to your feet."));
    }

    [Fact]
    public void A_room_is_described_even_if_a_follower_was_told_of_it_first()
    {
        string[] room = ["[Old Road, Bend]", "A mule greets you here.", "Obvious paths: north"];
        Assert.Null(Tell("Bob", ["Ann's group just went north.", .. room, "Your wolf followed."]));
        Assert.Equal(5, Tell("Ann", ["You walk north.", .. room, "Bob followed."])!.Lines.Count);
        Assert.Null(Tell("Cid", ["Ann's group just went north.", .. room]));
    }

    [Fact]
    public void A_silent_window_is_told_for()
    {
        _seconds = 12;
        Tell("Bob", "You wait.");
        Assert.Null(Tell("Bob", "A troll swings a club at Ann!"));
        Assert.True(_merger.Waits);
        Assert.Empty(_merger.Overdue(Start.AddSeconds(12.5)));
        Assert.Equal("A troll swings a club at Ann!", Assert.Single(_merger.Overdue(Start.AddSeconds(13.1))).Lines[0].Text);
        Assert.False(_merger.Waits);

        // Silent for long, there is no counting on it at all.
        _seconds = 45;
        Assert.NotNull(Tell("Bob", "A troll kicks at Ann!"));
    }

    [Fact]
    public void A_room_is_described_once_for_those_who_walk_together()
    {
        string[] room = ["[Town Square, East - 228] (u7121)", "A fountain splashes here.", "Obvious paths: north, south"];
        Assert.Equal(3, Tell("Ann", room)!.Lines.Count);
        Assert.Null(Tell("Bob", ["Ann's group just went east.", .. room, "Your disk followed."]) is { } more && more.Lines.Count > 1 ? more : null);
        _merger.HidesRooms = true;
        Assert.Null(Tell("Ann", "[Town Square, West] (u7122)", "A statue stands here.", "Obvious paths: north"));
    }

    [AvaloniaFact]
    public void Lines_arrive_as_they_were_sent_and_never_too_long()
    {
        var line = new FeedLineViewModel(string.Empty, [new FeedTextSegmentViewModel("You see ", FeedColors.Text), new FeedLinkSegmentViewModel("a kobold", FeedColors.Creature, "31", "kobold", null) { Strong = true }], FeedColors.Text);
        var there = StoryFeed.Unpack(Assert.Single(StoryFeed.Pack(new StoryBlock("Ann", "7", 5, [new ToldLine("You see a kobold", line)]), ["b"])));
        Assert.Equal(("Ann", "7", 5L, "You see a kobold"), (there.Who, there.Room, there.Stamp, there.Lines[0].Text));
        var link = Assert.IsType<FeedLinkSegmentViewModel>(((FeedLineViewModel)there.Lines[0].Source!).Segments[1]);
        Assert.Equal(("31", "kobold", true), (link.ObjectId, link.Noun, link.Strong));

        var many = Enumerable.Range(0, 400).Select(i => $"{i} " + new string('x', i == 7 ? 30_000 : 90)).ToArray();
        var pieces = StoryFeed.Pack(Block("Ann", "7", many), ["b"]).ToList();
        Assert.All(pieces, piece => Assert.True(LocalGroup.Line(piece).Length < 16_000));
        Assert.Equal(400, pieces.Sum(piece => piece.Lines.Count));
    }

    [AvaloniaFact]
    public async Task Stories_reach_only_the_windows_that_read_them_and_at_once()
    {
        await using var host = new LocalGroup();
        await using var teller = new LocalGroup();
        await using var reader = new LocalGroup();
        var heard = new System.Collections.Concurrent.ConcurrentQueue<(GroupStory Story, long At)>();
        var astray = 0;
        reader.StoryReceived += story => heard.Enqueue((story, Stopwatch.GetTimestamp()));
        host.StoryReceived += _ => astray++;
        host.Start();
        await Until(() => host.IsHost);
        teller.Start();
        reader.Start();
        host.Publish(new GroupMember { Name = "Hal" });
        teller.Publish(new GroupMember { Name = "Ann" });
        reader.Publish(new GroupMember { Name = "Bob", ReadsStories = true });
        await Until(() => new[] { host, teller, reader }.All(window => window.Everyone().Count == 3));
        Assert.True(teller.Everyone().Single(member => member.Name == "Bob").ReadsStories);

        var sent = new List<long>();
        for (var i = 0; i < 100; i++)
        {
            sent.Add(Stopwatch.GetTimestamp());
            foreach (var story in StoryFeed.Pack(Block("Ann", "7", $"You swing {i}", "Roundtime: 5 sec."), [reader.Id]))
            {
                teller.SendStory(story);
            }

            await Task.Delay(5);
        }

        await Until(() => heard.Count == 100);
        Assert.Equal(0, astray);
        Assert.Equal(Enumerable.Range(0, 100).Select(i => $"You swing {i}"), heard.Select(one => one.Story.Lines[0][0].Text));
        var took = heard.Zip(sent, (one, at) => Stopwatch.GetElapsedTime(at, one.At).TotalMilliseconds).Order().ToList();
        Console.WriteLine($"story between windows: {took[50]:0.00} ms usually, {took[99]:0.00} ms at most");
        Assert.True(took[50] < 50, $"{took[50]} ms");
    }

    [AvaloniaFact]
    public void The_panel_tags_you_and_adds_names_in_place()
    {
        using var vm = new MainWindowViewModel([]);
        string Line(int at) => string.Concat(vm.StreamLines(MainWindowViewModel.UnifiedPanel)[at].Segments.Select(segment => segment.Text));
        vm.TakeBlock(Block("Ann", "", "You feel sick.", "  Really."));
        vm.TakeBlock(Block("Ann", "", "A wolf howls."));
        vm.TakeBlock(Block("Cid", "", "You feel sick.", "  Really."));
        vm.TakeBlock(Block("Cid", "9", "A cat purrs."));
        Assert.Equal(["[Ann, Cid] You feel sick.", "  Really.", ">", "A wolf howls.", ">", "[Cid] A cat purrs.", ">"], Enumerable.Range(0, 7).Select(Line));
        vm.SetInUnified("Cid", false);
        vm.TakeBlock(Block("Cid", "", "You sneeze."));
        Assert.Equal(7, vm.StreamLines(MainWindowViewModel.UnifiedPanel).Count);
    }

    [AvaloniaFact]
    public void It_is_logged_with_exact_times_only_when_asked()
    {
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Loggy");
        void Type(string text)
        {
            vm.CommandText = text;
            vm.SendCommandCommand.Execute(null);
        }

        string Said() => string.Concat(vm.FeedLines[^1].Segments.Select(segment => segment.Text));
        var file = StoryLog.PathFor(vm.LogFolder, "Loggy", "unified", DateTime.Now, false);
        try
        {
            vm.TakeBlock(Block("Ann", "", "You sneeze."));
            Type("!im log unified_window maybe");
            Assert.Contains("try !im log unified_window true", Said());
            Type("!im log unified_window");
            Assert.Contains("not logged", Said());
            Assert.False(vm.LogUnified);

            Type("!im log unified_window true");
            Assert.Contains("Loggy unified.txt", Said());
            Assert.True(LogSettings.Load().Unified);
            Assert.False(vm.LogOn);
            vm.TakeBlock(Block("Ann", "", "You feel sick.", "  Really."));
            vm.TakeBlock(Block("Dan", "", "You feel sick.", "  Really."));
            Type("!im log unified_window false");
            Assert.False(LogSettings.Load().Unified);
            vm.TakeBlock(Block("Ann", "", "You cough."));
            vm.FlushLogs();

            var lines = File.ReadAllLines(file).Where(line => line.StartsWith('[')).ToList();
            Assert.Equal(["[Ann] You feel sick.", "  Really.", "(also Dan: You feel sick.)"], lines.Select(line => line[15..]));
            Assert.All(lines, line => Assert.Matches(@"^\[\d\d:\d\d:\d\d\.\d{3}\] ", line));
            Assert.False(File.Exists(StoryLog.PathFor(vm.LogFolder, "Loggy", string.Empty, DateTime.Now, false)));
        }
        finally
        {
            vm.LogUnified = false;
        }
    }

    [AvaloniaFact]
    public void Your_own_window_has_all_that_its_story_has()
    {
        using var vm = new MainWindowViewModel([]) { IsPanelOpen = id => id == MainWindowViewModel.UnifiedPanel };
        vm.ActivateCharacter("Ann");
        typeof(MainWindowViewModel).GetProperty(nameof(vm.CharacterName))!.SetValue(vm, "Ann");
        vm.UnifiedMoved();
        var lines = vm.StreamLines(MainWindowViewModel.UnifiedPanel);
        lines.Clear();
        List<string> Shown() => lines.Select(line => string.Concat(line.Segments.Select(segment => segment.Text)).TrimEnd()).ToList();
        const string prompt = "<prompt time=\"1\">&gt;</prompt>\r\n";

        vm.TakeBlock(Block("Bob", "7", "Zed just arrived."));
        vm.ReceiveText("Zed just arrived.\r\n" + prompt);
        Assert.Equal(["Zed just arrived.", ">"], Shown().Select(line => line.Replace("[Bob] ", "")));

        // A room somebody has just walked into is not described again.
        string[] room = ["[Town Square, East]", "A fountain splashes here.", "Obvious paths: north"];
        vm.TakeBlock(Block("Bob", "7", room));
        lines.Clear();
        vm.ReceiveText(string.Join("\r\n", room) + "\r\n" + prompt);
        Assert.DoesNotContain(Shown(), line => line.Contains("fountain"));

        // A table, with its empty lines, right behind the command.
        vm.FeedLines.Add(new FeedLineViewModel(string.Empty, "> exp", FeedColors.Text) { IsCommand = true });
        vm.ReceiveText("<output class=\"mono\"/>\r\n  Level: 100\r\n \r\n  Deeds: 19\r\n<output class=\"\"/>\r\n" + prompt);
        vm.ReceiveText("[go2]>north\r\n--- Lich: go2 active.\r\n" + prompt);
        vm.FeedLines.Add(new FeedLineViewModel(string.Empty, "[IM] to Bob: join ann", FeedColors.Text));
        var shown = Shown();
        Assert.Equal(["> exp", "  Level: 100"], shown.SkipWhile(line => line != "> exp").Where(line => line.Length > 0).Take(2));
        // Line for line what the Story has, but for the first prompts.
        Assert.Equal(vm.FeedLines.Select(line => string.Concat(line.Segments.Select(segment => segment.Text)).TrimEnd()).SkipWhile(line => line != "> exp"), shown.SkipWhile(line => line != "> exp"));
        Assert.Contains("  Deeds: 19", shown);
        Assert.Contains("[go2]>north", shown);
        Assert.Contains("--- Lich: go2 active.", shown);
        Assert.Equal("[IM] to Bob: join ann", shown[^1]);
        Assert.DoesNotContain(shown.Zip(shown.Skip(1)), pair => pair is (">", ">"));

        // "You" without a name is this window's character.
        vm.ReceiveText("You sneeze.\r\n" + prompt);
        vm.TakeBlock(Block("Bob", "7", "You cough."));
        Assert.Contains("You sneeze.", Shown());
        Assert.Contains("[Bob] You cough.", Shown());

        // The answer comes right under the command.
        vm.FeedLines.Add(new FeedLineViewModel(string.Empty, "> attack", FeedColors.Text) { IsCommand = true });
        vm.ReceiveText("You swing.\r\n" + prompt);
        vm.FeedLines.Add(new FeedLineViewModel(string.Empty, "> cast", FeedColors.Text) { IsCommand = true });
        vm.TakeBlock(Block("Bob", "7", "You cast."));
        Assert.Equal(["> attack", "You swing.", ">", "> cast", ">", "[Bob] You cast.", ">"], Shown().TakeLast(7));

        // What you ask for is shown even if another window has just told it.
        vm.TakeBlock(Block("Bob", "8", room));
        vm.FeedLines.Add(new FeedLineViewModel(string.Empty, "> look", FeedColors.Text) { IsCommand = true });
        vm.ReceiveText(string.Join("\r\n", room) + "\r\n" + prompt);
        Assert.Contains(Shown().SkipWhile(line => line != "> look"), line => line.Contains("fountain"));
    }

    [AvaloniaTheory]
    [InlineData("Ann", "Bob", "Dan")]
    [InlineData("Bob", "Ann", "Dan")]
    [InlineData("Bob", "Dan", "Ann")]
    public void What_this_character_was_told_too_has_no_names(params string[] order)
    {
        using var vm = new MainWindowViewModel([]);
        typeof(MainWindowViewModel).GetProperty(nameof(vm.CharacterName))!.SetValue(vm, "Ann");
        foreach (var who in order)
        {
            vm.TakeBlock(Block(who, "", "Cid exclaims, \"Thank you!\""));
        }

        vm.TakeBlock(Block("Bob", "", "You cast."));
        var shown = vm.StreamLines(MainWindowViewModel.UnifiedPanel).Select(line => string.Concat(line.Segments.Select(segment => segment.Text))).ToList();
        Assert.Equal(["Cid exclaims, \"Thank you!\"", "[Bob] You cast."], shown.Where(line => line.Length > 1));
    }

    [AvaloniaFact]
    public void It_opens_as_a_tab_beside_the_story()
    {
        using var vm = new MainWindowViewModel([]);
        var layout = new DockLayout { Left = [DockGroup.Of("room")], Center = [DockGroup.Of("story", "thoughts")] };
        var panels = new HudView(vm).Panels.ToDictionary(panel => panel.Id);
        var dock = new HudDock(panels, layout, new Avalonia.Controls.Border(), () => { });
        dock.Open(MainWindowViewModel.UnifiedPanel);
        Assert.Equal(["story", "unified", "thoughts"], layout.Center[0].Tabs);
        Assert.Equal("unified", layout.Center[0].Active);
        Assert.Equal(["room"], layout.Left[0].Tabs);
    }

    private static async Task Until(Func<bool> done)
    {
        for (var turn = 0; turn < 300 && !done(); turn++)
        {
            await Task.Delay(20);
        }

        Assert.True(done());
    }
}
