using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.Controls;
using Ironmantle.ViewModels;
using Avalonia.Headless.XUnit;

namespace Ironmantle.Tests;

public class GroupTests
{
    [AvaloniaFact]
    public void A_named_incantation_keeps_both_the_spell_and_its_recipient()
    {
        var previous = Environment.GetEnvironmentVariable("IRONMANTLE_LIBRARY");
        try
        {
            Environment.SetEnvironmentVariable("IRONMANTLE_LIBRARY", Path.Combine(HelpTests.Repository, "Library"));
            ArtLibrary.Reload();
            using var vm = new MainWindowViewModel([]);
            vm.ActivateCharacter("Arlen");
            vm.Game.RoomId = "7";
            vm.OnMember(new GroupMember { Name = "Mallow", Id = "ally", RoomId = "7" });
            var acts = new List<BattleAct>();
            vm.Battle.Acted += acts.Add;
            vm.ReceiveText("<castTime value='123'/>You cast Spirit Warding I on Mallow...\n<prompt>&gt;</prompt>\n");
            Assert.Equal(new BattleAct(BattleReader.Me, "ally", "101"), Assert.Single(acts));
            Assert.Equal("ally", vm.OwnStatus().Cast?.Target);
        }
        finally
        {
            Environment.SetEnvironmentVariable("IRONMANTLE_LIBRARY", previous);
            ArtLibrary.Reload();
        }
    }

    [AvaloniaFact]
    public void One_buff_shows_the_same_caster_and_recipient_in_three_windows()
    {
        using var caster = new MainWindowViewModel([]);
        using var recipient = new MainWindowViewModel([]);
        using var observer = new MainWindowViewModel([]);
        caster.ActivateCharacter("Arlen");
        recipient.ActivateCharacter("Brielle");
        observer.ActivateCharacter("Corwin");
        caster.Game.RoomId = recipient.Game.RoomId = observer.Game.RoomId = "7";
        var source = caster.OwnStatus();
        var patient = recipient.OwnStatus();
        caster.OnMember(patient);
        caster.OnMember(observer.OwnStatus());
        recipient.OnMember(source);
        observer.OnMember(source);
        observer.OnMember(patient);
        var here = new List<BattleAct>();
        var there = new List<BattleAct>();
        var nearby = new List<BattleAct>();
        caster.Battle.Acted += here.Add;
        recipient.Battle.Acted += there.Add;
        observer.Battle.Acted += nearby.Add;

        const string link = "<a exist='-2' noun='Brielle'>Brielle</a>";
        caster.ReceiveText("<spell>Spirit Warding I</spell><prompt>&gt;</prompt>\n" +
            $"<spell>None</spell><castTime value='123'/>You gesture at {link}.\n" +
            $"You notice <a exist='-3'>Corwin</a>.\n<prompt>&gt;</prompt>\n");
        recipient.ReceiveText("<a exist='-1'>Arlen</a> gestures at you.\n<prompt>&gt;</prompt>\n");
        observer.ReceiveText($"<a exist='-1'>Arlen</a> gestures at {link}.\n<prompt>&gt;</prompt>\n");
        var shared = caster.OwnStatus();
        Assert.Equal(patient.Id, shared.Cast?.Target);
        foreach (var window in new[] { recipient, observer })
        {
            window.OnMember(shared);
            window.OnMember(shared with { Mana = 60 });
            Assert.Null(window.OwnStatus().Cast);
        }
        var effect = shared.Cast!.Effect;
        Assert.Equal(new BattleAct(BattleReader.Me, patient.Id, effect), Assert.Single(here));
        Assert.Equal(new BattleAct(source.Id, BattleReader.Me, effect), Assert.Single(there));
        Assert.Equal(new BattleAct(source.Id, patient.Id, effect), Assert.Single(nearby));

        recipient.Game.RoomId = "8";
        observer.OnMember(recipient.OwnStatus());
        var next = shared with { Cast = shared.Cast with { At = shared.Cast.At.AddSeconds(1) } };
        recipient.OnMember(next);
        observer.OnMember(next);
        Assert.Single(there);
        Assert.Single(nearby);
    }

    [AvaloniaFact]
    public void An_ambiguous_or_departed_ally_never_redirects_the_buff()
    {
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Arlen");
        vm.Game.RoomId = "7";
        var ally = new GroupMember { Name = "Brielle", Id = "one", RoomId = "7" };
        vm.OnMember(ally);
        vm.OnMember(ally with { Id = "two" });
        const string cast = "<spell>Spirit Warding I</spell><spell>None</spell><castTime value='123'/>You gesture at <a exist='-2'>Brielle</a>.\n";
        vm.ReceiveText(cast + "<prompt>&gt;</prompt>\n");
        Assert.Null(vm.OwnStatus().Cast);
        vm.OnMember(ally with { Id = "two", RoomId = "8" });
        vm.ReceiveText(cast);
        vm.OnMember(ally with { RoomId = "8" });
        vm.ReceiveText("<prompt>&gt;</prompt>\n");
        Assert.Null(vm.OwnStatus().Cast);
    }

