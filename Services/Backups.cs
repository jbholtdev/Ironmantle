using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Data.Sqlite;

namespace Ironmantle.Services;

/// <summary>One copy in the backup folder.</summary>
public sealed record BackupCopy(string Path, DateTime When, string Computer, long Size);

/// <summary>What was made, and the files that could not be read.</summary>
public sealed record BackupResult(BackupCopy Copy, IReadOnlyList<string> Missed);

/// <summary>Makes, lists and deletes backups: zip files named by date and computer, so every one can be opened without Ironmantle.</summary>
public static partial class Backups
{
    private const string SettingsName = "Ironmantle/Ironmantle settings.json";
    private const string Unfinished = ".part";

    // Made anew by Lich, or copies themselves.
    private static readonly string[] LeftOut = ["temp", "logs", "backup"];
    private static readonly string[] LoginFiles = ["entry.yaml", "entry.yaml.bak", "entry.dat", "githubtoken.txt"];

    /// <summary>Every finished copy, newest first. Throws if the folder cannot be read; none if there is no folder yet.</summary>
    public static List<BackupCopy> List(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return new DirectoryInfo(folder).EnumerateFiles("*.zip")
            .Select(file => (File: file, Name: CopyName().Match(file.Name)))
            .Where(pair => pair.Name.Success)
            .Select(pair => DateTime.TryParseExact(pair.Name.Groups[1].Value, "yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)
                ? new BackupCopy(pair.File.FullName, when, pair.Name.Groups[2].Value, pair.File.Length)
                : null)
            .OfType<BackupCopy>()
            .OrderByDescending(copy => copy.When)
            .ToList();
    }

    public static string Computer => AppPaths.SafeName(Environment.MachineName);

    /// <summary>Whether it is time, going by this computer's newest copy.</summary>
    public static bool IsDue(IEnumerable<BackupCopy> copies, int hours, DateTime now) =>
        copies.Where(copy => copy.Computer == Computer).Select(copy => (DateTime?)copy.When).FirstOrDefault() is not { } last || now - last >= TimeSpan.FromHours(hours) || last > now.AddDays(1);

    /// <summary>Deletes this computer's oldest copies past the number to keep. Another computer may share the folder.</summary>
    public static void Prune(string folder, int keep)
    {
        foreach (var old in List(folder).Where(copy => copy.Computer == Computer).Skip(Math.Max(1, keep)))
        {
            Delete(old.Path);
        }
    }

    /// <summary>Takes minutes for a big Lich folder, so not for the UI thread.</summary>
    /// <param name="entries">Ironmantle's settings, or null to leave them out.</param>
    /// <param name="pictures">The folder with your own character pictures, if there is one.</param>
    /// <param name="lich">The Lich folder, or null to leave it out.</param>
    public static BackupResult Make(string folder, List<SettingsEntry>? entries, string? pictures, string? lich, bool logins, DateTime now, CancellationToken cancel)
    {
        Directory.CreateDirectory(folder);
        foreach (var left in Directory.GetFiles(folder, $"Ironmantle backup *{Computer}.zip{Unfinished}"))
        {
            // From a backup that was cut short. Only one runs at a time.
            Delete(left);
        }

        var path = Path.Combine(folder, $"Ironmantle backup {now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture)} {Computer}.zip");
        var part = path + Unfinished;
        var missed = new List<string>();
        try
        {
            var count = 0;
            using (var zip = new ZipArchive(new FileStream(part, FileMode.Create, FileAccess.ReadWrite, FileShare.None), ZipArchiveMode.Create))
            {
                if (entries is not null)
                {
                    var temp = Path.GetTempFileName();
                    try
                    {
                        new SettingsFile(AppUpdates.Version, now, entries).Write(temp);
                        count += Add(zip, temp, SettingsName, missed, cancel);
                    }
                    finally
                    {
                        Delete(temp);
                    }

                    if (pictures is not null && Directory.Exists(pictures))
                    {
                        count += AddFolder(zip, new DirectoryInfo(pictures), "Ironmantle/pictures/", 1, _ => true, [], missed, cancel);
                    }
                }

                if (lich is not null)
                {
                    count += AddFolder(zip, new DirectoryInfo(lich), "Lich/", 0, name => logins || !LoginFiles.Contains(name, StringComparer.OrdinalIgnoreCase), [], missed, cancel);
                }

                using var about = new StreamWriter(zip.CreateEntry("READ ME.txt").Open(), new UTF8Encoding(true));
                about.Write(About(now, entries is not null, lich, logins, missed));
                count++;
            }

            using (var check = ZipFile.OpenRead(part))
            {
                if (check.Entries.Count != count)
                {
                    throw new IOException("the copy was not written whole");
                }
            }

            File.Move(part, path);
        }
        catch
        {
            Delete(part);
            throw;
        }

        return new BackupResult(new BackupCopy(path, now, Computer, new FileInfo(path).Length), missed);
    }

    /// <summary>Takes the settings file out of a copy. Null if it has none.</summary>
    public static string? TakeSettings(BackupCopy copy)
    {
        using var zip = ZipFile.OpenRead(copy.Path);
        if (zip.GetEntry(SettingsName) is not { } entry)
        {
            return null;
        }

        var path = Path.Combine(AppPaths.Root, "settings-backups", $"Backup of {copy.When:yyyy-MM-dd HHmm}.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        entry.ExtractToFile(path, overwrite: true);
        return path;
    }

    private static string About(DateTime now, bool settings, string? lich, bool logins, List<string> missed)
    {
        var text = new StringBuilder($"Ironmantle backup, {now:yyyy-MM-dd HH:mm}\r\n\r\n");
        if (settings)
        {
            text.Append("Ironmantle settings: in Ironmantle, open Menu > Game menu > Backups and press Restore settings next to this copy.\r\n" +
                "On a new computer, take Ironmantle settings.json out of this file and use Game menu > Advanced > Import.\r\nPasswords are not in it.\r\n\r\n");
        }

        if (lich is not null)
        {
            text.Append($"Lich folder: a copy of {lich}\r\nTo get something back, close every character that uses Lich, then copy the file from here to the same place in your Lich folder.\r\n" +
                "Left out: the temp, logs and backup folders, all but the newest map file, and projects under Git." + (logins ? "\r\n\r\n" : " Lich's saved logins and GitHub token are left out too.\r\n\r\n") +
                "Scripts can keep private things in their own settings, so look before you share this file.\r\n\r\n");
        }

        if (missed.Count > 0)
        {
            text.Append("These could not be read and are missing or incomplete:\r\n").AppendJoin("\r\n", missed).Append("\r\n");
        }

        return text.ToString();
    }

    private static int AddFolder(ZipArchive zip, DirectoryInfo folder, string name, int depth, Func<string, bool> wanted, HashSet<string> seen, List<string> missed, CancellationToken cancel)
    {
        FileSystemInfo[] items;
        try
        {
            // A link may lead back to a folder that is being copied.
            if (!seen.Add((folder.ResolveLinkTarget(true) ?? folder).FullName))
            {
                return 0;
            }

            items = folder.GetFileSystemInfos();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            missed.Add($"{name} ({ex.Message})");
            return 0;
        }

        var maps = items.Select(item => MapName().Match(item.Name)).Where(match => match.Success).Select(match => match.Value).OrderByDescending(map => map.Length).ThenByDescending(map => map, StringComparer.Ordinal).Skip(1).ToHashSet();
        var count = 0;
        foreach (var item in items)
        {
            cancel.ThrowIfCancellationRequested();
            if (item is DirectoryInfo inner)
            {
                var skip = inner.Name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                    (depth == 0 && LeftOut.Contains(inner.Name, StringComparer.OrdinalIgnoreCase)) ||
                    (depth > 0 && Path.Exists(Path.Combine(inner.FullName, ".git")));
                count += skip ? 0 : AddFolder(zip, inner, $"{name}{inner.Name}/", depth + 1, wanted, seen, missed, cancel);
            }
            else if (wanted(item.Name) && !maps.Contains(item.Name) && !IsOurs(item.Name) && !IsBeside(item.Name))
            {
                count += Add(zip, item.FullName, name + item.Name, missed, cancel);
            }
        }

        return count;
    }

    // A database is copied with what these hold already in it.
    private static bool IsBeside(string name) => name.EndsWith(".db3-wal", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".db3-shm", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".db-wal", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".db-shm", StringComparison.OrdinalIgnoreCase);

    // The backup folder may be inside the Lich folder.
    private static bool IsOurs(string name) => CopyName().IsMatch(name.EndsWith(Unfinished, StringComparison.Ordinal) ? name[..^Unfinished.Length] : name);

    /// <summary>Returns how many entries it made: one, or none if the file could not be opened.</summary>
    private static int Add(ZipArchive zip, string path, string name, List<string> missed, CancellationToken cancel)
    {
        string? copy = null;
        try
        {
            FileStream? source = null;
            var read = 0;
            var buffer = new byte[128 * 1024];
            var time = default(DateTime);
            try
            {
                time = File.GetLastWriteTime(path);
                source = Open(path);
                read = source.Read(buffer);
                if (IsDatabase(buffer.AsSpan(0, read)))
                {
                    // Lich may be writing to it, and then half of it would be older than the rest.
                    source.Dispose();
                    copy = CopyDatabase(path);
                    if (copy is null)
                    {
                        missed.Add($"{name} (in use, so this copy of it may be damaged)");
                    }

                    source = Open(copy ?? path);
                    read = source.Read(buffer);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                source?.Dispose();
                missed.Add($"{name} ({ex.Message})");
                return 0;
            }

            using (source)
            {
                var entry = zip.CreateEntry(name, IsPacked(name) ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
                entry.LastWriteTime = time.Year is >= 1980 and <= 2107 ? time : new DateTime(1980, 1, 1);
                using var target = entry.Open();
                while (read > 0)
                {
                    cancel.ThrowIfCancellationRequested();

                    // Trouble here is the backup's own, such as a full disk, and ends it.
                    target.Write(buffer, 0, read);
                    try
                    {
                        read = source.Read(buffer);
                    }
                    catch (IOException ex)
                    {
                        missed.Add($"{name} ({ex.Message})");
                        read = 0;
                    }
                }
            }

            return 1;
        }
        finally
        {
            if (copy is not null)
            {
                Delete(copy);
            }
        }
    }

    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);

    private static bool IsDatabase(ReadOnlySpan<byte> start) => start.StartsWith("SQLite format 3\0"u8);

    private static bool IsPacked(string name) => Path.GetExtension(name).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".zip" or ".gz" or ".mp3";

    /// <summary>A whole copy of a database that is in use. Null if it stays locked.</summary>
    private static string? CopyDatabase(string path)
    {
        var temp = Path.GetTempFileName();
        try
        {
            using var from = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            using var to = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temp, Pooling = false }.ToString());
            from.Open();
            using (var wait = from.CreateCommand())
            {
                wait.CommandText = "PRAGMA busy_timeout = 3000";
                wait.ExecuteNonQuery();
            }

            from.BackupDatabase(to);
            return temp;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            Delete(temp);
            return null;
        }
    }

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It can go next time.
        }
    }

    [GeneratedRegex(@"^Ironmantle backup (\d{4}-\d\d-\d\d \d{6}) (.+)\.zip$")]
    private static partial Regex CopyName();

    [GeneratedRegex(@"^map-\d+\.json$")]
    private static partial Regex MapName();
}
