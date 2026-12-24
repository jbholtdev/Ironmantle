using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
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
/// If it closes, the rest go through the same steps and one of them takes over.
/// Windows run commands they receive, so it is loopback only and both ends must prove they can read
/// the key in this user's data folder before anything else is listened to.
/// </summary>
public sealed class LocalGroup : IAsyncDisposable
{
    private const string Greeting = "ironmantle-group 2 ";
    private const int MaxLine = 16 * 1024;
    private const int MaxPeers = 40;
    private static readonly TimeSpan GreetingWait = TimeSpan.FromSeconds(3);

    private static readonly int FirstPort =
        int.TryParse(Environment.GetEnvironmentVariable("IRONMANTLE_GROUP_PORT"), out var custom) ? custom : 47116;

    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<string, string> _known = new();
    private readonly ConcurrentDictionary<Peer, byte> _peers = new();
    private readonly byte[] _key = LoadKey();
    private readonly string _id = Guid.NewGuid().ToString("N");

    /// <summary>This window's id, as the others know it.</summary>
    public string Id => _id;
    private Task _running = Task.CompletedTask;

    /// <summary>Someone's status changed, or their window closed. Raised off the UI thread.</summary>
    public event Action<GroupMember>? MemberChanged;

    /// <summary>Another window wants this one to run something. Raised off the UI thread.</summary>
    public event Action<GroupCommand>? CommandReceived;

    public bool IsHost { get; private set; }

    public void Start() => _running = Task.Run(RunAsync);

    /// <summary>Tells the others about this window. Repeats are not sent.</summary>
    public void Publish(GroupMember member)
    {
        var line = Line(member with { Id = _id });
        if (_known.TryGetValue(_id, out var last) && last == line)
        {
            return;
        }

        _known[_id] = line;
        Broadcast(line, except: null);
    }

    public void SendCommand(string from, IEnumerable<string> windows, string command) =>
        Broadcast(JsonSerializer.Serialize(new GroupMessage(Command: new GroupCommand(from, windows.ToList(), command))), except: null);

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
    private async Task<bool> ShakeHandsAsync(Peer peer, bool asHost)
    {
        var mine = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        peer.Send(Greeting + mine);
        if (await peer.ReadSoonAsync() is not { } hello || !hello.StartsWith(Greeting, StringComparison.Ordinal))
        {
            return false;
        }

        var theirs = hello[Greeting.Length..];
        peer.Send(Proof(asHost ? "host" : "guest", theirs, mine));
        return await peer.ReadSoonAsync() is { } proof &&
               CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(proof), Encoding.UTF8.GetBytes(Proof(asHost ? "guest" : "host", mine, theirs)));
    }

    private string Proof(string role, string challenge, string own) =>
        Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{role}|{challenge}|{own}")));

    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                // Another program could own the first port, so there are a few to fall back on.
                for (var port = FirstPort; port < FirstPort + 4; port++)
                {
                    if (TryListen(port) is { } listener)
                    {
                        await HostAsync(listener);
                        break;
                    }

                    if (await JoinAsync(port))
                    {
                        break;
                    }
                }

                // Uneven waits, so the windows left behind do not all grab for the port at once.
                await Task.Delay(Random.Shared.Next(50, 400), _stop.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                // The listener went away. Go round again.
            }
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

    private async Task HostAsync(TcpListener listener)
    {
        IsHost = true;
        try
        {
            while (true)
            {
                var client = await listener.AcceptTcpClientAsync(_stop.Token);
                if (_peers.Count >= MaxPeers)
                {
                    client.Dispose();
                    continue;
                }

                _ = ServeAsync(client);
            }
        }
        finally
        {
            IsHost = false;
            listener.Stop();
            foreach (var peer in _peers.Keys)
            {
                peer.Dispose();
            }
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var peer = new Peer(client, _stop.Token);
        var ids = new HashSet<string>();
        try
        {
            if (!await ShakeHandsAsync(peer, asHost: true))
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

                if (message.Status is { } status)
                {
                    ids.Add(status.Id);
                }

                Broadcast(line, except: peer);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
        {
            // That window closed.
        }
        finally
        {
            _peers.TryRemove(peer, out _);
            foreach (var id in ids)
            {
                var gone = Line(new GroupMember { Id = id, Gone = true });
                Take(gone);
                Broadcast(gone, except: null);
            }
        }
    }

    /// <summary>False if whatever holds the port is not Ironmantle.</summary>
    private async Task<bool> JoinAsync(int port)
    {
        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, port, _stop.Token);
        }
        catch (SocketException)
        {
            client.Dispose();
            return false;
        }

        using var host = new Peer(client, _stop.Token);
        if (!await ShakeHandsAsync(host, asHost: false))
        {
            return false;
        }

        _peers[host] = 0;
        try
        {
            if (_known.TryGetValue(_id, out var mine))
            {
                host.Send(mine);
            }

            while (await host.ReadAsync() is { } line)
            {
                Take(line);
            }

            return true;
        }
        finally
        {
            _peers.TryRemove(host, out _);

            // Everyone will introduce themselves again to whoever listens next.
            foreach (var id in _known.Keys.Where(id => id != _id))
            {
                Take(Line(new GroupMember { Id = id, Gone = true }));
            }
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

        if (message?.Status is not { Id.Length: > 0 and < 64, Name.Length: < 64, Indicators: not null, Injuries: not null } member || member.Id == _id)
        {
            return null;
        }

        if (member.Gone)
        {
            _known.TryRemove(member.Id, out _);
        }
        else
        {
            _known[member.Id] = line;
        }

        MemberChanged?.Invoke(member);
        return message;
    }

    private void Broadcast(string line, Peer? except)
    {
        foreach (var peer in _peers.Keys)
        {
            if (peer != except)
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
    private sealed class Peer : IDisposable
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly CancellationTokenSource _stop;
        private readonly CancellationToken _token;
        private readonly Channel<string> _outgoing = Channel.CreateBounded<string>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropOldest });
        private readonly byte[] _buffer = new byte[MaxLine];
        private int _filled;

        public Peer(TcpClient client, CancellationToken stop)
        {
            _client = client;
            _client.NoDelay = true;
            _stream = client.GetStream();
            _stop = CancellationTokenSource.CreateLinkedTokenSource(stop);
            _token = _stop.Token;
            _ = WriteAsync();
        }

        public void Send(string line) => _outgoing.Writer.TryWrite(line);

        /// <summary>For the handshake: null if nothing sensible comes back in time.</summary>
        public async Task<string?> ReadSoonAsync()
        {
            try
            {
                return await ReadAsync().WaitAsync(GreetingWait, _token);
            }
            catch (Exception ex) when (ex is TimeoutException or IOException)
            {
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
