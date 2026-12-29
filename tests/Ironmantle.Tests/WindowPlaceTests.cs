using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

public sealed class WindowPlaceTests : IDisposable
{
    private static int _count;
    private readonly string _name = $"Placed{++_count}";

    public void Dispose() => WindowPlaces.Set(true);

    private static (Window Window, PlaceKeeper Keeper) Open(string? character)
    {
        var window = new Window { Width = 700, Height = 500 };
        var keeper = new PlaceKeeper(window);
        window.Show();
        keeper.Use(character);
        Dispatcher.UIThread.RunJobs();
        return (window, keeper);
    }

    private static void MoveAndClose(Window window, int x, int y, double width, double height)
    {
        window.Position = new PixelPoint(x, y);
        (window.Width, window.Height) = (width, height);
        Dispatcher.UIThread.RunJobs();
        window.Close();
    }

    private static (int, int, double, double) Of(Window window) => (window.Position.X, window.Position.Y, window.ClientSize.Width, window.ClientSize.Height);

    [AvaloniaFact]
    public void A_window_opens_where_its_character_had_it()
    {
        MoveAndClose(Open(_name).Window, 210, 120, 640, 480);
        MoveAndClose(Open(_name + "b").Window, 30, 40, 560, 420);

        Assert.Equal((210, 120, 640, 480), Of(Open(_name.ToUpperInvariant()).Window));
        Assert.Equal((30, 40, 560, 420), Of(Open(_name + "b").Window));
    }

    [AvaloniaFact]
    public void Another_character_in_the_same_window_takes_it_to_their_place()
    {
        MoveAndClose(Open(_name + "b").Window, 30, 40, 560, 420);
        var (window, keeper) = Open(_name);
        window.Position = new PixelPoint(300, 200);
        Dispatcher.UIThread.RunJobs();

        keeper.Use(_name + "b");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal((30, 40, 560, 420), Of(window));
        Assert.Equal(300, WindowPlaces.Load(_name)!.X);
    }

    [AvaloniaFact]
    public void Logging_in_again_does_not_move_the_window()
    {
        MoveAndClose(Open(_name).Window, 210, 120, 640, 480);
        var (window, keeper) = Open(_name);
        window.Position = new PixelPoint(50, 60);

        keeper.Use(_name);

        Assert.Equal(new PixelPoint(50, 60), window.Position);
    }

    [AvaloniaFact]
    public void A_place_on_a_screen_that_is_gone_is_not_used()
    {
        WindowPlaces.Save(_name, new WindowPlace(-9000, 200, 640, 480));
        Assert.Equal(700, Open(_name).Window.ClientSize.Width);
    }

    [AvaloniaFact]
    public void A_maximized_window_comes_back_maximized_and_knows_its_smaller_size()
    {
        WindowPlaces.Save(_name, new WindowPlace(210, 120, 640, 480));
        var (window, _) = Open(_name);
        window.WindowState = WindowState.Maximized;
        Dispatcher.UIThread.RunJobs();
        window.Close();

        Assert.Equal(new WindowPlace(210, 120, 640, 480, true), WindowPlaces.Load(_name));
        Assert.Equal(WindowState.Maximized, Open(_name).Window.WindowState);
    }

    [AvaloniaFact]
    public void Minimized_is_not_a_place()
    {
        WindowPlaces.Save(_name, new WindowPlace(210, 120, 640, 480));
        var (window, _) = Open(_name);
        window.WindowState = WindowState.Minimized;
        window.Close();
        Assert.Equal(new WindowPlace(210, 120, 640, 480), WindowPlaces.Load(_name));
    }

    [AvaloniaFact]
    public void Nothing_is_kept_or_moved_with_the_option_off()
    {
        using var vm = new MainWindowViewModel([]);
        Assert.True(vm.RememberWindowPlaces);
        WindowPlaces.Save(_name, new WindowPlace(210, 120, 640, 480));
        vm.RememberWindowPlaces = false;

        var (window, _) = Open(_name);
        Assert.Equal(700, window.ClientSize.Width);
        MoveAndClose(window, 5, 6, 555, 444);

        Assert.Equal(new WindowPlace(210, 120, 640, 480), WindowPlaces.Load(_name));
        vm.RememberWindowPlaces = true;
        Assert.True(WindowPlaces.On);
    }

    [AvaloniaFact]
    public void A_damaged_file_is_ignored()
    {
        WindowPlaces.Save(_name, new WindowPlace(1, 2, 640, 480));
        File.WriteAllText(Directory.GetFiles(Path.Combine(AppPaths.Root, "window-places"), _name.ToLowerInvariant() + ".json").Single(), "{oops");
        Assert.Null(WindowPlaces.Load(_name));
    }

    [AvaloniaFact]
    public void The_game_window_goes_to_the_place_of_whoever_logs_in()
    {
        WindowPlaces.Save(_name, new WindowPlace(210, 120, 900, 700));
        using var vm = new MainWindowViewModel([]);
        var window = new MainWindow { DataContext = vm };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        vm.ActivateCharacter(_name);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal((210, 120, 900, 700), Of(window));
        window.Close();
    }
}
