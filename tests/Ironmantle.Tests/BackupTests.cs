using System.IO.Compression;
using Ironmantle.Services;

namespace Ironmantle.Tests;

public class BackupTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0);

    private static HashSet<string> LichBackup(bool logins)
    {
        var lich = Setup.Folder("lich");
        foreach (var name in new[]
        {
            "lich.rbw", "scripts/mine.lic", "temp/t.txt", "logs/l.txt", "backup/b.txt", "scripts/project/.git/HEAD", "scripts/project/p.lic",
            "data/entry.yaml", "data/entry.dat", "data/githubtoken.txt", "data/GSIV/map-1000000001.json", "data/GSIV/map-1000000002.json"
        })
        {
            Setup.Write(lich, name, "x");
        }

        var made = Backups.Make(Setup.Folder("backups"), null, null, lich, logins, Now, CancellationToken.None);
        Assert.Empty(made.Missed);
        using var zip = ZipFile.OpenRead(made.Copy.Path);
        return zip.Entries.Select(entry => entry.FullName).ToHashSet();
    }

    [Fact]
    public void Logins_and_tokens_stay_out_unless_asked_for()
    {
        var usual = LichBackup(logins: false);
        Assert.Contains("Lich/scripts/mine.lic", usual);
        Assert.DoesNotContain("Lich/data/entry.yaml", usual);
        Assert.DoesNotContain("Lich/data/entry.dat", usual);
        Assert.DoesNotContain("Lich/data/githubtoken.txt", usual);
        Assert.Contains("Lich/data/entry.yaml", LichBackup(logins: true));
    }

    [Fact]
    public void What_can_be_made_again_stays_out()
    {
        var names = LichBackup(logins: false);
        Assert.DoesNotContain(names, name => name.StartsWith("Lich/temp") || name.StartsWith("Lich/logs") || name.StartsWith("Lich/backup") || name.Contains("project"));
        Assert.Contains("Lich/data/GSIV/map-1000000002.json", names);
        Assert.DoesNotContain("Lich/data/GSIV/map-1000000001.json", names);
    }

    [Fact]
    public void Only_this_computers_oldest_copies_are_deleted()
    {
        var folder = Setup.Folder("backups");
        string Name(int day, string computer) => $"Ironmantle backup {Now.AddDays(-day):yyyy-MM-dd HHmmss} {computer}.zip";
        foreach (var name in new[] { Name(1, Backups.Computer), Name(2, Backups.Computer), Name(3, Backups.Computer), Name(99, "OTHER"), "holiday.zip" })
        {
            Setup.Write(folder, name, "x");
        }

        Backups.Prune(folder, 2);

        Assert.Equal(
            new[] { Name(1, Backups.Computer), Name(2, Backups.Computer), Name(99, "OTHER"), "holiday.zip" }.Order(),
            Directory.GetFiles(folder).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void A_backup_is_due_when_the_last_one_is_old_enough()
    {
        BackupCopy Made(double hoursAgo, string computer) => new("x", Now.AddHours(-hoursAgo), computer, 1);
        Assert.True(Backups.IsDue([], 24, Now));
        Assert.False(Backups.IsDue([Made(23, Backups.Computer)], 24, Now));
        Assert.True(Backups.IsDue([Made(24, Backups.Computer)], 24, Now));
        Assert.True(Backups.IsDue([Made(1, "OTHER")], 24, Now));
    }
}
