using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Ironmantle.Models;

namespace Ironmantle.Services;

/// <summary>
/// Shares character status between the Ironmantle windows on this PC. The first window takes a fixed
/// port and listens; later ones find it taken and join. The listener passes everyone's status along.
/// It also keeps a line, in the order they joined: if it closes or stops answering, the next in line
/// takes the port at once and the rest join that one. Whoever gets the port is the host, whatever the
/// line says, so there cannot be two.
/// Windows run commands they receive, so it is loopback only and both ends must prove they can read
/// the key in this user's data folder before anything else is listened to.
/// </summary>
public sealed class LocalGroup : IAsyncDisposable
{
    private const string Greeting = "ironmantle-group 2 ";
    private const int MaxLine = 16 * 1024;
    private const int MaxPeers = 40;
    private static readonly TimeSpan GreetingWait = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PingEvery = TimeSpan.FromSeconds(1);

    /// <summary>How often a host on a fallback port looks whether an earlier one can be used.</summary>
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(4);

    /// <summary>A host this quiet may have frozen, which people have to know: nobody's story comes in.</summary>
    private static readonly TimeSpan QuietNotice = TimeSpan.FromSeconds(2.5);

    /// <summary>How long a host that has just frozen gets to answer after all.</summary>
    private static readonly TimeSpan FrozenWait = TimeSpan.FromSeconds(1);

    /// <summary>A host this quiet has frozen.</summary>
    private static readonly TimeSpan QuietLimit = TimeSpan.FromSeconds(5);

    /// <summary>How long each window gives the one ahead of it in line.</summary>
    private static readonly TimeSpan TurnWait = TimeSpan.FromMilliseconds(500);

    /// <summary>How long the others have to come back once there is a new host. They stay listed until then.</summary>
    private static readonly TimeSpan ReturnWait = TimeSpan.FromSeconds(4);

    /// <summary>A command nobody could pass on for this long is dropped, not run late.</summary>
    private static readonly TimeSpan CommandLife = TimeSpan.FromSeconds(10);

    private static readonly int FirstPort =
        int.TryParse(Environment.GetEnvironmentVariable("IRONMANTLE_GROUP_PORT"), out var custom) ? custom : 47116;

    private static readonly DebugLog Log = new("link");

    private readonly CancellationTokenSource _stop = new();
    private bool _quiet;
    private DateTime _frozenAt;
    private readonly ConcurrentDictionary<string, string> _known = new();
    private readonly ConcurrentDictionary<Peer, byte> _peers = new();

    /// <summary>Host only: scripts that want to hear of every change, and what wakes each one up.</summary>
    private readonly ConcurrentDictionary<Peer, Channel<bool>> _watchers = new();
    private readonly string _id = Guid.NewGuid().ToString("N");

    /// <summary>Not heard from since the last host went.</summary>
    private readonly ConcurrentDictionary<string, byte> _unheard = new();

    /// <summary>Host only: who is on which connection, in the order they joined. Also the lock for the two lists below.</summary>
    private readonly List<(string Id, Peer Peer)> _seats = [];

    /// <summary>Host only: commands for windows that have not come back yet.</summary>
    private readonly List<(string To, string Line)> _held = [];

    /// <summary>Commands given while there was no host.</summary>
    private readonly List<(GroupCommand Command, DateTime At)> _outbox = [];

    /// <summary>The host's line, as last heard.</summary>
    private List<string> _line = [];

    /// <summary>The line under the last host. Whoever takes over keeps to it.</summary>
    private List<string> _lastLine = [];
    private int _handovers;

    /// <summary>What proves that somebody on this PC is this user, or a program of theirs.</summary>
    internal static byte[] Key => SharedKey.Value;

    private static readonly Lazy<byte[]> SharedKey = new(LoadKey);

    /// <summary>The host needs every window's id for the line, even with nobody logged in.</summary>
    public LocalGroup() => _known[_id] = Line(new GroupMember { Id = _id });

    /// <summary>This window's id, as the others know it.</summary>
    public string Id => _id;
    private Task _running = Task.CompletedTask;

