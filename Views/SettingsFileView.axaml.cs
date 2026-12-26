using System.Threading.Tasks;
using Avalonia.Controls;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

public partial class SettingsFileView : UserControl
{
    private const string Kind = "Ironmantle settings";

    public SettingsFileView()
    {
        InitializeComponent();
        ExportButton.Click += async (_, _) =>
        {
            if (DataContext is SettingsFileViewModel settings && await FilePick.SaveAsync(this, "Export settings", Kind, "json", SettingsFileViewModel.SuggestedName) is { } path)
            {
                settings.Export(path);
            }
        };
        ChooseButton.Click += async (_, _) =>
        {
            if (DataContext is SettingsFileViewModel settings && await ChooseAsync(this) is { } path)
            {
                settings.StartImport(path);
            }
        };
    }

    public static Task<string?> ChooseAsync(Control from) => FilePick.OpenAsync(from, "Choose a settings file", Kind, "*.json");
}
