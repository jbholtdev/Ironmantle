using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;

// Settings and maps are shared by the whole program, so tests take turns.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
[assembly: AvaloniaTestApplication(typeof(Ironmantle.Tests.Screen))]

namespace Ironmantle.Tests;

/// <summary>Colours and cursors need a screen, or something that passes for one. Tests that touch them are AvaloniaFact or AvaloniaTheory.</summary>
public static class Screen
{
    public static AppBuilder BuildAvaloniaApp() => (Pictures.Folder is null ? AppBuilder.Configure<Application>() : AppBuilder.Configure<App>()).UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>Points Ironmantle at an empty folder before anything in it runs, so no test touches real settings.</summary>
internal static class Setup
{
    public static string Home { get; } = Directory.CreateTempSubdirectory("ironmantle-tests-").FullName;

    public static int UpdatePort { get; } = FreePort();

    [ModuleInitializer]
    internal static void Begin()
    {
        Environment.SetEnvironmentVariable("IRONMANTLE_DATA", Path.Combine(Home, "data"));
        Environment.SetEnvironmentVariable("IRONMANTLE_LICH", Folder("no-lich"));
        // Only the name index is needed. The pictures themselves can stay in Git LFS.
        var library = Folder("library");
        Write(library, "Creatures/creatures.json", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "creatures.json")));
        Environment.SetEnvironmentVariable("IRONMANTLE_LIBRARY", Pictures.Folder is null ? library : Path.Combine(HelpTests.Repository, "Library"));
        Environment.SetEnvironmentVariable("IRONMANTLE_UPDATES", $"http://127.0.0.1:{UpdatePort}");
        Environment.SetEnvironmentVariable("IRONMANTLE_GROUP_PORT", FreePort().ToString());
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                Directory.Delete(Home, recursive: true);
            }
            catch (IOException)
            {
                // Left for Windows to clean up.
            }
        };
    }

    /// <summary>A new folder for one test.</summary>
    public static string Folder(string name) => Directory.CreateDirectory(Path.Combine(Home, $"{name}-{Guid.NewGuid():N}")).FullName;

    public static void Write(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
