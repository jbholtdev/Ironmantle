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

    /// <summary>Lich is in between, so commands that start with ; work.</summary>
    bool IsLich => false;

    Task SendCommandAsync(string command, CancellationToken cancellationToken = default);
}
