using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.Tests;

public class GroupTests
{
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
