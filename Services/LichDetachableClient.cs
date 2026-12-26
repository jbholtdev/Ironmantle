using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Ironmantle.Services;

/// <summary>Attaches to a Lich that runs without a front end of its own, over its detachable-client port.</summary>
public sealed class LichDetachableClient : IGameLink
{
    private static readonly TimeSpan QuitWait = TimeSpan.FromSeconds(5);

    private TcpClient? _client;
    private NetworkStream? _stream;
    private CancellationTokenSource? _lifetime;
    private Task? _readLoop;
    private bool _disposed;

    public event Action<string>? ChunkReceived;

    public event Action<string>? StatusChanged;

    public event Action? Disconnected;

    public bool IsConnected { get; private set; }

    public bool IsLich => true;

    public async Task ConnectAsync(string host, int port, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _client = new TcpClient { NoDelay = true };
        await _client.ConnectAsync(host, port, cancellationToken);
        _stream = _client.GetStream();

        // Lich reads this line itself; scripts use it to bring the window to the front.
        await WriteLineAsync($"SET_FRONTEND_PID {Environment.ProcessId}", cancellationToken);
        IsConnected = true;

        // Not linked to the app's token: the loop must keep reading while Lich shuts down.
        _lifetime = new CancellationTokenSource();
        _readLoop = Task.Run(() => ReadLoopAsync(_lifetime.Token), CancellationToken.None);
    }

    public async Task SendCommandAsync(string command, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsConnected && !string.IsNullOrWhiteSpace(command))
        {
            await WriteLineAsync(command, cancellationToken);
        }
    }

    private async Task WriteLineAsync(string line, CancellationToken cancellationToken)
    {
        if (_stream is not null)
        {
            await _stream.WriteAsync(Encoding.UTF8.GetBytes(line + "\r\n"), cancellationToken);
        }
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        var bytes = new byte[8192];
        var chars = new char[8192];
        // A stateful decoder, so a character split across two reads survives.
        var decoder = Encoding.UTF8.GetDecoder();

        try
        {
            while (_stream is not null)
            {
                var read = await _stream.ReadAsync(bytes, cancellationToken);
                if (read == 0)
                {
                    break;
                }

                var count = decoder.GetChars(bytes, 0, read, chars, 0);
                ChunkReceived?.Invoke(new string(chars, 0, count));
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke($"Lost the connection to Lich: {ex.Message}");
        }
        finally
        {
            IsConnected = false;

            // Let go of the port: a Lich that is still in the game can then be picked up again,
            // where a second login would throw the character out.
            _client?.Dispose();
            Disconnected?.Invoke();
        }
    }

    /// <summary>
    /// Logs the character out. Lich would otherwise stay in the game with nobody watching.
    /// "quit" lets it stop scripts and save their settings first, and we keep reading until
    /// it hangs up so the command cannot be lost with the socket.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (IsConnected && _readLoop is not null)
        {
            try
            {
                await WriteLineAsync("quit", CancellationToken.None).ConfigureAwait(false);
                await _readLoop.WaitAsync(QuitWait).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or ObjectDisposedException)
            {
                // Lich is already gone, or still saving. Either way it has the command.
            }
        }

        IsConnected = false;
        _lifetime?.Cancel();
        _stream?.Dispose();
        _client?.Dispose();
    }
}
