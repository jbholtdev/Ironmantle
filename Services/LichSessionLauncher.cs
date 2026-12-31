using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Ironmantle.Models;

namespace Ironmantle.Services;

/// <summary>
/// Starts Lich without a front end and has it listen for us. Lich is handed the one-time login
/// ticket in a launch file, the same way the Simutronics launcher does it; it never sees the password.
/// </summary>
public static class LichSessionLauncher
{
    public const string Host = "127.0.0.1";

    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Extra Lich options from IRONMANTLE_LICH_ARGS.</summary>
    private static string[] ExtraOptions => (Environment.GetEnvironmentVariable("IRONMANTLE_LICH_ARGS") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The scripts folder those options move Lich to, if they do.</summary>
    public static string? ScriptsOption => Array.Find(ExtraOptions, option => option.StartsWith("--scripts=", StringComparison.Ordinal))?["--scripts=".Length..];

    private static string SessionFolder => Path.Combine(AppPaths.Root, "lich-sessions");

    /// <summary>Starts Lich for a character and returns the port to attach to.</summary>
    public static async Task<int> StartAsync(SimuLaunchInfo login, string? lichPath, string? rubyPath, string? dataDir, CancellationToken cancellationToken)
    {
        var script = FindLich(lichPath)
                     ?? throw new InvalidOperationException("Could not find lich.rbw. Use Find Lich on the login screen to show where it is.");
        var port = ReservePort();
        var ticket = Path.Combine(Path.GetTempPath(), $"ironmantle-{Guid.NewGuid():N}.sal");
        try
        {
            await File.WriteAllLinesAsync(
                ticket,
                [
                    "GAME=STORM",
                    login.GameCode.StartsWith("DR", StringComparison.OrdinalIgnoreCase) ? "GAMECODE=DR" : "GAMECODE=GS",
                    $"GAMEHOST={login.RawGameHost}",
                    $"GAMEPORT={login.RawGamePort}",
                    $"KEY={login.LoginKey}"
                ],
                cancellationToken);

            using var process = StartRuby(script, rubyPath, dataDir, ticket, port);
            var waited = Stopwatch.StartNew();
            try
            {
                while (!IsListening(port))
                {
                    if (process.HasExited)
                    {
                        throw new InvalidOperationException($"Lich stopped while starting. Its newest log is in {Path.Combine(Path.GetDirectoryName(script)!, "temp")}.");
                    }

                    if (waited.Elapsed > StartTimeout)
                    {
                        throw new TimeoutException($"Lich did not start within {StartTimeout.TotalSeconds:0} seconds.");
                    }

                    // Short, so we attach before the game's opening text goes by.
                    await Task.Delay(40, cancellationToken);
                }
            }
            catch
            {
                // Nobody is attached to it, so do not leave it running unseen.
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }

                throw;
            }

            Remember(new Session(login.CharacterName, login.GameCode, port, process.Id, process.StartTime.ToUniversalTime()));
            return port;
        }
        finally
        {
            TryDelete(ticket);
        }
    }

