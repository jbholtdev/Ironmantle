using Avalonia.Controls;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

public partial class ImportView : UserControl
{
    public ImportView()
    {
        InitializeComponent();
        BrowseButton.Click += async (_, _) =>
        {
            if (DataContext is MainWindowViewModel viewModel && await FilePick.OpenAsync(this, "Choose your Wrayth settings", "Wrayth settings", "*.xml") is { } path)
            {
                viewModel.ImportPath = path;
                viewModel.ReadImportCommand.Execute(null);
            }
        };
    }
}
