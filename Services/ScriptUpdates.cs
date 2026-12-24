using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Ironmantle.Services;

/// <summary>
/// What "Update all" should do about Lich's core scripts. <see cref="Kept"/> differ from the public copy
/// without being older, so they are probably edited; <see cref="Core"/> is every name the core repository has.
/// </summary>
public sealed record UpdatePlan(List<LichScriptFile> Newer, List<string> Kept, HashSet<string> Core);

public static partial class ScriptUpdates
{
    private const string CoreList = "https://api.github.com/repos/elanthia-online/scripts/git/trees/master?recursive=1";
    private const string CoreFile = "https://raw.githubusercontent.com/elanthia-online/scripts/master/scripts/";

    private static readonly HttpClient Web = MakeWeb();

    /// <summary>Compares installed scripts with the repository ";lich5-update" installs from. Changes nothing.</summary>
    public static async Task<UpdatePlan> CheckCoreAsync(IEnumerable<LichScriptFile> scripts, CancellationToken cancel)
    {
        using var list = JsonDocument.Parse(await Web.GetStringAsync(CoreList, cancel));
        var core = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in list.RootElement.GetProperty("tree").EnumerateArray())
        {
            if (CorePath().Match(entry.GetProperty("path").GetString() ?? string.Empty) is { Success: true } match)
            {
                core[match.Groups[1].Value] = entry.GetProperty("sha").GetString() ?? string.Empty;
            }
        }

        // GitHub minds capitals and Windows does not, so ask for its spelling: banditpatrol, not BanditPatrol.
        var names = core.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var differ = scripts.Where(script => core.TryGetValue(script.Name, out var sha) && !IsSame(File.ReadAllBytes(script.Path), sha)).ToList();
        using var few = new SemaphoreSlim(6);
        var newest = await Task.WhenAll(differ.Select(async script =>
        {
            await few.WaitAsync(cancel);
            try
            {
                return LichScripts.VersionOf(await Web.GetStringAsync(CoreFile + Uri.EscapeDataString(Spelled(names, script.Name) + ".lic"), cancel));
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                // One missing file is no reason to give up on the rest: with no version it is left alone.
                return string.Empty;
            }
            finally
            {
                few.Release();
            }
        }));

        var newer = new List<LichScriptFile>();
        var kept = new List<string>();
        foreach (var (script, version) in differ.Zip(newest))
        {
            if (Compare(version, script.Version) > 0)
            {
                newer.Add(script);
            }
            else
            {
                kept.Add(script.Name);
            }
        }

        return new UpdatePlan(newer, kept, names);
    }

    /// <summary>A script's name the way the repository writes it.</summary>
    public static string Spelled(HashSet<string> core, string name) => core.TryGetValue(name, out var spelled) ? spelled : name;

    /// <summary>Above zero when the first version is newer; zero when equal or when either is missing.</summary>
    public static int Compare(string first, string second)
    {
        var (a, b) = (Parts(first), Parts(second));
        if (a.Count == 0 || b.Count == 0)
        {
            return 0;
        }

        for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            var order = a.ElementAtOrDefault(i).CompareTo(b.ElementAtOrDefault(i));
            if (order != 0)
            {
                return order;
            }
        }

        return 0;
    }

    private static List<int> Parts(string version) =>
        version.Split('.', '-', '_').TakeWhile(part => int.TryParse(part, out _)).Select(int.Parse).ToList();

    /// <summary>Whether a file is the one GitHub names by this id, whatever its line endings.</summary>
    private static bool IsSame(byte[] file, string sha) =>
        BlobId(file) == sha || BlobId(Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(file).Replace("\r\n", "\n"))) == sha;

    private static string BlobId(byte[] file) =>
        Convert.ToHexStringLower(SHA1.HashData([.. Encoding.ASCII.GetBytes($"blob {file.Length}\0"), .. file]));

    private static HttpClient MakeWeb()
    {
        var web = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        web.DefaultRequestHeaders.UserAgent.ParseAdd("script-updater/1.0");
        return web;
    }

    [GeneratedRegex(@"^scripts/([^/]+)\.lic$")]
    private static partial Regex CorePath();
}