    /// <summary>
    /// The port of a Lich we started earlier for this character that is still in the game with
    /// no window attached, which is what a crash leaves behind. Null when there is none.
    /// </summary>
    public static int? FindAbandoned(string character, string gameCode)
    {
        if (!Directory.Exists(SessionFolder))
        {
            return null;
        }

        int? found = null;
        foreach (var file in Directory.GetFiles(SessionFolder, "*.json"))
        {
            Session? session;
            try
            {
                session = JsonSerializer.Deserialize<Session>(File.ReadAllText(file));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (session is null || !IsRunning(session))
            {
                TryDelete(file);
            }
            else if (session.Character.Equals(character, StringComparison.OrdinalIgnoreCase) &&
                     session.GameCode.Equals(gameCode, StringComparison.OrdinalIgnoreCase) &&
                     IsListening(session.Port) && !HasClient(session.Port))
            {
                found = session.Port;
            }
        }

        return found;
    }

    public static string? FindLich(string? overridePath)
    {
        foreach (var candidate in new[] { overridePath, Environment.GetEnvironmentVariable("IRONMANTLE_LICH_PATH"), AppPaths.FindLichRoot() })
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            var path = Path.GetFullPath(candidate);
            path = Directory.Exists(path) ? Path.Combine(path, "lich.rbw") : path;
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private static Process StartRuby(string script, string? rubyPath, string? dataDir, string ticket, int port)
    {
        foreach (var ruby in RubyCandidates(rubyPath))
        {
            var start = new ProcessStartInfo
            {
                FileName = ruby,
                WorkingDirectory = Path.GetDirectoryName(script)!,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            start.ArgumentList.Add(script);
            start.ArgumentList.Add(ticket);
            start.ArgumentList.Add("--without-frontend");
            start.ArgumentList.Add("--stormfront");
            start.ArgumentList.Add($"--detachable-client={port}");
            // Lich that can tell us which scripts run, instead of being asked every two seconds.
            if (File.Exists(Path.Combine(Path.GetDirectoryName(script)!, "lib", "common", "script_list_feed.rb")))
            {
                start.ArgumentList.Add("--frontend-caps=script_list");
            }

            if (!string.IsNullOrWhiteSpace(dataDir))
            {
                start.ArgumentList.Add($"--data={Path.GetFullPath(dataDir)}");
            }

            // Extra Lich options, for anyone who needs them (and for tests), separated by '|'.
            foreach (var extra in ExtraOptions)
            {
                start.ArgumentList.Add(extra);
            }

            try
            {
                if (Process.Start(start) is { } process)
                {
                    return process;
                }
            }
            catch (Win32Exception)
            {
                // Not there; try the next one.
            }
        }

        throw new InvalidOperationException("Could not find Ruby to run Lich. Start Ironmantle with --ruby-path to point at rubyw.exe.");
    }

    internal static IEnumerable<string> RubyCandidates(string? overridePath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            return [overridePath];
        }

        if (!OperatingSystem.IsWindows())
        {
            return ["ruby"];
        }

        // Where the Lich installer puts Ruby, newest version first.
        const string installed = @"C:\Ruby4Lich5";
        var versions = Directory.Exists(installed)
            ? Directory.GetDirectories(installed)
                .OrderByDescending(folder => Version.TryParse(Path.GetFileName(folder), out var version) ? version : new Version())
                .Append(installed)
                .Select(folder => Path.Combine(folder, "bin", "rubyw.exe"))
                .Where(File.Exists)
            : [];
        return versions.Append("rubyw.exe");
    }

    private static int ReservePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    // Asking Windows beats trying to connect: a refused local connection takes two seconds to fail.
    /// <summary>The process of the Lich we started that listens on a port, or null.</summary>
    public static int? ProcessOn(int port)
    {
        try
        {
            return Directory.GetFiles(SessionFolder, "*.json").Select(file => JsonSerializer.Deserialize<Session>(File.ReadAllText(file)))
                .FirstOrDefault(session => session?.Port == port && IsRunning(session))?.ProcessId;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsListening(int port) =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(endpoint => endpoint.Port == port);

    private static bool HasClient(int port) =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections()
            .Any(connection => connection.LocalEndPoint.Port == port && connection.State == TcpState.Established);

    private static bool IsRunning(Session session)
    {
        try
        {
            using var process = Process.GetProcessById(session.ProcessId);
            return Math.Abs((process.StartTime.ToUniversalTime() - session.StartedUtc).TotalSeconds) < 2;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    private static void Remember(Session session)
    {
        try
        {
            Directory.CreateDirectory(SessionFolder);
            File.WriteAllText(Path.Combine(SessionFolder, $"{session.ProcessId}.json"), JsonSerializer.Serialize(session));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only costs us finding this session again after a crash.
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed record Session(string Character, string GameCode, int Port, int ProcessId, DateTime StartedUtc);
}
