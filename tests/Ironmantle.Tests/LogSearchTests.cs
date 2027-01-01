using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

public class LogSearchTests
{
    private readonly string _root = Setup.Folder("Chosen log folder");
    private readonly DateTime _today = DateTime.Today;
    private const string Query = "Red [gem].";

    private string Write(string character, string text, string kind = "", bool page = false, int daysBack = 0)
    {
        var path = StoryLog.PathFor(_root, character, kind, _today.AddDays(-daysBack), page);
        Setup.Write(_root, path, text);
        return path;
    }

    private LogFile[] Files() => LogSearch.Discover(_root, CancellationToken.None);

    [Fact]
    public void Discovery_only_lists_daily_logs_newest_first_with_raw_markup_identified()
    {
        Assert.Empty(Files());
        var first = Write("Mirabel", Query);
        Write("Mirabel", Query, "speech");
        Write("Mirabel", Query, "thoughts", page: true);
        Write("Mirabel", Query, "unified");
        Write("Sorren", Query, daysBack: 2);
        Write("Sorren", Query, page: true);
        Setup.Write(_root, StoryLog.RawPathFor(_root, "Mirabel", _today), "<gem/>");
        Write("Sorren", Query, "troubleshooting");
        Setup.Write(_root, "notes.txt", Query);
        Setup.Write(_root, "Mirabel/2026-09/2026-09-31 Mirabel.txt", Query);
        Setup.Write(_root, "Mirabel/2026-09/2026-09-24 Sorren.txt", Query);
        Setup.Write(_root, "Mirabel/2026-08/2026-09-24 Mirabel.txt", Query);

        var files = Files();
        Assert.Equal(7, files.Length);
        Assert.Equal(first, Assert.Single(files, file => file.IsToday("mirabel")).Path);
        Assert.Equal(_today.AddDays(-2), files.Last().Day);
        Assert.Equal(3, files.Count(file => file.Format.Contains("raw text")));
        Assert.Equal(["Game", "Speech", "Story", "Thoughts", "Unified"], files.Select(file => file.Kind).Distinct().Order());
    }

    [Fact]
    public void Only_checked_files_match_literal_text_once_per_line_preserving_case_and_spaces()
    {
        var path = Write("Mirabel", "Red [gem]. Red [gem].\r\nred [gem].\r\nRed gem!");
        Write("Sorren", Query, daysBack: 1);
        var selected = Files().Where(file => file.Path == path).ToList();
        LogResults Find(string query, bool sensitive = false) => LogSearch.Find(selected, query, sensitive, default);

        Assert.Equal([1L, 2L], Find(Query).Matches.Select(hit => hit.Number));
        Assert.Equal(1, Assert.Single(Find(Query, true).Matches).Number);
        Assert.Equal("Red [gem]. Red [gem].", Assert.Single(Find(" " + Query).Matches).Line);
        Assert.Empty(Find(" " + Query + " ").Matches);
        Assert.Throws<ArgumentException>(() => Find("  "));
        Assert.Empty(LogSearch.Find([], Query, false, default).Matches);
    }

