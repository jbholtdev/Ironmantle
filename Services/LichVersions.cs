using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Ironmantle.Services;

/// <summary>Which Lich is installed, and which is the newest on its public releases.</summary>
public static partial class LichVersions
{
    private static readonly TimeSpan Fresh = TimeSpan.FromHours(1);

    /// <summary>IRONMANTLE_UPDATES names another server, for tests.</summary>
    private static readonly string Latest = Environment.GetEnvironmentVariable("IRONMANTLE_UPDATES") is { Length: > 0 } other
        ? other.TrimEnd('/') + "/lich"
        : "https://api.github.com/repos/elanthia-online/lich-5/releases/latest";

    private static readonly HttpClient Web = MakeWeb();
    private static DateTime _askedAt;
    private static string? _latest;

    /// <summary>The version in a Lich folder. After an update this is newer than the Lich that is running.</summary>
    public static string? Installed(string? root)
    {
        try
        {
            return root is not null && VersionLine().Match(File.ReadAllText(Path.Combine(root, "lib", "version.rb"))) is { Success: true } match ? match.Groups[1].Value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The newest release, asked at most once an hour. Null if there is no answer.</summary>
    public static async Task<string?> LatestAsync(CancellationToken cancel)
    {
        if (DateTime.UtcNow - _askedAt < Fresh)
        {
            return _latest;
        }

        _askedAt = DateTime.UtcNow;
        try
        {
            using var release = JsonDocument.Parse(await Web.GetStringAsync(Latest, cancel));
            _latest = release.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v');
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or OperationCanceledException or System.Collections.Generic.KeyNotFoundException)
        {
            // The menu does without. Lich's own check says what is wrong.
        }

        return _latest;
    }

    public static bool IsNewer(string? version, string? than) => Version.TryParse(version, out var one) && Version.TryParse(than, out var other) && one > other;

    private static HttpClient MakeWeb()
    {
        var web = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        web.DefaultRequestHeaders.UserAgent.ParseAdd("script-updater/1.0");
        return web;
    }

    [GeneratedRegex(@"^\s*LICH_VERSION\s*=\s*['""]([^'""]+)", RegexOptions.Multiline)]
    private static partial Regex VersionLine();
}
