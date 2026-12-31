using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

public class CombatReportsTests
{
    [AvaloniaFact]
    public void The_report_menu_has_presets_custom_dates_and_logging()
    {
        using var vm = new MainWindowViewModel([]);
        var menu = new HudView(vm).ReportMenu();
        Assert.Equal("Combat Reports", menu.Header);
        Assert.Equal(["Today", "Yesterday", "Last 7 days", "Custom range...", "Logging settings..."],
            menu.Items.OfType<MenuItem>().Select(item => item.Header as string));
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "CombatReport", "report.rb")));
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "CombatReport", "dashboard.html")));
    }

    [Fact]
    public async Task Invalid_ranges_fail_before_starting_ruby()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => CombatReports.BuildAsync("unused", DateTime.Today,
            DateTime.Today.AddDays(-1), null, CancellationToken.None));
    }

    [Fact]
    public async Task Report_reads_the_selected_folder_and_publishes_only_complete_snapshots()
    {
        // The normal suite doesn't require Ruby. Opt in when testing the bundled reporter.
        if (Environment.GetEnvironmentVariable("IRONMANTLE_TEST_REPORT") != "1") return;
        var root = Path.Combine(AppPaths.Root, "Test logs");
        var day = new DateTime(2026, 12, 31);
        var path = StoryLog.RawPathFor(root, "Ann", day);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, """
            You swing a sword at a troll!
            ... and hit for 26 points of damage!
            <prompt time="1798729200">&gt;</prompt>
            """);
        Task<string> Run() => CombatReports.BuildAsync(root, day, day.AddDays(1), null, CancellationToken.None);
        var report = await Run();
        var html = await File.ReadAllTextAsync(report);
        Assert.Contains("\"damage\":26", html);
        Assert.Contains("\"through\":\"2027-01-01\"", html);
        Assert.DoesNotContain("/*REPORT*/null", html);
        await File.WriteAllTextAsync(path, "");
        await Assert.ThrowsAsync<InvalidOperationException>(Run);
        Assert.Equal(html, await File.ReadAllTextAsync(report));
    }
}
