using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Ironmantle.Services;

/// <summary>What makes a window that is not in front ask for attention. Shared by all characters.</summary>
public sealed class AlertSettings
{
    public bool LowHealth { get; set; } = true;

    /// <summary>Health counts as low under this percentage.</summary>
    public int HealthUnder { get; set; } = 50;

    public bool Stunned { get; set; } = true;

    public bool Dead { get; set; } = true;

    public bool Whisper { get; set; } = true;

    public bool Disconnected { get; set; } = true;

    private static string FilePath => Path.Combine(AppPaths.Root, "alerts.json");

    public static AlertSettings Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<AlertSettings>(File.ReadAllText(FilePath)) is { } loaded)
            {
                loaded.HealthUnder = Math.Clamp(loaded.HealthUnder, 1, 99);
                return loaded;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // The defaults do.
        }

        return new AlertSettings();
    }

    public void Save() => AppPaths.WriteWhole(FilePath, JsonSerializer.Serialize(this));
}

/// <summary>Makes a window's taskbar button flash until the window is brought to the front.</summary>
public static class TaskbarFlash
{
    private const uint Tray = 2;
    private const uint UntilInFront = 12;

    public static void Start(nint window)
    {
        if (window == 0 || !OperatingSystem.IsWindows())
        {
            return;
        }

        var info = new FlashInfo { Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = window, Flags = Tray | UntilInFront, Count = uint.MaxValue };
        FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public nint Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FlashInfo info);
}