    /// <summary>Someone's status changed, or their window closed. Raised off the UI thread.</summary>
    public event Action<GroupMember>? MemberChanged;

    /// <summary>Another window wants this one to run something. Raised off the UI thread.</summary>
    public event Action<GroupCommand>? CommandReceived;

    /// <summary>What the game told another character. Raised off the UI thread.</summary>
    public event Action<GroupStory>? StoryReceived;

    /// <summary>True when nothing has come from the host for a moment, false once there is a link again. Raised off the UI thread.</summary>
    public event Action<bool>? Quiet;

    public bool IsHost { get; private set; }

    /// <summary>For tests: keeps its port and its connections, and does nothing with them.</summary>
    internal bool Frozen { get; set; }

    public void Start() => _running = Task.Run(RunAsync);

    /// <summary>Tells the others about this window. Repeats are not sent.</summary>
    public void Publish(GroupMember member)
    {
        var line = Line(member with { Id = _id });
        // Keep large buff lists from exceeding the line limit on older peers.
        if (member.Effects is not null && Encoding.UTF8.GetByteCount(line) >= MaxLine)
            line = Line(member with { Id = _id, Effects = null });
        if (_known.TryGetValue(_id, out var last) && last == line)
        {
            return;
        }

        _known[_id] = line;
        Broadcast(line, except: null);
        WakeWatchers();
    }

    /// <summary>Everyone playing, this window's own character too, by name.</summary>
    public List<GroupMember> Everyone() =>
        _known.Values
            .Select(line => JsonSerializer.Deserialize<GroupMessage>(line)?.Status)
            .OfType<GroupMember>()
            .Where(member => member.Name.Length > 0)
            .OrderBy(member => member.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public void SendCommand(string from, IEnumerable<string> windows, string command, bool playerCommand = true)
    {
        var message = new GroupCommand(from, windows.ToList(), command) { PlayerCommand = playerCommand };
        lock (_seats)
        {
            if (IsHost)
            {
                Deliver(message);
            }
            else if (_peers.IsEmpty)
            {
                _outbox.Add((message, DateTime.UtcNow));
            }
            else
            {
                Broadcast(Line(message), except: null);
            }
        }
    }

    /// <summary>Tells other windows a piece of this one's story. One that cannot go out now is lost: old news helps nobody.</summary>
    public void SendStory(GroupStory story)
    {
        if (IsHost)
        {
            Deliver(story);
        }
        else
        {
            Broadcast(Line(story), except: null);
        }
    }

    /// <summary>Host only.</summary>
    private void Deliver(GroupStory story)
    {
        var line = Line(story);
        List<Peer> readers;
        lock (_seats)
        {
            readers = _seats.Where(seat => story.To.Contains(seat.Id)).Select(seat => seat.Peer).ToList();
        }

        if (!Frozen)
        {
            readers.ForEach(reader => reader.Send(line));
        }
    }

    /// <summary>Host only: straight to the windows it is for, or kept for the ones still on their way back.</summary>
    private void Deliver(GroupCommand command)
    {
        lock (_seats)
        {
            foreach (var id in command.To.Distinct())
            {
                var line = Line(command with { To = [id] });
                if (_seats.Find(seat => seat.Id == id).Peer is { } peer)
                {
                    peer.Send(line);
                }
                else if (_unheard.ContainsKey(id))
                {
                    _held.Add((id, line));
                }
            }
        }
    }

    /// <summary>There is a host again, or this is it.</summary>
    private void SendOutbox()
    {
        lock (_seats)
        {
            foreach (var (command, at) in _outbox)
            {
                if (DateTime.UtcNow - at > CommandLife)
                {
                    continue;
                }

                if (IsHost)
                {
                    Deliver(command);
                }
                else
                {
                    Broadcast(Line(command), except: null);
                }
            }

            _outbox.Clear();
        }
    }

    private static string Line(GroupCommand command) => JsonSerializer.Serialize(new GroupMessage(Command: command));

    internal static string Line(GroupStory story) => JsonSerializer.Serialize(new GroupMessage(Story: story), Brief);

    private static readonly JsonSerializerOptions Brief = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault };

