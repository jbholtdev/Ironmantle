using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Threading;
using Ironmantle.Models;

namespace Ironmantle.Services;

public sealed class LichLoginBridge
{
    private readonly string? _lichPathOverride;
    private readonly string? _rubyPathOverride;

    public LichLoginBridge(string? lichPathOverride, string? rubyPathOverride)
    {
        _lichPathOverride = lichPathOverride;
        _rubyPathOverride = rubyPathOverride;
    }

    public async Task<IReadOnlyList<LoginCharacterInfo>> ListCharactersAsync(
        string accountName,
        string password,
        CancellationToken cancellationToken)
    {
        var response = await InvokeAsync<ListCharactersResponse>(
            [
                "list-characters",
                "--account", accountName,
                "--password-stdin"
            ],
            password,
            cancellationToken);

        if (!response.Ok)
        {
            throw new InvalidOperationException(response.Error ?? "Authentication failed.");
        }

        return response.Characters
            .OrderBy(character => character.CharacterName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<SimuLaunchInfo> AuthenticateAsync(
        string accountName,
        string password,
        string characterName,
        string gameCode,
        CancellationToken cancellationToken)
    {
        var response = await InvokeAsync<LaunchInfoResponse>(
            [
                "launch-info",
                "--account", accountName,
                "--character", characterName,
                "--game-code", gameCode,
                "--password-stdin"
            ],
            password,
            cancellationToken);

        if (!response.Ok || response.LaunchInfo is null)
        {
            throw new InvalidOperationException(response.Error ?? "Authentication failed.");
        }

        var launchInfo = response.LaunchInfo;
        var (gameHost, gamePort) = NormalizeGameEndpoint(launchInfo.RawGameHost, launchInfo.RawGamePort);

        return new SimuLaunchInfo
        {
            CharacterName = string.IsNullOrWhiteSpace(launchInfo.CharacterName) ? characterName : launchInfo.CharacterName,
            GameCode = string.IsNullOrWhiteSpace(launchInfo.GameCode) ? gameCode : launchInfo.GameCode,
            GameName = string.IsNullOrWhiteSpace(launchInfo.GameName) ? gameCode : launchInfo.GameName,
            LoginKey = launchInfo.LoginKey,
            RawGameHost = launchInfo.RawGameHost,
            RawGamePort = launchInfo.RawGamePort,
            GameHost = gameHost,
            GamePort = gamePort
        };
    }

    private async Task<TResponse> InvokeAsync<TResponse>(
        IReadOnlyList<string> arguments,
        string? passwordStdin,
        CancellationToken cancellationToken)
        where TResponse : BridgeResponseBase
    {
        var lichRoot = ResolveLichRoot();
        var rubyPath = ResolveRubyPath(lichRoot);
        var bridgePath = ResolveBridgePath();

        var startInfo = new ProcessStartInfo
        {
            FileName = rubyPath,
            WorkingDirectory = lichRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = passwordStdin is not null,
            CreateNoWindow = true
        };

        startInfo.ArgumentList.Add(bridgePath);
        startInfo.ArgumentList.Add("--lich-root");
        startInfo.ArgumentList.Add(lichRoot);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start Ruby bridge using {rubyPath}.");
        }

        if (passwordStdin is not null)
        {
            await process.StandardInput.WriteAsync(passwordStdin.AsMemory(), cancellationToken);
            process.StandardInput.Close();
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        if (string.IsNullOrWhiteSpace(stdout))
        {
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr)
                ? "Ruby auth bridge returned no output."
                : stderr.Trim());
        }

        var response = JsonSerializer.Deserialize<TResponse>(stdout, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        if (response is null)
        {
            throw new InvalidOperationException("Ruby auth bridge returned unreadable JSON.");
        }

        if (!response.Ok && !string.IsNullOrWhiteSpace(stderr) && string.IsNullOrWhiteSpace(response.Error))
        {
            response.Error = stderr.Trim();
        }

        return response;
    }

    private async Task<TResponse> InvokeAsync<TResponse>(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        where TResponse : BridgeResponseBase
    {
        return await InvokeAsync<TResponse>(arguments, passwordStdin: null, cancellationToken);
    }

    private string ResolveLichRoot()
    {
        if (!string.IsNullOrWhiteSpace(_lichPathOverride))
        {
            var explicitPath = Path.GetFullPath(_lichPathOverride);
            if (Directory.Exists(explicitPath))
            {
                return explicitPath;
            }

            if (File.Exists(explicitPath))
            {
                var directory = Path.GetDirectoryName(explicitPath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    return directory;
                }
            }
        }

        foreach (var root in new[]
                 {
                     Environment.CurrentDirectory,
                     AppContext.BaseDirectory,
                     Path.GetDirectoryName(Environment.ProcessPath ?? string.Empty)
                 })
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            var fullRoot = Path.GetFullPath(root);
            for (var current = new DirectoryInfo(fullRoot); current is not null; current = current.Parent)
            {
                if (File.Exists(Path.Combine(current.FullName, "lich.rbw")))
                {
                    return current.FullName;
                }
            }
        }

        throw new InvalidOperationException("Could not locate the Lich root for Ironmantle auth.");
    }

    private string ResolveBridgePath()
    {
        foreach (var root in new[]
                 {
                     AppContext.BaseDirectory,
                     Environment.CurrentDirectory
                 })
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            var fullRoot = Path.GetFullPath(root);
            var directCandidate = Path.Combine(fullRoot, "Tools", "ironmantle_auth_bridge.rb");
            if (File.Exists(directCandidate))
            {
                return directCandidate;
            }

            for (var current = new DirectoryInfo(fullRoot); current is not null; current = current.Parent)
            {
                var candidate = Path.Combine(current.FullName, "Ironmantle", "Tools", "ironmantle_auth_bridge.rb");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        throw new InvalidOperationException("Could not locate ironmantle_auth_bridge.rb.");
    }

    private string ResolveRubyPath(string lichRoot)
    {
        if (!string.IsNullOrWhiteSpace(_rubyPathOverride))
        {
            return PromoteConsoleRuby(_rubyPathOverride);
        }

        foreach (var candidate in DiscoverRunningRubyCandidates())
        {
            return PromoteConsoleRuby(candidate);
        }

        foreach (var candidate in DiscoverInstalledRubyCandidates(lichRoot))
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return OperatingSystem.IsWindows() ? "ruby.exe" : "ruby";
    }

    internal static string PromoteConsoleRuby(string rubyPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return rubyPath;
        }

        if (!rubyPath.EndsWith("rubyw.exe", StringComparison.OrdinalIgnoreCase))
        {
            return rubyPath;
        }

        var siblingRuby = Path.Combine(Path.GetDirectoryName(rubyPath) ?? string.Empty, "ruby.exe");
        return File.Exists(siblingRuby) ? siblingRuby : rubyPath;
    }

    private static IReadOnlyList<string> DiscoverRunningRubyCandidates()
    {
        var yielded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<string>();

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                var processName = process.ProcessName;
                if (!processName.Equals("ruby", StringComparison.OrdinalIgnoreCase) &&
                    !processName.Equals("rubyw", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var path = process.MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(path) || !yielded.Add(path))
                {
                    continue;
                }

                candidates.Add(path);
            }
            catch (Win32Exception)
            {
                // Ignore processes we cannot inspect.
            }
            catch (InvalidOperationException)
            {
                // Ignore disappearing processes.
            }
            finally
            {
                process.Dispose();
            }
        }

        return candidates;
    }