    [AvaloniaFact]
    public void Expanded_group_shares_vitals_mind_and_deduplicated_active_effects()
    {
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Leader");
        vm.ReceiveText("<dialogData id='expr'><progressBar id='mindState' value='50' text='clear' field_exp='330' max_field_exp='1000'/></dialogData>\n");
        vm.Game.Vitals["stamina"] = new Gauge(70, "70/100");
        vm.Game.Vitals["spirit"] = new Gauge(90, "9/10");
        var now = DateTime.UtcNow;
        var buff = new ActiveEffect("1", "Guard", false, false, 100, 10, now.AddSeconds(10));
        vm.Game.Effects[GameState.SpellGroup] = [buff];
        vm.Game.Effects[GameState.BuffGroup] = [buff];
        vm.Game.Effects[GameState.DebuffGroup] = [buff with { Name = "Dazed", Harmful = true, EndsAt = now.AddSeconds(5) }];
        vm.Game.Effects[GameState.CooldownGroup] = [buff with { Name = "Wait", Cooldown = true }];
        Assert.Equal(GroupLayout.Compact, vm.Hud.GroupLayout);
        vm.SetGroupLayout(GroupLayout.Portraits);
        var status = vm.OwnStatus();
        Assert.Equal(new GroupGauge(33, "clear 330/1000"), status.Mind);
        Assert.Equal("70/100", status.Stamina?.Text);
        Assert.Equal("9/10", status.Spirit?.Text);
        Assert.Equal(["Dazed", "Guard"], GroupBanner.Active(status, now).Select(e => e.Name));
        Assert.Equal("Guard", Assert.Single(GroupBanner.Active(status, now.AddSeconds(6))).Name);
        Assert.Empty(GroupBanner.Active(status, now.AddSeconds(11)));
        Assert.Empty(GroupBanner.Active(new GroupMember(), now));
    }

    [Fact]
    public void Only_a_linked_member_in_a_different_known_room_needs_a_number()
    {
        var other = new GroupMember { RoomId = "12" };
        Assert.False(GroupBanner.ShowRoom(other, "12"));
        Assert.True(GroupBanner.ShowRoom(other, "13"));
        Assert.False(GroupBanner.ShowRoom(other with { Me = true }, "13"));
        Assert.False(GroupBanner.ShowRoom(other with { Guest = true }, "13"));
        Assert.False(GroupBanner.ShowRoom(other with { RoomId = "" }, "13"));
    }

    [Fact]
    public void Each_side_uses_three_rows_starting_at_three_actors()
    {
        Assert.Equal(1, BattleScene.Rows(2));
        Assert.Equal(3, BattleScene.Rows(3));
        Assert.Equal(3, BattleScene.Rows(6));
    }

    [Theory]
    [InlineData(1000, 200, 350)]
    [InlineData(1000, 385, 385)]
    [InlineData(1000, 820, 420)]
    [InlineData(645, 393, 270.9)]
    public void Party_uses_at_most_half_the_space_after_the_gap(double width, double natural, double expected)
    {
        var (party, creatures) = BattleScene.SideWidths(width, natural);
        Assert.Equal(expected, party, 6);
        Assert.True(party <= creatures);
        Assert.Equal(width * 0.84, party + creatures, 6);
    }

    [AvaloniaFact]
    public async Task Clicks_only_reach_linked_characters_in_the_current_display_filter()
    {
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Leader");
        await using var first = new LocalGroup();
        await using var second = new LocalGroup();
        var messages = new System.Collections.Concurrent.ConcurrentQueue<string>();
        first.CommandReceived += command => messages.Enqueue("Ann " + command.Text);
        second.CommandReceived += command => messages.Enqueue("Bob " + command.Text);
        first.Start();
        second.Start();
        first.Publish(new GroupMember { Name = "Ann", RoomId = "1" });
        second.Publish(new GroupMember { Name = "Bob", RoomId = "2" });
        await UntilAsync(() => vm.GroupMembers.Count == 2);

        Assert.False(vm.Hud.GroupTargeting);
        vm.TargetFromHud("10");
        SavedGroups.Change(null, "hunt", "Ann", true);
        vm.SetGroupFilter("hunt");
        vm.SetGroupTargeting(true);
        vm.TargetFromHud("11");
        vm.SetGroupFilter(string.Empty);
        vm.SetShowMe(true);
        vm.TargetFromHud("12");
        await UntilAsync(() => messages.Contains("Bob target #12") && messages.Contains("Ann target #12"));
        Assert.Equal(["Ann target #11", "Ann target #12", "Bob target #12"], messages.Order());
    }

