using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

public partial class BackupsPage : UserControl
{
    public BackupsPage() => InitializeComponent();

    private MainWindowViewModel? Model => DataContext as MainWindowViewModel;

    private async void ChooseFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        if (Model is { } model && await FilePick.FolderAsync(this, "Folder for the backups") is { } folder)
        {
            model.SetBackupFolder(folder);
        }
    }

    private void UsualFolder_OnClick(object? sender, RoutedEventArgs e) => Model?.SetBackupFolder(null);

    private void OpenFolder_OnClick(object? sender, RoutedEventArgs e) =>
        Model?.SayAboutBackups(Directory.Exists(Model.BackupFolder) ? FilePick.Show(Model.BackupFolder) : "There are no backups yet.");

    private void Restore_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: BackupCopyViewModel row })
        {
            Model?.RestoreSettings(row.Copy);
        }
    }

    private void Open_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: BackupCopyViewModel row })
        {
            Model?.SayAboutBackups(FilePick.Show(row.Copy.Path));
        }
    }
}
