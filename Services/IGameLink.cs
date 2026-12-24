using System;
using System.Threading;
using System.Threading.Tasks;

namespace Ironmantle.Services;

/// <summary>A live game session, either straight to the game server or through Lich.</summary>
public interface IGameLink : IAsyncDisposable
{
    event Action<string>? ChunkReceived;

    event Action<string>? StatusChanged;

    event Action? Disconnected;

    bool IsConnected { get; }

    Task SendCommandAsync(string command, CancellationToken cancellationToken = default);
}
