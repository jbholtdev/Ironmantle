using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Ironmantle.Models;

namespace Ironmantle.Services;

public sealed class SimuAuthClient
{
    private const string EAccessHost = "eaccess.play.net";
    private const int EAccessPort = 7910;
    private const string EAccessFingerprint = "10B737E661987D15BC5C8245E3F8B78291D41ED8ABC76672ECB02FE78ED0218A";
    // Lich's eaccess client does a single sysread(8192) for each request/response pair.
    // Mirror that behavior rather than trying to infer SSL packet boundaries via TcpClient.Available.
    private const int PacketSize = 8192;
    private static readonly DebugLog AuthLog = new("auth-debug");
    private static readonly Regex SessionKeyRegex = new(@"KEY\t(?<key>[^\t\r\n]+)\t", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SubscriptionRegex = new(@"NORMAL|PREMIUM|TRIAL|INTERNAL|FREE", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public async Task<IReadOnlyList<LoginCharacterInfo>> ListCharactersAsync(
        string accountName,
        string password,
        CancellationToken cancellationToken)
    {
        var normalizedAccount = NormalizeAccount(accountName);
        await using var connection = await OpenConnectionAsync(cancellationToken);

        await AuthenticateAccountAsync(connection, normalizedAccount, password, cancellationToken);
        var gamesResponse = await SendAndReadAsync(connection, "M\n", "M", cancellationToken);

        var characters = new List<LoginCharacterInfo>();
        foreach (var (gameCode, gameName) in ParseGames(gamesResponse))
        {
            var frontendResponse = await SendAndReadAsync(connection, $"N\t{gameCode}\n", $"N game={gameCode}", cancellationToken);
            if (!frontendResponse.Contains("STORM", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var subscription = await SendAndReadAsync(connection, $"F\t{gameCode}\n", $"F game={gameCode}", cancellationToken);
            if (!SubscriptionRegex.IsMatch(subscription))
            {
                continue;
            }

            await SendAndReadAsync(connection, $"G\t{gameCode}\n", $"G game={gameCode}", cancellationToken);
            await SendAndReadAsync(connection, $"P\t{gameCode}\n", $"P game={gameCode}", cancellationToken);
            var members = await SendAndReadAsync(connection, "C\n", $"C game={gameCode}", cancellationToken);

            foreach (var (characterCode, characterName) in ParseCharacters(members))
            {
                characters.Add(new LoginCharacterInfo
                {
                    CharacterName = characterName,
                    CharacterCode = characterCode,
                    GameCode = gameCode,
                    GameName = gameName
                });
            }
        }

        return characters
            .OrderBy(character => character.GameCode is "GS3" or "GS4" ? 0 : 1)
            .ThenBy(character => character.GameName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(character => character.CharacterName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<SimuLaunchInfo> AuthenticateAsync(
        string accountName,
        string password,
        string characterName,
        string gameCode,
        CancellationToken cancellationToken)
    {
        var normalizedAccount = NormalizeAccount(accountName);
        var normalizedCharacter = characterName.Trim();
        var normalizedGameCode = string.IsNullOrWhiteSpace(gameCode) ? "GS4" : gameCode.Trim().ToUpperInvariant();

        await using var connection = await OpenConnectionAsync(cancellationToken);

        await AuthenticateAccountAsync(connection, normalizedAccount, password, cancellationToken);
        await SendAndReadAsync(connection, "M\n", "M", cancellationToken);

        var subscription = await SendAndReadAsync(connection, $"F\t{normalizedGameCode}\n", $"F game={normalizedGameCode}", cancellationToken);
        if (!SubscriptionRegex.IsMatch(subscription))
        {
            throw new InvalidOperationException($"Account is not authorized for {normalizedGameCode}.");
        }

        await SendAndReadAsync(connection, $"G\t{normalizedGameCode}\n", $"G game={normalizedGameCode}", cancellationToken);
        await SendAndReadAsync(connection, $"P\t{normalizedGameCode}\n", $"P game={normalizedGameCode}", cancellationToken);
        var members = await SendAndReadAsync(connection, "C\n", $"C game={normalizedGameCode}", cancellationToken);

        var selectedCharacter = ParseCharacters(members)
            .FirstOrDefault(character => character.CharacterName.Equals(normalizedCharacter, StringComparison.OrdinalIgnoreCase));

        if (string.IsNullOrWhiteSpace(selectedCharacter.CharacterCode))
        {
            throw new InvalidOperationException($"Character '{normalizedCharacter}' was not found for {normalizedGameCode}.");
        }

        var launchResponse = await SendAndReadAsync(
            connection,
            $"L\t{selectedCharacter.CharacterCode}\tSTORM\n",
            $"L char-code={selectedCharacter.CharacterCode} frontend=STORM",
            cancellationToken);
        if (!launchResponse.StartsWith("L\tOK\t", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Unexpected launch response: {launchResponse.Trim()}");
        }

        var launchData = ParseLaunchData(launchResponse["L\tOK\t".Length..]);
        if (!launchData.TryGetValue("KEY", out var loginKey) || string.IsNullOrWhiteSpace(loginKey))
        {
            throw new InvalidOperationException("Authentication succeeded but no login key was returned.");
        }

        if (!launchData.TryGetValue("GAMEHOST", out var rawHost) || string.IsNullOrWhiteSpace(rawHost))
        {
            throw new InvalidOperationException("Authentication succeeded but no game host was returned.");
        }

        if (!launchData.TryGetValue("GAMEPORT", out var rawPortValue) || !int.TryParse(rawPortValue, out var rawPort))
        {
            throw new InvalidOperationException("Authentication succeeded but no valid game port was returned.");
        }

        var (gameHost, gamePort) = NormalizeGameEndpoint(rawHost, rawPort);

        return new SimuLaunchInfo
        {
            CharacterName = normalizedCharacter,
            GameCode = normalizedGameCode,
            GameName = ResolveGameName(normalizedGameCode),
            LoginKey = loginKey,
            RawGameHost = rawHost,
            RawGamePort = rawPort,
            GameHost = gameHost,
            GamePort = gamePort
        };
    }

    private static string NormalizeAccount(string accountName)
    {
        return accountName.Trim().ToUpperInvariant();
    }

    private static async Task AuthenticateAccountAsync(
        EAccessConnection connection,
        string accountName,
        string password,
        CancellationToken cancellationToken)
    {
        connection.Account = accountName;
        var hashKey = await SendAndReadAsync(connection, "K\n", "K", cancellationToken);
        var obfuscatedPassword = ObfuscatePassword(password, hashKey);
        var authPayload = BuildAuthPayload(accountName, obfuscatedPassword);
        var authResponse = await SendAndReadAsync(
            connection,
            authPayload,
            "A",
            cancellationToken);

        if (!SessionKeyRegex.IsMatch(authResponse))
        {
            throw new InvalidOperationException(ParseAuthFailure(authResponse));
        }
    }

    private static string ParseAuthFailure(string response)
    {
        var cleaned = response.Trim();
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return $"Authentication failed with an empty response. See {AuthLog.FilePath}";
        }

        var parts = cleaned.Split((char[])['\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var summary = parts.Length == 0 ? cleaned : parts[^1];
        return $"Authentication failed: {summary}. See {AuthLog.FilePath}";
    }

    private static IEnumerable<(string GameCode, string GameName)> ParseGames(string response)
    {
        if (!response.StartsWith("M\t", StringComparison.Ordinal))
        {
            yield break;
        }

        foreach (var entry in response["M\t".Length..].Split(['\t', '\n'], StringSplitOptions.RemoveEmptyEntries).Chunk(2))
        {
            if (entry.Length == 2)
            {
                yield return (entry[0], entry[1]);
            }
        }
    }

    internal static IEnumerable<(string CharacterCode, string CharacterName)> ParseCharacters(string response)
    {
        // "C", four numbers, then a code and a name for every character, all on one line.
        // An account with no characters in a game sends only the first five fields.
        var fields = response.Split(['\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length == 0 || fields[0] != "C")
        {
            yield break;
        }

        foreach (var pair in fields.Skip(5).Chunk(2))
        {
            if (pair.Length == 2)
            {
                yield return (pair[0], pair[1]);
            }
        }
    }

    private static Dictionary<string, string> ParseLaunchData(string response)
    {
        var data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in response.Split('\t', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var key = pair[..separator].Trim();
            var value = pair[(separator + 1)..].Trim();
            if (!string.IsNullOrWhiteSpace(key))
            {
                data[key] = value;
            }
        }

        return data;
    }

    private static string ResolveGameName(string gameCode)
    {
        return gameCode.ToUpperInvariant() switch
        {
            "GS3" or "GS4" => "GemStone IV",
            "GS4D" => "GemStone IV Development",
            "GSF" => "GemStone IV Shattered",
            "GST" => "GemStone IV Prime Test",
            "GSX" => "GemStone IV Platinum",
            "DR" or "DRF" or "DRX" or "DRT" => "DragonRealms",
            "DRD" => "DragonRealms Development",
            _ => gameCode
        };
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

    internal static byte[] ObfuscatePassword(string password, string hashKey)
    {
        var passwordBytes = Encoding.Latin1.GetBytes(password);
        var hashBytes = Encoding.Latin1.GetBytes(hashKey);
        if (passwordBytes.Length > hashBytes.Length)
        {
            throw new InvalidOperationException($"That password is too long: the login server takes at most {hashBytes.Length} characters.");
        }

        var output = new byte[passwordBytes.Length];

        for (var index = 0; index < passwordBytes.Length; index++)
        {
            output[index] = (byte)(((passwordBytes[index] - 32) ^ hashBytes[index]) + 32);
        }

        return output;
    }

    private static byte[] BuildAuthPayload(string accountName, IReadOnlyList<byte> obfuscatedPassword)
    {
        var prefix = Encoding.ASCII.GetBytes($"A\t{accountName}\t");
        var payload = new byte[prefix.Length + obfuscatedPassword.Count + 1];
        Buffer.BlockCopy(prefix, 0, payload, 0, prefix.Length);
        for (var index = 0; index < obfuscatedPassword.Count; index++)
        {
            payload[prefix.Length + index] = obfuscatedPassword[index];
        }

        payload[^1] = (byte)'\n';
        return payload;
    }

    private async Task<EAccessConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var client = new TcpClient
        {
            NoDelay = true
        };
        try
        {
            await client.ConnectAsync(EAccessHost, EAccessPort, cancellationToken);
            return new EAccessConnection(client, await SecureAsync(client.GetStream(), cancellationToken));
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    internal static async Task<SslStream> SecureAsync(Stream stream, CancellationToken cancellationToken)
    {
        var wrongServer = false;

        var sslStream = new SslStream(
            stream,
            leaveInnerStreamOpen: false,
            userCertificateValidationCallback: (_, certificate, _, _) => !(wrongServer = !IsLoginServer(certificate)));

        try
        {
            await sslStream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = EAccessHost,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            }, cancellationToken);
            return sslStream;
        }
        catch (AuthenticationException) when (wrongServer)
        {
            throw new InvalidOperationException(
                "This is not the login server Ironmantle knows, so your password was not sent. Someone may be tampering with your connection: try another network. If it keeps happening, look for a new version of Ironmantle.");
        }
        finally
        {
            if (!sslStream.IsAuthenticated)
            {
                sslStream.Dispose();
            }
        }
    }

    /// <summary>
    /// The password is only lightly scrambled when it is sent, so nobody but the real server may get it.
    /// Its certificate is made by Simutronics itself and good until 3017, so this knows it by its fingerprint.
    /// </summary>
    private static bool IsLoginServer(X509Certificate? certificate) =>
        certificate?.GetCertHashString(HashAlgorithmName.SHA256).Equals(EAccessFingerprint, StringComparison.OrdinalIgnoreCase) == true;

    private static async Task<string> SendAndReadAsync(
        EAccessConnection connection,
        string message,
        string commandLabel,
        CancellationToken cancellationToken)
    {
        return await SendAndReadAsync(connection, Encoding.ASCII.GetBytes(message), commandLabel, cancellationToken);
    }

    private static async Task<string> SendAndReadAsync(
        EAccessConnection connection,
        byte[] payload,
        string commandLabel,
        CancellationToken cancellationToken)
    {
        AuthLog.Write($"SEND {Hide(commandLabel, connection.Account)}");
        await connection.Stream.WriteAsync(payload, cancellationToken);
        await connection.Stream.FlushAsync(cancellationToken);
        var response = await ReadPacketAsync(connection, cancellationToken);
        AuthLog.Write($"RECV {Hide(commandLabel, connection.Account)} {SanitizeResponse(response, connection.Account)}");
        return response;
    }

    private static async Task<string> ReadPacketAsync(EAccessConnection connection, CancellationToken cancellationToken)
    {
        var buffer = new byte[PacketSize];
        var read = await connection.Stream.ReadAsync(buffer.AsMemory(0, PacketSize), cancellationToken);
        if (read <= 0)
        {
            throw new IOException("Simu authentication server closed the connection unexpectedly.");
        }

        return Encoding.Latin1.GetString(buffer, 0, read);
    }

    private sealed class EAccessConnection : IAsyncDisposable
    {
        public EAccessConnection(TcpClient client, SslStream stream)
        {
            Client = client;
            Stream = stream;
        }

        public TcpClient Client { get; }

        public SslStream Stream { get; }

        public string Account { get; set; } = string.Empty;

        public async ValueTask DisposeAsync()
        {
            Stream.Dispose();
            Client.Dispose();
            await Task.CompletedTask;
        }
    }

    /// <summary>
    /// People send this log along with a problem. It must not hold the account, the owner's name that
    /// follows the session key, or a key that lets someone in.
    /// </summary>
    internal static string SanitizeResponse(string response, string account)
    {
        var safe = Regex.Replace(response, @"\bKEY\t.*", "KEY\t<redacted>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        safe = Regex.Replace(safe, @"\bKEY=[^\t\r\n]*", "KEY=<redacted>", RegexOptions.IgnoreCase);
        return $"len={response.Length} data=\"{EscapeResponse(Hide(safe, account))}\"";
    }

    /// <summary>Character codes have the account's name in them too.</summary>
    private static string Hide(string text, string account) =>
        account.Length == 0 ? text : text.Replace(account, "<account>", StringComparison.OrdinalIgnoreCase);

    private static string EscapeResponse(string response)
    {
        var builder = new StringBuilder(response.Length);
        foreach (var character in response)
        {
            builder.Append(character switch
            {
                '\r' => "\\r",
                '\n' => "\\n",
                '\t' => "\\t",
                _ when char.IsControl(character) => $"\\x{(int)character:X2}",
                _ => character
            });
        }

        return builder.ToString();
    }
}
