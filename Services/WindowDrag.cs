using System;
using System.Runtime.InteropServices;

namespace Ironmantle.Services;

/// <summary>Windows itself moves a window's edge with the mouse, and stops when the mouse is no longer held by the window.</summary>
internal static class WindowDrag
{
    public static void LetGo()
    {
        if (OperatingSystem.IsWindows())
        {
            ReleaseCapture();
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReleaseCapture();
}