    // Copies of libironmantle before 0.4 know nobody at all when one line has a room number below zero.
    [Theory]
    [InlineData("7120", "7120")]
    [InlineData("-369000", "0")]
    [InlineData("", "0")]
    public void Scripts_get_a_room_number_they_can_read(string room, string sent) =>
        Assert.EndsWith("~0~" + sent, GroupState.Encode(new GroupMember { Name = "Ann", RoomId = room }, DateTime.UnixEpoch.AddYears(60)));

    private static async Task UntilAsync(Func<bool> done)
    {
        for (var turn = 0; turn < 300 && !done(); turn++)
        {
            await Task.Delay(50);
        }

        Assert.True(done());
    }

    [Fact]
    public async Task Windows_see_each_other_and_pass_on_commands()
    {
        await using var first = new LocalGroup();
        await using var second = new LocalGroup();
        var received = new TaskCompletionSource<string>();
        second.CommandReceived += command => received.TrySetResult(command.Text);
        first.Start();
        await UntilAsync(() => first.IsHost);
        second.Start();
        first.Publish(new GroupMember { Name = "Ann", Health = 50 });
        second.Publish(new GroupMember { Name = "Bob" });

        await UntilAsync(() => first.Everyone().Count == 2 && second.Everyone().Count == 2);
        Assert.Equal(50, second.Everyone().Single(member => member.Name == "Ann").Health);

        first.SendCommand("Ann", [second.Id], "stand");
        Assert.Equal("stand", await received.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task A_frozen_window_does_not_keep_the_stories_from_the_others()
    {
        await using var frozen = new LocalGroup();
        await using var teller = new LocalGroup();
        await using var reader = new LocalGroup();
        var (heard, quiet, back) = (0, new TaskCompletionSource(), new TaskCompletionSource());
        reader.StoryReceived += _ => Interlocked.Increment(ref heard);
        reader.Quiet += on => (on ? quiet : back).TrySetResult();
        frozen.Start();
        await UntilAsync(() => frozen.IsHost);
        teller.Start();
        reader.Start();
        teller.Publish(new GroupMember { Name = "Ann" });
        reader.Publish(new GroupMember { Name = "Bob" });
        await UntilAsync(() => reader.Everyone().Count == 2 && teller.Everyone().Count == 2 && frozen.Everyone().Count == 2);

        // Alive, a host is never quiet for long.
        await Task.Delay(3000);
        Assert.False(quiet.Task.IsCompleted);

        frozen.Frozen = true;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await quiet.Task.WaitAsync(TimeSpan.FromSeconds(6));
        var told = clock.Elapsed.TotalSeconds;
        Interlocked.Exchange(ref heard, 0);
        while (Volatile.Read(ref heard) == 0 && clock.Elapsed.TotalSeconds < 20)
        {
            teller.SendStory(new GroupStory("Ann", [reader.Id], "1", 0, [[new GroupWords("You swing.")]]));
            await Task.Delay(100);
        }

        Console.WriteLine($"a frozen window: noticed after {told:0.0} s, stories again after {clock.Elapsed.TotalSeconds:0.0} s");
        Assert.True(clock.Elapsed.TotalSeconds < 11, $"{clock.Elapsed.TotalSeconds:0.0} s");
        await back.Task.WaitAsync(TimeSpan.FromSeconds(3));

        // Awake again, all of them find each other.
        frozen.Publish(new GroupMember { Name = "Cid" });
        frozen.Frozen = false;
        await UntilAsync(() => new[] { frozen, teller, reader }.All(one => one.Everyone().Count == 3));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_a_program_with_the_key_is_let_in(bool sameKey)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var one = new TcpClient();
        await one.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var host = new LocalGroup.Peer(await listener.AcceptTcpClientAsync(), stop.Token);
        using var guest = new LocalGroup.Peer(one, stop.Token);
        var key = RandomNumberGenerator.GetBytes(32);

        var results = await Task.WhenAll(
            LocalGroup.ShakeHandsAsync(host, key, "hello ", "host", "guest"),
            LocalGroup.ShakeHandsAsync(guest, sameKey ? key : RandomNumberGenerator.GetBytes(32), "hello ", "guest", "host"));

        Assert.All(results, let => Assert.Equal(sameKey, let));
    }
}
