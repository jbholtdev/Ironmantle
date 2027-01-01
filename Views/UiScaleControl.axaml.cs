using Avalonia.Controls;
using Avalonia.Interactivity;
using Ironmantle.Models;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

public partial class UiScaleControl : StackPanel
{
    public UiScaleControl() => InitializeComponent();

    private void Smaller(object? sender, RoutedEventArgs e) => Change(-HudSettings.UiScaleStep);
    private void Larger(object? sender, RoutedEventArgs e) => Change(HudSettings.UiScaleStep);
    private void Reset(object? sender, RoutedEventArgs e) => Change(0);

    private void Change(int step)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.SetUiScale(step == 0 ? 100 : vm.UiScale + step);
        }
    }
}
