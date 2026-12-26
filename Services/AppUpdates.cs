using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Ironmantle.Services;

/// <summary>One zip of artwork. Tag is the release it was published with, which may be an older one.</summary>
public sealed record ArtPack(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("tag")] string Tag,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("sha256")] string Sha);

/// <summary>One picture or list, and the pack it is in. Keep means people edit it, so a copy that exists is left alone.</summary>
public sealed record ArtFile(
    [property: JsonPropertyName("sha256")] string Sha,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("pack")] string Pack,
    [property: JsonPropertyName("keep")] bool Keep = false);

/// <summary>art.json, which every release has: the whole Library, file by file. Made by installer/release.ps1.</summary>
public sealed record ArtList(
    [property: JsonPropertyName("format")] int Format,
    [property: JsonPropertyName("packs")] List<ArtPack> Packs,
    [property: JsonPropertyName("files")] Dictionary<string, ArtFile> Files);

/// <summary>What the newest release has that this computer does not. Installer is null when the program is up to date.</summary>
public sealed record UpdateOffer(string Version, string Notes, string Page, UpdateFile? Installer, ArtOffer? Art)
{
    public bool HasAnything => Installer is not null || Art is not null;
}

public sealed record UpdateFile(string Name, string Url, long Size, string Sha);

/// <summary>The packs to fetch. First means there is no artwork here at all yet.</summary>
public sealed record ArtOffer(ArtList List, byte[] Raw, List<ArtPack> Packs, HashSet<string> Files, bool First)
{
    public long Size => Packs.Sum(pack => pack.Size);
}

/// <summary>
/// Finds and fetches new versions from the public releases on GitHub. The program comes as an installer; the
/// artwork comes as packs of which only the ones with something new are fetched. Sends nothing about the player.
/// </summary>
public static partial class AppUpdates
{
    public const string Page = "https://github.com/jbholtdev/IronmantlePublic/releases";
    private const string ArtListName = "art.json";
    private const int KnownFormat = 1;

    /// <summary>GitHub answers 60 questions an hour, shared by every Ironmantle on this computer.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromHours(1);

    private static readonly TimeSpan Stall = TimeSpan.FromSeconds(60);

    /// <summary>IRONMANTLE_UPDATES names another server, for tests.</summary>
    private static readonly string? TestServer = Environment.GetEnvironmentVariable("IRONMANTLE_UPDATES") is { Length: > 0 } other ? other.TrimEnd('/') : null;

    private static readonly string Latest = TestServer is null ? "https://api.github.com/repos/jbholtdev/IronmantlePublic/releases/latest" : TestServer + "/latest";
    private static readonly string Downloads = TestServer is null ? Page + "/download/" : TestServer + "/download/";
    private static readonly HttpClient Web = MakeWeb();

    public static string Version { get; internal set; } = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

    private static string Home => Path.Combine(AppPaths.Root, "updates");

    private static string AnswerFile => Path.Combine(Home, "latest.json");

    private static string OffFile => Path.Combine(Home, "do-not-check.txt");

    /// <summary>Whether to look for updates without being asked. One choice for every character.</summary>
    public static bool Automatic
    {
        get => !File.Exists(OffFile);
        set
        {
            if (value)
            {
                File.Delete(OffFile);
            }
            else
            {
                AppPaths.WriteWhole(OffFile, "Ironmantle does not look for updates while this file is here.");
            }
        }
    }

    // ---- looking --------------------------------------------------------------------------

    /// <summary>Null if nothing has been released yet.</summary>
    public static async Task<UpdateOffer?> CheckAsync(bool force, CancellationToken cancel)
    {
        if (await ReadLatestAsync(force, cancel) is not { } answer)
        {
            return null;
        }

        using var json = JsonDocument.Parse(answer);
        var release = json.RootElement;
        var tag = release.GetProperty("tag_name").GetString() ?? string.Empty;
        if (!TagName().IsMatch(tag))
        {
            throw new InvalidDataException($"The newest release is named \"{tag}\", which is not a version.");
        }

        var files = release.GetProperty("assets").EnumerateArray().Select(asset => new UpdateFile(
            asset.GetProperty("name").GetString() ?? string.Empty,
            $"{Downloads}{tag}/{asset.GetProperty("name").GetString()}",
            asset.GetProperty("size").GetInt64(),
            asset.TryGetProperty("digest", out var digest) && digest.GetString() is { } sum && sum.StartsWith("sha256:", StringComparison.Ordinal) ? sum[7..] : string.Empty)).ToList();
        var version = tag[1..];
        var installer = ScriptUpdates.Compare(version, Version) > 0 ? files.Find(file => file.Name == $"Ironmantle-{version}.msi") : null;
        var art = files.Find(file => file.Name == ArtListName) is { } list && ArtLibrary.IsOurs ? await CompareArtAsync(list, cancel) : null;
        return new UpdateOffer(version, release.TryGetProperty("body", out var body) ? body.GetString() ?? string.Empty : string.Empty, Page + "/tag/" + tag, installer, art);
    }

