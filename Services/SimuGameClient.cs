using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Ironmantle.Services;

public sealed class SimuGameClient : IGameLink
{
    public const string ClientString = "/FE:WRAYTH /VERSION:1.0.1.28 /P:WIN_UNKNOWN /XML";
    private const string CommandPrefix = "<c>";

    private TcpClient? _client;
    private NetworkStream? _stream;
    private CancellationTokenSource? _lifetime;
    private Task? _readLoop;
    private bool _disposed;

    public event Action<string>? ChunkReceived;

    public event Action<string>? StatusChanged;

    public event Action? Disconnected;

    public bool IsConnected { get; private set; }

    public async Task ConnectAsync(string host, int port, string loginKey, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();

        _client = new TcpClient();
        _client.NoDelay = true;
        await _client.ConnectAsync(host, port, cancellationToken);

        _stream = _client.GetStream();
        IsConnected = true;
        StatusChanged?.Invoke($"Connected directly to game server on {host}:{port}.");

        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _readLoop = Task.Run(() => ReadLoopAsync(_lifetime.Token), _lifetime.Token);

        await WriteRawLineAsync(loginKey, cancellationToken);
        await WriteRawLineAsync(ClientString, cancellationToken);
        await Task.Delay(TimeSpan.FromMilliseconds(300), cancellationToken);
        await WriteRawLineAsync(CommandPrefix, cancellationToken);
        await Task.Delay(TimeSpan.FromMilliseconds(300), cancellationToken);
        await WriteRawLineAsync(CommandPrefix, cancellationToken);
    }

    public async Task SendCommandAsync(string command, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (!IsConnected || _stream is null || string.IsNullOrWhiteSpace(command))
        {
            return;
        }

        var payload = command.StartsWith(CommandPrefix, StringComparison.Ordinal)
            ? command
            : $"{CommandPrefix}{command}";

        await WriteRawLineAsync(payload, cancellationToken);
    }

    private async Task WriteRawLineAsync(string payload, CancellationToken cancellationToken)
    {
        if (_stream is null || string.IsNullOrWhiteSpace(payload))
        {
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(payload + "\r\n");
        await _stream.WriteAsync(bytes, cancellationToken);
        await _stream.FlushAsync(cancellationToken);
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        var chars = new char[4096];
        // Remembers half a character at the end of one read until the rest comes.
        var decoder = Encoding.UTF8.GetDecoder();

        try
        {
            while (!cancellationToken.IsCancellationRequested && _stream is not null)
            {
                var read = await _stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                var count = decoder.GetChars(buffer, 0, read, chars, 0);
                ChunkReceived?.Invoke(new string(chars, 0, count));
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke($"Game connection closed: {ex.Message}");
        }
        finally
        {
            IsConnected = false;
            Disconnected?.Invoke();
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        IsConnected = false;

        if (_lifetime is not null)
        {
            await _lifetime.CancelAsync();
            _lifetime.Dispose();
            _lifetime = null;
        }

        if (_readLoop is not null)
        {
            try
            {
                await _readLoop;
            }
            catch
            {
                // Ignore shutdown errors.
            }
        }

        _stream?.Dispose();
        _client?.Dispose();
    }
}
