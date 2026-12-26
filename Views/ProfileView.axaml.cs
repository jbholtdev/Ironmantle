using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

public partial class ProfileView : UserControl
{
    public ProfileView()
    {
        InitializeComponent();
    }

    private void ExportButton_OnClick(object? sender, RoutedEventArgs e) => (DataContext as MainWindowViewModel)?.SettingsFile.StartExport();

    private async void ImportButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && await SettingsFileView.ChooseAsync(this) is { } path)
        {
            viewModel.SettingsFile.StartImport(path);
        }
    }

    private void AddKeyBindingButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        viewModel.BeginAddKeyBinding();
        Dispatcher.UIThread.Post(() => KeyBindingCaptureBox.Focus(), DispatcherPriority.Input);
    }

    private void KeyBindingCaptureBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        viewModel.CapturePendingKeyGesture(HotkeyFormatter.KeyOf(e), e.KeyModifiers);
        e.Handled = true;
    }
}
