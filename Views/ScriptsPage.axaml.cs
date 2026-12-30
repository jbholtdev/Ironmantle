using Avalonia.Controls;
using Avalonia.Threading;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

public partial class ScriptsPage : UserControl
{
    public ScriptsPage()
    {
        InitializeComponent();
        LichList.DoubleTapped += (_, _) => (DataContext as MainWindowViewModel)?.EditScriptCommand.Execute(null);
        FromFile.Click += async (_, _) =>
        {
            if (DataContext is MainWindowViewModel viewModel &&
                await FilePick.OpenAsync(this, "Choose a script", "Scripts", !viewModel.ShowTypedScripts ? "*.lic" : viewModel.CSharpScriptsOn ? "*.cs;*.txt;*.cmd;*.wiz" : "*.txt;*.cmd;*.wiz") is { } path)
            {
                viewModel.AddScriptFile(path);
            }
        };
        MenuItems.Click += (_, _) =>
        {
            if (DataContext is MainWindowViewModel viewModel)
            {
                MenuItemsFlyout.For(viewModel).ShowAt(MenuItems);
            }
        };
        AddRow.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && AddRow.IsVisible)
            {
                Dispatcher.UIThread.Post(() => NewName.Focus(), DispatcherPriority.Input);
            }
        };
        TypedList.DoubleTapped += (_, _) => (DataContext as MainWindowViewModel)?.EditScriptCommand.Execute(null);
    }
}
