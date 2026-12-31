using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

public sealed partial class HudView
{
    private LogSearchWindow? _logSearch;

    private void ShowLogSearch()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        if (_logSearch is null)
        {
            _logSearch = new LogSearchWindow { Model = _vm };
            _logSearch.Closed += (_, _) => _logSearch = null;
            _logSearch.Show(owner);
        }
        _logSearch.Activate();
    }
}

public sealed partial class LogSearchWindow : Window
{
    public required MainWindowViewModel Model { get; init; }
    private CancellationTokenSource? _running;
    private bool _hasSearch;

    public LogSearchWindow()
    {
        InitializeComponent();
        All.Click += (_, _) => Files.SelectAll();
        Clear.Click += (_, _) => Files.UnselectAll();
        Files.SelectionChanged += (_, _) => CriteriaChanged();
        CaseSensitive.IsCheckedChanged += (_, _) => CriteriaChanged();
        // TextChanged is deferred and can arrive after the user has already started the next search.
        Query.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) CriteriaChanged();
        };
        Query.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || !Search.IsEnabled) return;
            e.Handled = true;
            _ = SearchAsync();
        };
        Search.Click += (_, _) => _ = SearchAsync();
        CancelSearch.Click += (_, _) => _running?.Cancel();
        Refresh.Click += (_, _) => _ = RefreshAsync();
        Results.SelectionChanged += (_, _) => ShowLine();
        CopyLine.Click += async (_, _) =>
        {
            if (Results.SelectedItem is not LogMatch hit || Clipboard is null) return;
            try
            {
                await Clipboard.SetTextAsync(hit.Line);
                if (ReferenceEquals(Results.SelectedItem, hit)) CopyLine.Content = "Copied";
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                CopyLine.Content = "Try again";
            }
        };
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Model.PropertyChanged += FolderChanged;
        Query.Focus();
        _ = RefreshAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        Model.PropertyChanged -= FolderChanged;
        _running?.Cancel();
        _running = null;
        base.OnClosed(e);
    }

    private void FolderChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Model.LogFolder) && Folder.Text != Model.LogFolder) _ = RefreshAsync();
    }

    private void CriteriaChanged()
    {
        UpdateSelection();
        if (!_hasSearch) return; // Leave folder discovery and its status alone.

        _hasSearch = false;
        _running?.Cancel();
        _running = null;
        CancelSearch.IsVisible = false;
        ClearResults();
        Status.Text = "Choose files and enter text to search.";
    }

    private void ClearResults()
    {
        Problems.IsVisible = false;
        Errors.Text = null;
        Results.ItemsSource = null;
        ShowLine();
    }

    private void UpdateSelection()
    {
        var selected = Files.SelectedItems!.Count;
        Count.Text = $"{selected:N0} of {Files.ItemCount:N0} selected";
        All.IsEnabled = selected < Files.ItemCount;
        Clear.IsEnabled = selected > 0;
        Search.IsEnabled = selected > 0 && !string.IsNullOrWhiteSpace(Query.Text);
    }

    private void ShowLine()
    {
        var hit = Results.SelectedItem as LogMatch;
        SourceLine.Text = hit is null ? "Complete line" : $"Line {hit.Number}  ·  {hit.File.Name}";
        FullLine.Text = hit?.Line;
        FullLine.CaretIndex = 0;
        CopyLine.IsEnabled = hit is not null;
        CopyLine.Content = "Copy line";
    }

    private Task RefreshAsync()
    {
        _hasSearch = false;
        var root = Model.LogFolder;
        Folder.Text = root;
        ToolTip.SetTip(Folder, root);
        Files.ItemsSource = null;
        UpdateSelection();
        return RunAsync("Looking for logs…", token => LogSearch.Discover(root, token), logs =>
        {
            Files.ItemsSource = logs;
            Files.SelectedItem = logs.FirstOrDefault(file => file.IsToday(Model.HudCharacter));
            UpdateSelection();
            Status.Text = logs.Length == 0 ? "No logs found in this folder." : "Choose files and enter text to search.";
        });
    }

    private Task SearchAsync()
    {
        var query = Query.Text;
        if (string.IsNullOrWhiteSpace(query) || Files.SelectedItems is not { Count: > 0 } selected)
            return Task.CompletedTask;

        _hasSearch = true;
        var files = selected.Cast<LogFile>().OrderByDescending(file => file.Day).ToArray();
        var sensitive = CaseSensitive.IsChecked == true;
        var count = files.Length == 1 ? "1 file" : $"{files.Length:N0} files";
        return RunAsync($"Searching {count}…", token => LogSearch.Find(files, query, sensitive, token), result =>
        {
            var matches = result.Total switch { 0 => "No matches", 1 => "1 match", _ => $"{result.Total:N0} matches" };
            var read = result.FilesRead == files.Length ? count : $"{result.FilesRead:N0} of {count}";
            Status.Text = $"{matches}  ·  {read} read";
            if (result.Total > result.Matches.Count)
                Status.Text += $"  ·  Showing the first {result.Matches.Count:N0}";
            Problems.IsVisible = result.Errors.Count > 0;
            Errors.Text = "Could not read:" + Environment.NewLine + string.Join(Environment.NewLine, result.Errors);
            Results.ItemsSource = result.Matches;
            if (result.Matches.Count > 0) Results.SelectedIndex = 0;
        });
    }

    // Folder changes and new searches supersede any previous work, even if its UI callback is queued.
    private async Task RunAsync<T>(string message, Func<CancellationToken, T> work, Action<T> show)
    {
        _running?.Cancel();
        using var stop = new CancellationTokenSource();
        _running = stop;
        Status.Text = message;
        ClearResults();
        CancelSearch.IsVisible = true;
        try
        {
            var result = await Task.Run(() =>
            {
                Model.FlushLogs();
                return work(stop.Token);
            }, stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            show(result);
        }
        catch (OperationCanceledException)
        {
            if (_running == stop) Status.Text = "Canceled.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            if (_running == stop) Status.Text = ex.Message;
        }
        finally
        {
            if (_running == stop)
            {
                _running = null;
                CancelSearch.IsVisible = false;
            }
        }
    }
}
