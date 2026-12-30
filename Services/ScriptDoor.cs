using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Ironmantle.Models;
using Ironmantle.Scripting;

namespace Ironmantle.Services;

/// <summary>
/// Where Lich scripts connect to put panels in this window and to pass messages between characters. A
/// script learns the port from the group's host. Loopback only, and a script has to prove that it can
/// read this user's key, as the windows do with each other. Nothing here can run a game command.
/// Each connection does one thing, named by its first line: open a panel, read a form, ask about
/// the panels there are, listen for messages or send one.
/// </summary>
public sealed class ScriptDoor : IAsyncDisposable
{
    private const string Greeting = "ironmantle-script 1 ";
    private const int MaxLine = 256 * 1024;
    private const int MaxScripts = 60;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<LocalGroup.Peer, byte> _listeners = new();
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private Task _running = Task.CompletedTask;
    private int _open;

    /// <summary>Raised off the UI thread, always in order for the same panel.</summary>
    public event Action<ScriptPanel>? PanelOpened;

    public event Action<ScriptPanel>? PanelClosed;

    /// <summary>
    /// Does something with a panel for a script (open, close, dock or popup) and returns how it is then, or with no
    /// id lists them all. Called off the UI thread.
    /// </summary>
    public Func<string?, string?, Task<IReadOnlyList<PanelInfo>>>? PanelsAsked { get; set; }

    /// <summary>0 if there is none.</summary>
    public int Port { get; private set; }

    public void Start()
    {
        try
        {
            // Made now, because a script can only read it, and this may be the first Ironmantle ever.
            _ = LocalGroup.Key;
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _running = Task.Run(RunAsync);
        }
        catch (SocketException)
        {
            // No panels from scripts, then. Everything else works.
        }
    }

    private async Task RunAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                if (Volatile.Read(ref _open) >= MaxScripts)
                {
                    client.Dispose();
                    continue;
                }

                _ = ServeAsync(client);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // Closing.
        }
        finally
        {
            _listener.Stop();
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        Interlocked.Increment(ref _open);
        using var peer = new LocalGroup.Peer(client, _stop.Token, MaxLine);
        try
        {
            if (await peer.ReadSoonAsync() is not { } hello ||
                !await LocalGroup.ShakeHandsAsync(peer, LocalGroup.Key, Greeting, "window", "script", hello) ||
                Parse(await peer.ReadSoonAsync()) is not { } first)
            {
                return;
            }

            if (first.Open is { Id.Length: > 0 and <= 100 } open)
            {
                await ShowAsync(peer, open);
            }
            else if (first.Form is { } text)
            {
                peer.Send(JsonSerializer.Serialize(ReadForm(text), Json));
                await peer.FinishAsync();
            }
            else if (first.Listen)
            {
                _listeners[peer] = 0;
                peer.Send("""{"listening":true}""");
                while (await peer.ReadAsync() is not null)
                {
                    // Only here to be told things.
                }
            }
            else if (first.Panels is { } ask && PanelsAsked is { } answer)
            {
                peer.Send(JsonSerializer.Serialize(new { panels = await answer(ask.Id, ask.Act) }, Json));
                await peer.FinishAsync();
            }
            else if (first.Tell is { } tell)
            {
                var line = JsonSerializer.Serialize(new { message = tell }, Json);
                var told = 0;
                foreach (var listener in _listeners.Keys)
                {
                    listener.Send(line);
                    told++;
                }

                peer.Send(JsonSerializer.Serialize(new { told }));
                await peer.FinishAsync();
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException or TimeoutException)
        {
            // The script ended.
        }
        finally
        {
            _listeners.TryRemove(peer, out _);
            Interlocked.Decrement(ref _open);
        }
    }

    /// <summary>A form as written in the script's file, ready for the script to show and change.</summary>
    private static object ReadForm(string text)
    {
        var (forms, problems) = FormText.Read(text, ruby: true);
        var form = forms.FirstOrDefault() ?? new FormDesign();
        return new
        {
            form.Name,
            form.Title,
            Popup = form.PopUp,
            form.Width,
            Controls = form.Controls().Select(ScriptControl.From),
            Problems = problems.OrderBy(problem => problem.Start).Select(problem => new { problem.Line, problem.Message })
        };
    }

    private async Task ShowAsync(LocalGroup.Peer peer, OpenPanel open)
    {
        var title = string.IsNullOrWhiteSpace(open.Title) ? open.Id : open.Title.Trim();
        var panel = new ScriptPanel(open.Id, title.Length > 40 ? title[..40] : title, open.Script ?? string.Empty,
            (id, value) => peer.Send(JsonSerializer.Serialize(new { id, value }, Json))) 
        {
            PopUp = open.Popup,
            Width = open.Width is > 0 and <= 1400 ? open.Width : 380,
            ClosedByPlayer = open.Form ? () => peer.Send("""{"closed":true}""") : null
        };
        PanelOpened?.Invoke(panel);
        try
        {
            while (await peer.ReadAsync() is { } line)
            {
                var message = Parse(line);
                if (message?.Set is { Id.Length: > 0 and <= 100 } control)
                {
                    panel.Put(control.Id, control);
                }
                else if (message?.Remove is { } gone)
                {
                    panel.Put(gone, null);
                }
            }
        }
        finally
        {
            PanelClosed?.Invoke(panel);
        }
    }

    private static ScriptMessage? Parse(string? line)
    {
        try
        {
            return line is null ? null : JsonSerializer.Deserialize<ScriptMessage>(line, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _running.ConfigureAwait(false);
    }

    private sealed record ScriptMessage(OpenPanel? Open = null, ScriptControl? Set = null, string? Remove = null, bool Listen = false, Told? Tell = null, PanelAsk? Panels = null, string? Form = null);

    private sealed record PanelAsk(string? Id, string? Act);

    private sealed record OpenPanel(string Id, string? Title, string? Script, bool Popup = false, bool Form = false, int Width = 0);

    private sealed record Told(string? From, string? Text);
}
