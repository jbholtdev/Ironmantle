using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Ironmantle.Controls;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

public sealed partial class HudView
{
    private ReportWindow? _reports;

    internal MenuItem ReportMenu()
    {
        var menu = new MenuItem { Header = "Combat Reports" };
        menu.Items.Add(Item("Today", () => ShowReports(0, 0)));
        menu.Items.Add(Item("Yesterday", () => ShowReports(1, 1)));
        menu.Items.Add(Item("Last 7 days", () => ShowReports(6, 0)));
        menu.Items.Add(Item("Custom range...", () => ShowReports(6, 0, false)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Logging settings...", () => _vm.OpenProfileLoggingCommand.Execute(null)));
        return menu;
    }

    private void ShowReports(int daysBack, int through, bool run = true)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        if (_reports is null)
        {
            _reports = new ReportWindow(_vm);
            _reports.Closed += (_, _) => _reports = null;
            _reports.Show(owner);
        }
        _reports.Activate();
        _reports.SelectRange(DateTime.Today.AddDays(-daysBack), DateTime.Today.AddDays(-through), run);
    }
}

internal sealed class ReportWindow : Window
{
    private readonly CalendarDatePicker _from = new();
    private readonly CalendarDatePicker _to = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = HudTheme.Muted };
    private readonly ProgressBar _busy = new() { IsVisible = false, IsIndeterminate = true, Height = 4 };
    private readonly Button _build;
    private readonly Button _cancel;
    private readonly MainWindowViewModel _vm;
    private CancellationTokenSource? _running;

    internal ReportWindow(MainWindowViewModel vm)
    {
        _vm = vm;
        Title = "Combat Reports";
        Width = 495;
        CanResize = false;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = HudTheme.Body;
        FontSize = 14;
        Background = HudTheme.Ground;
        var dates = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 12 };
        foreach (var (name, picker) in new[] { ("From", _from), ("Through", _to) })
        {
            picker.HorizontalAlignment = HorizontalAlignment.Stretch;
            picker.DisplayDateEnd = DateTime.Today;
            var field = new StackPanel { Spacing = 4, Children = { new TextBlock { Text = name }, picker } };
            Grid.SetColumn(field, dates.Children.Count);
            dates.Children.Add(field);
        }
        _build = InventoryWindow.Button("Build report", () => _ = RunAsync(), null);
        _cancel = InventoryWindow.Button("Cancel", () => _running?.Cancel(), null);
        _cancel.IsVisible = false;
        var folder = InventoryWindow.Button("Saved reports", () =>
        {
            _status.Text = !Directory.Exists(CombatReports.Folder) ? "No saved reports yet." : FilePick.Show(CombatReports.Folder) ?? "";
        }, CombatReports.Folder);
        Content = new StackPanel
        {
            Margin = new Thickness(18), Spacing = 12,
            Children =
            {
                new TextBlock { Text = "Combat Reports", Foreground = HudTheme.Gold, FontFamily = HudTheme.Caps, FontSize = 21 },
                dates,
                new TextBlock { Text = "Uses all characters with raw XML logs in this folder. The report opens locally in your browser.", TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = vm.LogFolder, TextWrapping = TextWrapping.Wrap, Foreground = HudTheme.Muted },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _build, _cancel, folder } },
                _busy, _status
            }
        };
        Closed += (_, _) => _running?.Cancel();
    }

    internal void SelectRange(DateTime start, DateTime end, bool run)
    {
        if (_running is not null) return;
        _from.SelectedDate = start;
        _to.SelectedDate = end;
        _status.Text = "Both dates are included.";
        if (run) _ = RunAsync();
    }

    private async Task RunAsync()
    {
        if (_running is not null) return;
        if (_from.SelectedDate is not { } start || _to.SelectedDate is not { } end || start > end)
        {
            _status.Text = "Choose both dates, with the start on or before the end.";
            return;
        }

        using var stop = new CancellationTokenSource();
        _running = stop;
        _from.IsEnabled = _to.IsEnabled = _build.IsEnabled = false;
        _cancel.IsVisible = _busy.IsVisible = true;
        _status.Text = "Reading combat logs… You can keep playing while this runs.";
        try
        {
            var path = await _vm.BuildReportAsync(start, end, stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            _status.Text = FilePick.Show(path) ?? $"Opened {Path.GetFileName(path)}. Build again to include new fights.";
        }
        catch (OperationCanceledException) { _status.Text = "Canceled."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            _status.Text = ex.Message;
        }
        finally
        {
            _running = null;
            _from.IsEnabled = _to.IsEnabled = _build.IsEnabled = true;
            _cancel.IsVisible = _busy.IsVisible = false;
        }
    }
}