    private static IReadOnlyList<string> DiscoverInstalledRubyCandidates(string lichRoot)
    {
        var candidates = new List<string>();

        if (OperatingSystem.IsWindows())
        {
            candidates.Add(@"C:\Ruby4Lich5\3.3.4\bin\ruby.exe");
            candidates.Add(@"C:\Ruby4Lich5\bin\ruby.exe");
        }

        if (!string.IsNullOrWhiteSpace(lichRoot))
        {
            var parent = Directory.GetParent(lichRoot)?.FullName;
            if (!string.IsNullOrWhiteSpace(parent))
            {
                candidates.Add(Path.Combine(parent, "Ruby4Lich5", "3.3.4", "bin", "ruby.exe"));
                candidates.Add(Path.Combine(parent, "Ruby4Lich5", "bin", "ruby.exe"));
            }
        }

        return candidates;
    }

    private abstract class BridgeResponseBase
    {
        public bool Ok { get; init; }

        public string? Error { get; set; }
    }

    private sealed class ListCharactersResponse : BridgeResponseBase
    {
        public List<LoginCharacterInfo> Characters { get; init; } = [];
    }

    private sealed class LaunchInfoResponse : BridgeResponseBase
    {
        public LaunchInfoPayload? LaunchInfo { get; init; }
    }

    private sealed class LaunchInfoPayload
    {
        public string CharacterName { get; init; } = string.Empty;

        public string GameCode { get; init; } = "GS4";

        public string GameName { get; init; } = "GemStone IV";

        public string LoginKey { get; init; } = string.Empty;

        public string RawGameHost { get; init; } = string.Empty;

        public int RawGamePort { get; init; }
    }

    private static (string Host, int Port) NormalizeGameEndpoint(string gameHost, int gamePort)
    {
        if (string.Equals(gameHost, "gs-plat.simutronics.net", StringComparison.OrdinalIgnoreCase) && gamePort == 10121)
        {
            return ("storm.gs4.game.play.net", 10124);
        }

        if (string.Equals(gameHost, "gs3.simutronics.net", StringComparison.OrdinalIgnoreCase) && gamePort == 4900)
        {
            return ("storm.gs4.game.play.net", 10024);
        }

        if (string.Equals(gameHost, "gs4.simutronics.net", StringComparison.OrdinalIgnoreCase) && gamePort == 10321)
        {
            return ("storm.gs4.game.play.net", 10324);
        }

        if (string.Equals(gameHost, "prime.dr.game.play.net", StringComparison.OrdinalIgnoreCase) && gamePort == 4901)
        {
            return ("dr.simutronics.net", 11024);
        }

        return (gameHost, gamePort);
    }
}
