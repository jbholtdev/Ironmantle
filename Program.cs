using Avalonia;
using System;

namespace Ironmantle;

sealed class Program
{
    public static string[] StartupArguments { get; private set; } = Array.Empty<string>();

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // The same program runs C# scripts, in a process without a window.
        if (args is [Scripting.ScriptHost.Switch])
        {
            Scripting.ScriptHost.Run();
            return;
        }

        StartupArguments = args;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        Services.AppUpdates.StartInstaller();
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
