using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Ironmantle.Scripting;

namespace Ironmantle.Services;

/// <summary>
/// Ironmantle started once more, out of sight, to run C# scripts or to help the script editor. Whatever goes wrong in
/// there, this window goes on. Messages arrive on another thread.
/// </summary>
internal sealed class ScriptHostProcess : IDisposable
{
    /// <summary>All of a character's scripts together get half a gigabyte.</summary>
    private const string MostMemory = "0x20000000";

    private readonly Process _process;
    private readonly Channel<string> _outgoing = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly StringBuilder _errors = new();
    private int _disposed;

    /// <summary>Ended says why, in a few words. It is not called for one that was disposed of.</summary>
    public ScriptHostProcess(Action<FromHost> heard, Action<string> ended, string? lichData = null)
    {
        var utf8 = new UTF8Encoding(false);
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Ironmantle.exe" : "Ironmantle"), ScriptHost.Switch)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8
        };
        start.Environment["DOTNET_GCHeapHardLimit"] = MostMemory;
        start.Environment["IRONMANTLE_SCRIPT_DATA"] = CSharpScripts.DataFolder;
        start.Environment["IRONMANTLE_LICH_DATA"] = lichData ?? string.Empty;
        _process = Process.Start(start) ?? throw new IOException("The script host did not start.");
        _process.ErrorDataReceived += (_, e) =>
        {
            lock (_errors)
            {
                if (e.Data is { Length: > 0 } && _errors.Length < 200)
                {
                    _errors.Append(e.Data.Trim()).Append(' ');
                }
            }
        };
        _process.BeginErrorReadLine();
        _ = Task.Run(WriteAsync);
        _ = Task.Run(() => ReadAsync(heard, ended));
    }

    public int Id => _process.Id;

    public void Tell(ToHost message) => _outgoing.Writer.TryWrite(Wire.Write(message));

    private async Task WriteAsync()
    {
        try
        {
            await foreach (var line in _outgoing.Reader.ReadAllAsync())
            {
                await _process.StandardInput.WriteAsync(line + "\n");
                if (!_outgoing.Reader.TryPeek(out _))
                {
                    await _process.StandardInput.FlushAsync();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // It ended. The reader finds out too, and says so.
        }
    }

    private async Task ReadAsync(Action<FromHost> heard, Action<string> ended)
    {
        try
        {
            while (await _process.StandardOutput.ReadLineAsync() is { } line)
            {
                try
                {
                    if (Wire.ReadFromHost(line) is { } message)
                    {
                        heard(message);
                    }
                }
                catch (JsonException)
                {
                    // A script wrote to the real output. Not for us.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The same as the end.
        }

        if (Volatile.Read(ref _disposed) == 0)
        {
            await HearOutAsync();
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            string why;
            lock (_errors)
            {
                why = _errors.ToString().Trim();
            }

            ended(why.Contains("Stack overflow", StringComparison.OrdinalIgnoreCase) ? "a script called itself without end"
                : why.Contains("OutOfMemory", StringComparison.OrdinalIgnoreCase) || why.Contains("Out of memory", StringComparison.OrdinalIgnoreCase) ? "the scripts used too much memory"
                : why.Length > 0 ? why : "it closed");
        }
    }

    /// <summary>What it said about its end may arrive after the end itself, later still on a busy computer.</summary>
    private async Task HearOutAsync()
    {
        try
        {
            await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException)
        {
            // Then with what there is.
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _outgoing.Writer.TryComplete();
        try
        {
            _process.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // It has ended already.
        }

        _process.Dispose();
    }
}
