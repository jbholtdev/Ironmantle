using Avalonia.Controls;
using Avalonia.Interactivity;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

public partial class ThemesPage : UserControl
{
    private const string Kind = "Ironmantle themes";
    private const string Extension = "imtheme";

    public ThemesPage() => InitializeComponent();

    private MainWindowViewModel? Model => DataContext as MainWindowViewModel;

    private async void Import_OnClick(object? sender, RoutedEventArgs e)
    {
        if (Model is { } model && await FilePick.OpenAsync(this, "Import a theme", Kind, "*." + Extension) is { } path)
        {
            model.ImportTheme(path);
        }
    }

    private async void Export_OnClick(object? sender, RoutedEventArgs e)
    {
        if (Model is { } model && await FilePick.SaveAsync(this, "Export this theme", Kind, Extension, AppPaths.SafeName(model.CurrentThemeName)) is { } path)
        {
            model.ExportTheme(path);
        }
    }

    private void Color_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ThemePartViewModel part } button)
        {
            ColorFlyout.Show(button, part.Color, picked => part.Text = picked);
        }
    }
}
