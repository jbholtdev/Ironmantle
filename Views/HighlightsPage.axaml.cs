using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Ironmantle.Services;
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
        MoreColors.Click += (_, _) =>
        {
            if (DataContext is MainWindowViewModel viewModel)
            {
                var start = viewModel.HighlightPicksBackground ? viewModel.HighlightSampleBack : viewModel.HighlightSampleBrush;
                ColorFlyout.Show(MoreColors, start is ISolidColorBrush { Color: { A: > 0 } color } ? color : Colors.Black, picked => viewModel.PickHighlightColorCommand.Execute(picked));
            }
        };
        BrowseButton.Click += async (_, _) =>
        {
            if (DataContext is MainWindowViewModel viewModel && await FilePick.OpenAsync(this, "Choose a sound", "Sounds", "*.wav") is { } path)
            {
                viewModel.HighlightSound = path;
            }
        };

        PlayButton.IsVisible = WindowsButton.IsVisible = Sounds.CanPlay;
        WindowsButton.Click += (_, _) => ShowWindowsSounds();

        // Another window may have changed it.
        AttachedToVisualTree += (_, _) => (DataContext as MainWindowViewModel)?.CheckMute();
    }

    /// <summary>Picking one plays it, and the list stays open to try the next.</summary>
    private void ShowWindowsSounds()
    {
        var sounds = Sounds.BuiltIn();
        var list = new ListBox { ItemsSource = sounds.Select(Path.GetFileNameWithoutExtension).ToList(), Width = 260, MaxHeight = 320 };
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedIndex >= 0 && DataContext is MainWindowViewModel viewModel)
            {
                viewModel.HighlightSound = sounds[list.SelectedIndex];
                viewModel.PlayHighlightSoundCommand.Execute(null);
            }
        };
        var flyout = new Flyout { Content = list, Placement = PlacementMode.Top };
        flyout.FlyoutPresenterClasses.Add("iron");
        flyout.ShowAt(WindowsButton);
    }

    private void PickFor(bool background)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.HighlightPicksBackground = background;
        }
    }
}