    [Fact]
    public void Missing_and_locked_files_are_reported_separately_from_readable_logs()
    {
        var locked = Write("Mirabel", Query);
        var missing = Write("Mirabel", Query, "speech");
        Write("Sorren", Query, daysBack: 1);
        var files = Files();
        File.Delete(missing);
        using var held = File.Open(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var result = LogSearch.Find(files, Query, false, default);
        Assert.Equal(1, result.FilesRead);
        Assert.Equal("Sorren", Assert.Single(result.Matches).File.Character);
        Assert.Equal(2, result.Errors.Count);
        Assert.Contains(result.Errors, error => error.Contains(Path.GetFileName(missing)));
        Assert.Contains(result.Errors, error => error.Contains(Path.GetFileName(locked)));
    }

    [Fact]
    public void Active_logs_keep_full_lines_and_count_beyond_the_result_limit()
    {
        var line = new string('x', 100_000) + Query + new string('y', 200);
        var path = Write("Mirabel", line + "\n" + string.Join("\n", Enumerable.Repeat(Query, LogSearch.MaxMatches)));
        using var writer = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        var files = Files();
        var result = LogSearch.Find(files, Query, false, default);
        Assert.Equal(LogSearch.MaxMatches + 1, result.Total);
        Assert.Equal(LogSearch.MaxMatches, result.Matches.Count);
        var first = result.Matches[0];
        Assert.Equal(line, first.Line);
        Assert.Equal(Query, first.Found);
        Assert.StartsWith("…", first.Before);
        Assert.EndsWith("…", first.After);
        Assert.Throws<OperationCanceledException>(() => LogSearch.Find(files, Query, false, new CancellationToken(true)));
    }

    [AvaloniaFact]
    public async Task Window_uses_configured_folder_defaults_to_todays_story_and_searches_on_enter()
    {
        Write("Mirabel", "Red [gem].\nred [gem].\nRed gem!");
        Write("Sorren", Query, daysBack: 1);
        using var vm = new MainWindowViewModel([]);
        vm.ActivateCharacter("Mirabel");
        var previous = LogSettings.Load().Folder;
        vm.SetLogFolder(_root);
        var window = new LogSearchWindow { Model = vm };
        try
        {
            window.Show();
            window.Query.Text = "while loading";
            window.Query.Text = "";
            await WaitForIdle();
            Assert.Equal(2, window.Files.ItemCount);
            Assert.True(Assert.IsType<LogFile>(Assert.Single(window.Files.SelectedItems!.Cast<object>())).IsToday("Mirabel"));
            Assert.False(window.CaseSensitive.IsChecked);
            Assert.False(window.Search.IsEnabled);
            window.Query.Text = Query;
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.Search.IsEnabled);
            window.Query.Focus();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await WaitForIdle();
            Assert.Equal(2, window.Results.ItemCount);
            Assert.Equal(Query, window.FullLine.Text);
            window.Results.SelectedIndex = 1;
            Assert.Equal("red [gem].", window.FullLine.Text);

            Click(window.Clear);
            AssertCleared();
            Assert.False(window.Search.IsEnabled);
            Click(window.All);
            Assert.Equal(2, window.Files.SelectedItems!.Count);
            window.CaseSensitive.IsChecked = true;
            Click(window.Search);
            await WaitForIdle();
            Assert.Equal(2, window.Results.ItemCount);

            window.CaseSensitive.IsChecked = false;
            AssertCleared();
            Click(window.Search);
            await WaitForIdle();
            Assert.Equal(3, window.Results.ItemCount);

            window.Query.Text = "Red gem!";
            AssertCleared();
            Click(window.Search);
            window.Query.Text = "never found";
            AssertCleared();
            Click(window.Search);
            await WaitForIdle();
            Assert.Contains("No matches", window.Status.Text);
            Assert.Empty(window.Results.Items);
            Assert.False(window.CopyLine.IsEnabled);

            File.Delete(StoryLog.PathFor(_root, "Sorren", "", _today.AddDays(-1), false));
            window.Query.Text = Query;
            Click(window.Search);
            await WaitForIdle();
            Assert.True(window.Problems.IsVisible);
            Assert.Equal(2, window.Results.ItemCount);
            Click(window.Clear);
            AssertCleared();

            vm.SetLogFolder(Setup.Folder("Empty"));
            await WaitForIdle();
            Assert.Equal(0, window.Files.ItemCount);
            Assert.Contains("No logs", window.Status.Text);
            Assert.False(window.Search.IsEnabled);
        }
        finally
        {
            window.Close();
            vm.SetLogFolder(previous);
        }

        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        void AssertCleared()
        {
            Assert.Empty(window.Results.Items);
            Assert.True(string.IsNullOrEmpty(window.FullLine.Text));
            Assert.Equal("Complete line", window.SourceLine.Text);
            Assert.False(window.CopyLine.IsEnabled);
            Assert.False(window.Problems.IsVisible);
            Assert.True(string.IsNullOrEmpty(window.Errors.Text));
            Assert.False(window.CancelSearch.IsVisible);
            Assert.Equal("Choose files and enter text to search.", window.Status.Text);
        }

        async Task WaitForIdle()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (window.CancelSearch.IsVisible) await Task.Delay(10, timeout.Token);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
