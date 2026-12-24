using Avalonia.Controls;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

public partial class HighlightsPage : UserControl
{
    public HighlightsPage()
    {
        InitializeComponent();

        // The colour squares fill whichever box you were in last.
        TextBoxColor.GotFocus += (_, _) => PickFor(background: false);
        BackBoxColor.GotFocus += (_, _) => PickFor(background: true);
        TextLabel.PointerPressed += (_, _) => TextBoxColor.Focus();
        BackLabel.PointerPressed += (_, _) => BackBoxColor.Focus();
        BrowseButton.Click += async (_, _) =>
        {
            if (DataContext is MainWindowViewModel viewModel && await FilePick.OpenAsync(this, "Choose a sound", "Sounds", "*.wav") is { } path)
            {
                viewModel.HighlightSound = path;
            }
        };
    }

    private void PickFor(bool background)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.HighlightPicksBackground = background;
        }
    }
}