    private static async Task<string?> ReadLatestAsync(bool force, CancellationToken cancel)
    {
        if (!force && File.Exists(AnswerFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(AnswerFile) < Fresh)
        {
            return await File.ReadAllTextAsync(AnswerFile, cancel);
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        using var reply = await Web.GetAsync(Latest, limit.Token);
        if (reply.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        reply.EnsureSuccessStatusCode();
        var answer = await reply.Content.ReadAsStringAsync(limit.Token);
        AppPaths.WriteWhole(AnswerFile, answer);
        return answer;
    }

    private static async Task<ArtOffer?> CompareArtAsync(UpdateFile file, CancellationToken cancel)
    {
        var have = Path.Combine(ArtLibrary.Root!, ArtListName);
        if (File.Exists(have) && Sum(await File.ReadAllBytesAsync(have, cancel)) == file.Sha)
        {
            return null;
        }

        var path = await FetchAsync(file, null, cancel);
        var raw = await File.ReadAllBytesAsync(path, cancel);
        File.Delete(path);
        var list = ReadList(raw);
        if (list.Format > KnownFormat)
        {
            // Made for a newer Ironmantle, which has to be installed first.
            return null;
        }

        CheckList(list);
        return await Task.Run(() =>
        {
            var old = ReadInstalled();
            var missing = list.Files.Where(item => !IsHere(item.Key, item.Value, old)).Select(item => item.Key).ToHashSet();
            var wanted = missing.Select(name => list.Files[name].Pack).ToHashSet();
            return new ArtOffer(list, raw, list.Packs.Where(pack => wanted.Contains(pack.Name)).ToList(), missing, old is null);
        }, cancel);
    }

    private static ArtList ReadList(byte[] raw) => JsonSerializer.Deserialize<ArtList>(raw) ?? throw new InvalidDataException("The list of artwork is empty.");

    private static ArtList? ReadInstalled()
    {
        try
        {
            return ReadList(File.ReadAllBytes(Path.Combine(ArtLibrary.Root!, ArtListName)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>The list says where files go, so nothing in it may lead out of the Library or be a program.</summary>
    internal static void CheckList(ArtList list)
    {
        var packs = list.Packs.Select(pack => pack.Name).ToHashSet();
        if (list.Packs.Any(pack => !PackName().IsMatch(pack.Name) || !TagName().IsMatch(pack.Tag))
            || list.Files.Any(file => !ArtName().IsMatch(file.Key) || file.Value.Size is < 0 or > 100_000_000 || !packs.Contains(file.Value.Pack)))
        {
            throw new InvalidDataException("The list of artwork is damaged.");
        }
    }

    private static string Place(string name) => Path.Combine(ArtLibrary.Root!, name.Replace('/', Path.DirectorySeparatorChar));

    private static bool IsHere(string name, ArtFile file, ArtList? old)
    {
        var info = new FileInfo(Place(name));
        if (!info.Exists || file.Keep)
        {
            return info.Exists;
        }

        // What the last update put here need not be read again. Anything else may be left from one that was cut short.
        return info.Length == file.Size && (old?.Files.GetValueOrDefault(name)?.Sha == file.Sha || Sum(File.ReadAllBytes(info.FullName)) == file.Sha);
    }

    // ---- fetching -------------------------------------------------------------------------

    /// <summary>Fetches the artwork and puts it in place, a pack at a time. Stopped halfway, it goes on from there next time.</summary>
    public static async Task InstallArtAsync(ArtOffer art, Action<long> progress, CancellationToken cancel)
    {
        using var only = OneAtATime();
        var room = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(ArtLibrary.Root!))!).AvailableFreeSpace;
        if (room < art.Size + 500_000_000)
        {
            throw new IOException($"The artwork needs {Size(art.Size + 500_000_000)} of free space, and there is {Size(room)}.");
        }

        long done = 0;
        foreach (var pack in art.Packs)
        {
            var before = done;
            var path = await FetchAsync(new UpdateFile(pack.Name, $"{Downloads}{pack.Tag}/{pack.Name}", pack.Size, pack.Sha), got => progress(before + got), cancel);
            await Task.Run(() => Unpack(path, pack, art, cancel), cancel);
            File.Delete(path);
            done += pack.Size;
        }

        await Task.Run(() =>
        {
            // Pictures that were taken out of the artwork, unless somebody changed them.
            foreach (var (name, file) in ReadInstalled()?.Files ?? [])
            {
                if (ArtName().IsMatch(name) && !file.Keep && !art.List.Files.ContainsKey(name) && File.Exists(Place(name)) && Sum(File.ReadAllBytes(Place(name))) == file.Sha)
                {
                    File.Delete(Place(name));
                }
            }

            AppPaths.WriteWhole(Path.Combine(ArtLibrary.Root!, ArtListName), art.Raw);
        }, cancel);
    }

    private static void Unpack(string path, ArtPack pack, ArtOffer art, CancellationToken cancel)
    {
        using var zip = ZipFile.OpenRead(path);
        foreach (var name in art.Files.Where(name => art.List.Files[name].Pack == pack.Name))
        {
            cancel.ThrowIfCancellationRequested();
            var file = art.List.Files[name];
            var bytes = new byte[file.Size];
            using (var entry = zip.GetEntry(name)?.Open() ?? throw new InvalidDataException($"{pack.Name} has no {name}."))
            {
                entry.ReadExactly(bytes);
            }

            if (Sum(bytes) != file.Sha)
            {
                throw new InvalidDataException($"{name} in {pack.Name} is damaged.");
            }

            if (!file.Keep || !File.Exists(Place(name)))
            {
                AppPaths.WriteWhole(Place(name), bytes);
            }
        }
    }

    public static async Task<string> FetchInstallerAsync(UpdateFile installer, Action<long> progress, CancellationToken cancel)
    {
        using var only = OneAtATime();
        return await FetchAsync(installer, progress, cancel);
    }

    /// <summary>Downloads a file and checks it is the one that was published. One already here and whole is used as it is.</summary>
    private static async Task<string> FetchAsync(UpdateFile file, Action<long>? progress, CancellationToken cancel)
    {
        if (file.Sha.Length != 64)
        {
            throw new InvalidDataException($"The release does not say how to check {file.Name}.");
        }

        Directory.CreateDirectory(Home);
        var path = Path.Combine(Home, file.Name);
        if (File.Exists(path) && new FileInfo(path).Length == file.Size && await SumOfAsync(path, cancel) == file.Sha)
        {
            return path;
        }

        for (var turn = 1; ; turn++)
        {
            try
            {
                await FetchOnceAsync(file, path, progress, cancel);
                return path;
            }
            catch (Exception ex) when (turn < 3 && !cancel.IsCancellationRequested && ex is HttpRequestException { StatusCode: null or >= HttpStatusCode.InternalServerError } or TimeoutException)
            {
                await Task.Delay(TimeSpan.FromSeconds(2 * turn), cancel);
            }
        }
    }

    private static async Task FetchOnceAsync(UpdateFile file, string path, Action<long>? progress, CancellationToken cancel)
    {
        var part = $"{path}.{Environment.ProcessId}.tmp";
        try
        {
            // The clock starts over with every piece, so a slow line is fine and a dead one is not.
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            stall.CancelAfter(Stall);
            using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var to = File.Create(part))
            {
                using var reply = await Web.GetAsync(file.Url, HttpCompletionOption.ResponseHeadersRead, stall.Token);
                reply.EnsureSuccessStatusCode();
                await using var from = await reply.Content.ReadAsStreamAsync(stall.Token);
                var buffer = new byte[128 * 1024];
                long done = 0;
                int read;
                while ((read = await ReadAsync(from, buffer, stall.Token)) > 0)
                {
                    stall.CancelAfter(Stall);
                    done += read;
                    if (done > file.Size)
                    {
                        break;
                    }

                    sum.AppendData(buffer, 0, read);
                    await to.WriteAsync(buffer.AsMemory(0, read), cancel);
                    progress?.Invoke(done);
                }
            }

            if (Convert.ToHexStringLower(sum.GetHashAndReset()) != file.Sha)
            {
                throw new InvalidDataException($"{file.Name} did not arrive whole. Try again.");
            }

            File.Move(part, path, overwrite: true);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new TimeoutException("GitHub stopped answering.");
        }
        finally
        {
            File.Delete(part);
        }
    }

    /// <summary>Tells a lost connection, which is worth another try, from a full disk, which is not.</summary>
    private static async Task<int> ReadAsync(Stream from, byte[] buffer, CancellationToken cancel)
    {
        try
        {
            return await from.ReadAsync(buffer, cancel);
        }
        catch (IOException ex)
        {
            throw new HttpRequestException("The connection was lost. Try again.", ex);
        }
    }

    private static FileStream OneAtATime()
    {
        Directory.CreateDirectory(Home);
        try
        {
            return new FileStream(Path.Combine(Home, "busy.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            throw new IOException("Another Ironmantle window is already downloading an update.");
        }
    }

    // ---- installing -----------------------------------------------------------------------

    /// <summary>True for a copy the installer put here. Any other copy is sent to the download page instead.</summary>
    public static bool CanInstall { get; internal set; } = OperatingSystem.IsWindows() &&
        Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\').Equals(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ironmantle"), StringComparison.OrdinalIgnoreCase);

    /// <summary>How many other windows of this same copy are open. The installer cannot replace files they are using.</summary>
    public static int OthersOpen() => OthersOpen(Environment.ProcessPath!, Environment.ProcessId);

    internal static int OthersOpen(string program, int self)
    {
        var count = 0;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(program)))
        {
            using (process)
            {
                try
                {
                    count += process.Id != self && program.Equals(process.MainModule?.FileName, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    // It has just closed, or belongs to somebody else on this computer.
                }
            }
        }

        return count;
    }

    private static string? _toInstall;

    /// <summary>Installs once this window is closed and its program is done, see <see cref="StartInstaller"/>.</summary>
    public static void InstallOnExit(string installer) => _toInstall = installer;

    /// <summary>
    /// The very last thing the program does. Windows' own installer replaces the files, and opens Ironmantle again
    /// (REOPEN, see Ironmantle.wxs). Nothing of ours stays behind to wait for it: virus scanners take a hidden
    /// script that runs an installer for malware.
    /// </summary>
    public static void StartInstaller()
    {
        if (_toInstall is not { } installer)
        {
            return;
        }

        try
        {
            using var started = Process.Start(InstallerStart(installer));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            // No window is left to say it in. The download is kept, so the next one offers it again.
            File.WriteAllText(Path.Combine(Home, "install.log"), $"Could not start the installer: {ex.Message}");
        }
    }

    internal static ProcessStartInfo InstallerStart(string installer)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe")) { UseShellExecute = false, WorkingDirectory = Home };
        foreach (var word in new[] { "/i", installer, "/passive", "/norestart", "REOPEN=1", "/l*", Path.Combine(Home, "install.log") })
        {
            start.ArgumentList.Add(word);
        }

        return start;
    }

    /// <summary>Deletes downloaded installers of this version and older ones.</summary>
    public static void RemoveUsedInstallers()
    {
        if (!Directory.Exists(Home))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(Home, "Ironmantle-*.msi"))
        {
            var version = Path.GetFileNameWithoutExtension(file)["Ironmantle-".Length..];
            if (!TagName().IsMatch("v" + version) || ScriptUpdates.Compare(version, Version) > 0)
            {
                continue;
            }

            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still in use. The next start tries again.
            }
        }
    }

    // ---- odds and ends --------------------------------------------------------------------

    public static string Size(long bytes) => bytes >= 1_000_000_000 ? $"{bytes / 1e9:0.0} GB" : bytes >= 1_000_000 ? $"{bytes / 1e6:0} MB" : $"{Math.Max(1, bytes / 1000)} KB";

    private static string Sum(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static async Task<string> SumOfAsync(string path, CancellationToken cancel)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancel));
    }

    private static HttpClient MakeWeb()
    {
        var web = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        web.DefaultRequestHeaders.UserAgent.ParseAdd("app-updater/1.0");
        return web;
    }

    [GeneratedRegex(@"^v\d+(\.\d+){1,3}\z")]
    private static partial Regex TagName();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*\.zip\z")]
    private static partial Regex PackName();

    [GeneratedRegex(@"^([A-Za-z0-9_-][A-Za-z0-9_' -]*/)+[A-Za-z0-9_-][A-Za-z0-9_' -]*\.(png|json|md|ps1)\z")]
    private static partial Regex ArtName();
}