    private static string Line(GroupMember status) => JsonSerializer.Serialize(new GroupMessage(status));

    /// <summary>Made once by whichever window needs it first.</summary>
    private static byte[] LoadKey()
    {
        var path = Path.Combine(AppPaths.Root, "group.key");
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.Root);
                var key = RandomNumberGenerator.GetBytes(32);
                using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                file.Write(key);
                return key;
            }
            catch (IOException) when (File.Exists(path))
            {
                try
                {
                    if (File.ReadAllBytes(path) is { Length: 32 } key)
                    {
                        return key;
                    }
                }
                catch (IOException)
                {
                    // Another window is writing it right now.
                }

                Thread.Sleep(20);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                break;
            }
        }

        // No shared key means no group; the game still works.
        return RandomNumberGenerator.GetBytes(32);
    }

    /// <summary>
    /// Each end sends a random number and answers the other's with a hash only the key can make. The
    /// role is part of the hash, so an answer cannot be bounced back at the end it came from.
    /// </summary>
    internal static async Task<bool> ShakeHandsAsync(Peer peer, byte[] key, string greeting, string role, string otherRole, string? hello = null)
    {
        var mine = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        peer.Send(greeting + mine);
        hello ??= await peer.ReadSoonAsync();
        if (hello?.StartsWith(greeting, StringComparison.Ordinal) != true)
        {
            return false;
        }

        var theirs = hello[greeting.Length..].TrimEnd();
        peer.Send(Proof(key, role, theirs, mine));
        return (await peer.ReadSoonAsync())?.TrimEnd() is { } proof &&
               CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(proof), Encoding.UTF8.GetBytes(Proof(key, otherRole, mine, theirs)));
    }

    private static string Proof(byte[] key, string role, string challenge, string own) =>
        Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{role}|{challenge}|{own}")));

    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await WaitForTurnAsync();

                // Another program could own the first port, so there are a few to fall back on.
                var linked = false;
                for (var port = FirstPort; port < FirstPort + 4 && !linked; port++)
                {
                    linked = await UsePortAsync(port);
                }

                if (!linked)
                {
                    await Task.Delay(Random.Shared.Next(500, 1000), _stop.Token);
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException or TimeoutException)
            {
                // The host went away, or this one gave up its port. Go round again.
            }
        }
    }

    /// <summary>After a host goes, the next in line acts at once and the rest give it time to start.</summary>
    private async Task WaitForTurnAsync()
    {
        // The first in the line is the host that went.
        var ahead = _line.IndexOf(_id) - 1;
        if (_line.Count > 0)
        {
            _lastLine = _line;
            _line = [];
        }

        var until = DateTime.UtcNow + TurnWait * Math.Max(0, ahead);
        while (DateTime.UtcNow < until && !IsListening(FirstPort))
        {
            await Task.Delay(25, _stop.Token);
        }
    }

    /// <summary>Hosts or joins on this port until that ends. False if the port is no use.</summary>
    private async Task<bool> UsePortAsync(int port)
    {
        // Windows can keep a port busy for a moment after its owner goes. Moving on too soon would
        // leave some windows on one port and some on another.
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (TryListen(port) is { } listener)
            {
                await HostAsync(listener, port);
                return true;
            }

            switch (await JoinAsync(port))
            {
                case JoinResult.Joined:
                    return true;
                case JoinResult.Stranger:
                    return false;
            }

            await Task.Delay(Random.Shared.Next(50, 150), _stop.Token);
        }

        return false;
    }

    private static bool IsListening(int port)
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(endpoint => endpoint.Port == port);
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
        {
            return true;
        }
    }

    /// <summary>Keeps everyone listed while the host changes.</summary>
    private void ExpectReturns()
    {
        Interlocked.Increment(ref _handovers);
        foreach (var id in _known.Keys.Where(id => id != _id))
        {
            _unheard[id] = 0;
        }
    }

    /// <summary>There is a host again: whoever does not come back soon has gone too.</summary>
    private async Task DropMissingAsync()
    {
        var handover = Volatile.Read(ref _handovers);
        try
        {
            await Task.Delay(ReturnWait, _stop.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (handover != Volatile.Read(ref _handovers))
        {
            return;
        }

        lock (_seats)
        {
            _held.Clear();
        }

        foreach (var id in _unheard.Keys)
        {
            if (_unheard.TryRemove(id, out _))
            {
                Leave(id);
            }
        }
    }

    private void Leave(string id)
    {
        var gone = Line(new GroupMember { Id = id, Gone = true });
        Take(gone);
        if (IsHost)
        {
            Broadcast(gone, except: null);
        }
    }

    private static TcpListener? TryListen(int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        try
        {
            listener.Start();
            return listener;
        }
        catch (SocketException)
        {
            listener.Stop();
            return null;
        }
    }

    private async Task HostAsync(TcpListener listener, int port)
    {
        using var hosting = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        IsHost = true;
        Log.Write($"Passes on for the others, on port {port}.");
        SetQuiet(false);
        SendOutbox();
        _ = DropMissingAsync();
        var upkeep = Task.WhenAll(LookAfterAsync(hosting.Token), LookEarlierAsync(port, hosting));
        try
        {
            while (true)
            {
                var client = await listener.AcceptTcpClientAsync(hosting.Token);
                if (_peers.Count >= MaxPeers)
                {
                    client.Dispose();
                    continue;
                }

                _ = ServeAsync(client, hosting.Token);
            }
        }
        finally
        {
            hosting.Cancel();
            listener.Stop();
            foreach (var peer in _peers.Keys)
            {
                _peers.TryRemove(peer, out _);
                peer.Dispose();
            }

            lock (_seats)
            {
                IsHost = false;
                _seats.Clear();
                _held.Clear();
            }

            ExpectReturns();
            await upkeep;
        }
    }

    /// <summary>Tells the others this host is alive.</summary>
    private async Task LookAfterAsync(CancellationToken hosting)
    {
        try
        {
            while (true)
            {
                var started = Stopwatch.GetTimestamp();
                await Task.Delay(PingEvery, hosting);
                if (Stopwatch.GetElapsedTime(started) is { TotalSeconds: > 2.5 } held)
                {
                    Log.Write($"Was held up for {held.TotalSeconds:0.0} seconds. Threads: {ThreadPool.ThreadCount}, waiting for one: {ThreadPool.PendingWorkItemCount}, spent collecting memory so far: {GC.GetTotalPauseDuration().TotalSeconds:0.0} s.");
                }

                Broadcast("{}", except: null);
            }
        }
        catch (OperationCanceledException)
        {
            // No longer the host.
        }
    }

    /// <summary>
    /// A host on a fallback port goes back to an earlier port when it can, so windows that were ever split up find
    /// each other again.
    /// </summary>
    private async Task LookEarlierAsync(int port, CancellationTokenSource hosting)
    {
        try
        {
            while (true)
            {
                await Task.Delay(LookEvery, hosting.Token);
                for (var earlier = FirstPort; earlier < port; earlier++)
                {
                    if (await IsUsableAsync(earlier))
                    {
                        Log.Write($"Goes back to port {earlier}.");
                        hosting.Cancel();
                        return;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // No longer the host.
        }
    }

    /// <summary>Free, or held by another Ironmantle that answers.</summary>
    private async Task<bool> IsUsableAsync(int port)
    {
        if (TryListen(port) is { } listener)
        {
            listener.Stop();
            return true;
        }

        var (host, _) = await ConnectAsync(port);
        host?.Dispose();
        return host is not null;
    }

    private async Task ServeAsync(TcpClient client, CancellationToken hosting)
    {
        using var peer = new Peer(client, hosting);
        try
        {
            while (Frozen)
            {
                await Task.Delay(50, hosting);
            }

            // Guests speak first, and so do scripts, which only ever get to read.
            if (await peer.ReadSoonAsync() is not { } hello)
            {
                return;
            }

            if (hello.Trim().ToLowerInvariant() is ("state" or "watch") and var ask)
            {
                await AnswerScriptAsync(peer, stay: ask == "watch", hosting);
                return;
            }

            // Where a script finds the window of this character, for panels and messages.
            if (hello.Trim() is var wanted && wanted.StartsWith("port ", StringComparison.OrdinalIgnoreCase))
            {
                var port = Everyone().Find(member => member.Name.Equals(wanted[5..].Trim(), StringComparison.OrdinalIgnoreCase))?.ScriptPort ?? 0;
                peer.Send(port.ToString(System.Globalization.CultureInfo.InvariantCulture));
                await peer.FinishAsync();
                return;
            }

            if (!await ShakeHandsAsync(peer, Key, Greeting, "host", "guest", hello))
            {
                return;
            }

            _peers[peer] = 0;
            foreach (var line in _known.Values)
            {
                peer.Send(line);
            }

            while (await peer.ReadAsync() is { } line)
            {
                if (Take(line) is not { } message)
                {
                    continue;
                }

                if (message.Command is { } command)
                {
                    Deliver(command);
                    continue;
                }

                if (message.Story is { } story)
                {
                    Deliver(story);
                    continue;
                }

                Broadcast(line, except: peer);
                if (message.Status is { } status)
                {
                    Seat(status.Id, peer, hosting);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException or TimeoutException)
        {
            // That window closed.
        }
        finally
        {
            _peers.TryRemove(peer, out _);
            if (!hosting.IsCancellationRequested)
            {
                List<string> left;
                lock (_seats)
                {
                    left = _seats.Where(seat => seat.Peer == peer).Select(seat => seat.Id).ToList();
                    _seats.RemoveAll(seat => seat.Peer == peer);
                }

                left.ForEach(Leave);
                ShareLine();
            }
        }
    }

    /// <summary>
    /// Sends a script everyone's state, one line each. One that stays then gets the line of whoever
    /// changes, and "-Name" for whoever leaves.
    /// </summary>
    private async Task AnswerScriptAsync(Peer peer, bool stay, CancellationToken hosting)
    {
        if (!stay)
        {
            foreach (var member in Everyone())
            {
                peer.Send(GroupState.Encode(member, DateTime.UtcNow));
            }

            await peer.FinishAsync();
            return;
        }

        if (_watchers.Count >= MaxPeers)
        {
            return;
        }

        var wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        _watchers[peer] = wake;
        wake.Writer.TryWrite(true);
        _ = EndWhenClosedAsync();
        try
        {
            var told = new Dictionary<string, string>();
            await foreach (var _ in wake.Reader.ReadAllAsync(hosting))
            {
                var now = Everyone();
                foreach (var name in told.Keys.Except(now.Select(member => member.Name)).ToList())
                {
                    told.Remove(name);
                    peer.Send("-" + name);
                }

                foreach (var member in now)
                {
                    // Against a fixed time, or the seconds ticking down would count as a change.
                    var state = GroupState.Encode(member, DateTime.UnixEpoch);
                    if (told.GetValueOrDefault(member.Name) != state)
                    {
                        told[member.Name] = state;
                        peer.Send(GroupState.Encode(member, DateTime.UtcNow));
                    }
                }
            }
        }
        finally
        {
            _watchers.TryRemove(peer, out _);
        }

        async Task EndWhenClosedAsync()
        {
            try
            {
                while (await peer.ReadAsync() is not null)
                {
                    // Nothing more to ask for.
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
            {
                // The script ended.
            }

            wake.Writer.TryComplete();
        }
    }

    private void WakeWatchers()
    {
        foreach (var wake in _watchers.Values)
        {
            wake.Writer.TryWrite(true);
        }
    }

    /// <summary>Puts a window at the end of the line the first time it says who it is.</summary>
    private void Seat(string id, Peer peer, CancellationToken hosting)
    {
        lock (_seats)
        {
            var at = _seats.FindIndex(seat => seat.Id == id);
            if (hosting.IsCancellationRequested || (at >= 0 && _seats[at].Peer == peer))
            {
                return;
            }

            if (at >= 0)
            {
                // It came back before its old connection was noticed to be dead.
                _seats[at] = (id, peer);
            }
            else
            {
                _seats.Add((id, peer));
            }

            foreach (var held in _held.Where(held => held.To == id))
            {
                peer.Send(held.Line);
            }

            _held.RemoveAll(held => held.To == id);
        }

        ShareLine();
    }

    private void ShareLine()
    {
        lock (_seats)
        {
            var order = _seats.Select(seat => seat.Id).OrderBy(id => _lastLine.IndexOf(id) is >= 0 and var place ? place : int.MaxValue);
            Broadcast(JsonSerializer.Serialize(new GroupMessage(Line: [_id, .. order])), except: null);
        }
    }

    private enum JoinResult
    {
        Joined,

        /// <summary>Nobody answered, or they hung up: a host that is just starting or just going.</summary>
        Nobody,

        /// <summary>Another program, or an Ironmantle that has frozen.</summary>
        Stranger
    }

    /// <summary>A connection to the host on this port once both ends have proved themselves.</summary>
    private async Task<(Peer? Host, JoinResult Result)> ConnectAsync(int port)
    {
        // Windows takes two seconds to refuse a connection, so look first.
        if (!IsListening(port))
        {
            return (null, JoinResult.Nobody);
        }

        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, port, _stop.Token).AsTask().WaitAsync(GreetingWait, _stop.Token);
        }
        catch (Exception ex) when (ex is SocketException or TimeoutException)
        {
            client.Dispose();
            return (null, ex is TimeoutException ? JoinResult.Stranger : JoinResult.Nobody);
        }

        var host = new Peer(client, _stop.Token) { Patience = DateTime.UtcNow - _frozenAt < CommandLife ? FrozenWait : GreetingWait };
        if (await ShakeHandsAsync(host, Key, Greeting, "guest", "host"))
        {
            return (host, JoinResult.Joined);
        }

        host.Dispose();
        return (null, host.HungUp ? JoinResult.Nobody : JoinResult.Stranger);
    }

    /// <summary>Stays with the host on this port until it goes.</summary>
    private async Task<JoinResult> JoinAsync(int port)
    {
        var (connected, result) = await ConnectAsync(port);
        if (connected is null)
        {
            return result;
        }

        using var host = connected;
        try
        {
            lock (_seats)
            {
                _peers[host] = 0;
                host.Send(_known[_id]);
                SendOutbox();
            }

            _ = DropMissingAsync();
            Log.Write($"Joined the window on port {port}.");
            while (await ReadFromHostAsync(host) is { } line)
            {
                Take(line);
                SetQuiet(false);
            }

            Log.Write("The window that passes on has gone.");
            return JoinResult.Joined;
        }
        finally
        {
            _peers.TryRemove(host, out _);
            if (_line is [var last, ..])
            {
                Leave(last);
            }

            // Everyone will introduce themselves again to whoever listens next.
            ExpectReturns();
        }
    }

    /// <summary>Throws when the host has been quiet for too long.</summary>
    private async Task<string?> ReadFromHostAsync(Peer host)
    {
        var reading = host.ReadAsync();

        // Versions before 1.0.5 neither keep a line nor say they are alive.
        if (_line.Count == 0)
        {
            return await reading.WaitAsync(_stop.Token);
        }

        try
        {
            return await reading.WaitAsync(QuietNotice, _stop.Token);
        }
        catch (TimeoutException)
        {
            SetQuiet(true);
        }

        try
        {
            return await reading.WaitAsync(QuietLimit - QuietNotice, _stop.Token);
        }
        catch (TimeoutException)
        {
            Log.Write($"The window that passes on has said nothing for {QuietLimit.TotalSeconds:0} seconds. Going on without it.");
            _frozenAt = DateTime.UtcNow;
            throw;
        }
    }

    private void SetQuiet(bool quiet)
    {
        if (quiet != _quiet)
        {
            _quiet = quiet;
            Log.Write(quiet ? "The window that passes on is quiet." : "There is a link again.");
            Quiet?.Invoke(quiet);
        }
    }

    private GroupMessage? Take(string line)
    {
        GroupMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<GroupMessage>(line);
        }
        catch (JsonException)
        {
            return null;
        }

        if (message?.Command is { From: not null, To: not null, Text.Length: > 0 } command)
        {
            if (command.To.Contains(_id))
            {
                CommandReceived?.Invoke(command);
            }

            return message;
        }

        if (message?.Story is { Who: not null, Room: not null, To: not null, Lines: not null } story)
        {
            if (story.To.Contains(_id))
            {
                StoryReceived?.Invoke(story);
            }

            return message;
        }

        if (message?.Line is { Count: > 0 and <= MaxPeers + 1 } order)
        {
            if (!IsHost)
            {
                _line = order;
            }

            return null;
        }

        if (message?.Status is not { Id.Length: > 0 and < 64, Name.Length: < 64, Indicators: not null, Injuries: not null } member || member.Id == _id)
        {
            return null;
        }

        _unheard.TryRemove(member.Id, out _);
        if (member.Gone)
        {
            _known.TryRemove(member.Id, out _);
        }
        else
        {
            _known[member.Id] = line;
        }

        WakeWatchers();
        MemberChanged?.Invoke(member);
        return message;
    }

    private void Broadcast(string line, Peer? except)
    {
        foreach (var peer in _peers.Keys)
        {
            if (peer != except && !Frozen)
            {
                peer.Send(line);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _running.ConfigureAwait(false);
    }

    /// <summary>One connection. Writes are queued so a stuck window cannot hold up the others.</summary>
    internal sealed class Peer : IDisposable
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly CancellationTokenSource _stop;
        private readonly CancellationToken _token;
        private readonly Channel<string> _outgoing = Channel.CreateBounded<string>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropOldest });
        private readonly byte[] _buffer;
        private readonly Task _writing;
        private int _filled;

        public Peer(TcpClient client, CancellationToken stop, int longest = MaxLine)
        {
            _buffer = new byte[longest];
            _client = client;
            _client.NoDelay = true;
            _stream = client.GetStream();
            _stop = CancellationTokenSource.CreateLinkedTokenSource(stop);
            _token = _stop.Token;
            _writing = WriteAsync();
        }

        /// <summary>How long the other end gets to answer in the handshake.</summary>
        public TimeSpan Patience { get; init; } = GreetingWait;

        public void Send(string line) => _outgoing.Writer.TryWrite(line);

        /// <summary>Waits until everything queued has gone out.</summary>
        public Task FinishAsync()
        {
            _outgoing.Writer.TryComplete();
            return _writing.WaitAsync(GreetingWait, _token);
        }

        /// <summary>The other end closed the connection during the handshake.</summary>
        public bool HungUp { get; private set; }

        /// <summary>For the handshake: null if nothing sensible comes back in time.</summary>
        public async Task<string?> ReadSoonAsync()
        {
            try
            {
                var line = await ReadAsync().WaitAsync(Patience, _token);
                HungUp = line is null;
                return line;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException)
            {
                HungUp = ex is IOException;
                return null;
            }
        }

        /// <summary>The next line, or null when the other end hangs up or sends something absurdly long.</summary>
        public async Task<string?> ReadAsync()
        {
            while (true)
            {
                var end = Array.IndexOf(_buffer, (byte)'\n', 0, _filled);
                if (end >= 0)
                {
                    var line = Encoding.UTF8.GetString(_buffer, 0, end);
                    _filled -= end + 1;
                    Buffer.BlockCopy(_buffer, end + 1, _buffer, 0, _filled);
                    return line;
                }

                if (_filled == _buffer.Length)
                {
                    return null;
                }

                var read = await _stream.ReadAsync(_buffer.AsMemory(_filled), _token);
                if (read == 0)
                {
                    return null;
                }

                _filled += read;
            }
        }

        private async Task WriteAsync()
        {
            try
            {
                await foreach (var line in _outgoing.Reader.ReadAllAsync(_token))
                {
                    await _stream.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), _token);
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // The reading side notices and cleans up.
            }
        }

        public void Dispose()
        {
            _stop.Cancel();
            _client.Dispose();
        }
    }
}
