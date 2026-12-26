using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

public partial class LoggingPage : UserControl
{
    public LoggingPage() => InitializeComponent();

    private MainWindowViewModel? Model => DataContext as MainWindowViewModel;

    private async void ChooseFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        if (Model is { } model && await FilePick.FolderAsync(this, "Folder for the logs") is { } folder)
        {
            model.SetLogFolder(folder);
        }
    }

    private void UsualFolder_OnClick(object? sender, RoutedEventArgs e) => Model?.SetLogFolder(null);

    private void OpenFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            model.FlushLogs();
            model.SayAboutLogs(Directory.Exists(model.LogFolder) ? FilePick.Show(model.LogFolder) : "There are no logs yet.");
        }
    }

    private void OpenTroubleshooting_OnClick(object? sender, RoutedEventArgs e) =>
        Model?.SayAboutLogs(Directory.Exists(DebugLog.Folder) ? FilePick.Show(DebugLog.Folder) : "There are no troubleshooting files yet.");

    private void OpenToday_OnClick(object? sender, RoutedEventArgs e)
    {
        if (Model is { } model)
        {
            model.FlushLogs();
            model.SayAboutLogs(model.TodaysLog is { } log ? FilePick.Show(log) : "Nothing has been logged for this character today.");
        }
    }
}
