using Avalonia.Controls;
using Avalonia.Interactivity;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

public partial class GameSettingsPage : UserControl
{
    public GameSettingsPage() => InitializeComponent();

    private void MoreColors_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: GameColorViewModel row } button)
        {
            ColorFlyout.Show(button, row.Color.Brush.Color, picked => row.Text = picked);
        }
    }
}
