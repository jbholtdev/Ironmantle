using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Threading;

namespace Ironmantle.Services;

/// <summary>
/// A window that a Lich script opened, kept over a panel. It stays a window of its own, with Lich's process:
/// making it a child of ours would tie the two programs' input together, and a busy script would hold up typing.
/// UI thread only.
/// </summary>
public sealed class LichWindow
{
    // What it looked like before, kept on the window itself so another Ironmantle can put it back after a crash.
    private const string OldStyle = "Ironmantle.Style";
    private const string OldExtra = "Ironmantle.Extra";

    /// <summary>Each one that is kept, and the window of ours it lies over.</summary>
    private static readonly Dictionary<nint, nint> Hosts = [];
    private static nint _front;

    /// <summary>Let go, but Lich has not given it back its frame yet, which a busy one takes a while for.</summary>
    private static readonly Dictionary<nint, LichWindow> Leaving = [];

    private PixelRect _before;
    private nint _style;
    private nint _extra;
    private Task _styling = Task.CompletedTask;
    private Task _asking = Task.CompletedTask;
    private Task _cutting = Task.CompletedTask;
    private PixelRect? _cut;
    private volatile bool _cutAgain;
    private bool _released;

    internal LichWindow(nint handle, string id)
    {
        Handle = handle;
        Id = id;
        Title = Win32.Title(handle);
        _before = Win32.Box(handle);
        Size = Win32.InnerSize(handle);
    }

    public nint Handle { get; }

    /// <summary>The same each time the script opens it, so its panel comes back to where it was.</summary>
    public string Id { get; }

    public string Title { get; internal set; }

    /// <summary>The size the script gave it, in pixels, without a frame.</summary>
    public PixelSize Size { get; private set; }

    /// <summary>It will not get smaller than this, whatever it is told.</summary>
    public PixelSize Least { get; private set; }

    /// <summary>Asks how small it can be, which changes with what the script puts in it.</summary>
    internal void AskLeast()
    {
        if (_asking.IsCompleted)
        {
            _asking = Task.Run(() =>
            {
                if (Win32.LeastSize(Handle) is { } least)
                {
                    Least = least;
                }
            });
        }
    }

    /// <summary>Takes the frame and the taskbar button away.</summary>
    internal void Strip()
    {
        Hosts[Handle] = 0;
        if (Leaving.Remove(Handle, out var last) && !last._styling.IsCompleted)
        {
            // It still looks the way it did in its panel, so what it was like before comes from there.
            (_before, _style, _extra, Size) = (last._before, last._style, last._extra, last.Size);
            _styling = TakeAgain(last._styling);
            return;
        }

        _style = Win32.GetProp(Handle, OldStyle);
        _extra = Win32.GetProp(Handle, OldExtra);
        if (_style == 0)
        {
            _style = Win32.GetWindowLongPtr(Handle, Win32.Style);
            _extra = Win32.GetWindowLongPtr(Handle, Win32.ExtraStyle);
            Remember();
        }

        Restyle();
    }

    private void Remember()
    {
        Win32.SetProp(Handle, OldStyle, _style);
        Win32.SetProp(Handle, OldExtra, _extra);
    }

    // Its frame is taken away again by the next Show, once this is done.
    private async Task TakeAgain(Task leaving)
    {
        await leaving.ConfigureAwait(false);
        Remember();
    }

    // Lich answers these itself, so a busy one would keep us waiting.
    private void Restyle()
    {
        if (!_styling.IsCompleted)
        {
            return;
        }

        _styling = Task.Run(() =>
        {
            Win32.SetWindowLongPtr(Handle, Win32.Style, Win32.GetWindowLongPtr(Handle, Win32.Style) & ~Win32.Frame);
            Win32.SetWindowLongPtr(Handle, Win32.ExtraStyle, (Win32.GetWindowLongPtr(Handle, Win32.ExtraStyle) | Win32.ToolWindow) & ~Win32.AppWindow);
            Win32.SetWindowPos(Handle, Win32.NotTopmost, 0, 0, 0, 0, Win32.NoMove | Win32.NoSize | Win32.NoActivate | Win32.FrameChanged | Win32.Async);
            Win32.LeaveTaskbar(Handle);
        });
    }

    /// <summary>
    /// Lays it over a spot of the host window, just above the host. Call again whenever either may have moved.
    /// With a view, only that part of the spot is seen.
    /// </summary>
    public void Show(nint host, PixelRect spot, PixelRect? view)
    {
        if (_released || host == 0 || spot.Width < 1 || spot.Height < 1)
        {
            return;
        }

        if ((Win32.GetWindowLongPtr(Handle, Win32.Style) & Win32.Caption) == Win32.Caption || (Win32.GetWindowLongPtr(Handle, Win32.ExtraStyle) & Win32.Topmost) != 0)
        {
            // The script changed something about it, and the frame came back with that.
            Restyle();
        }

        Cut(view is { } part ? new PixelRect(part.X - spot.X, part.Y - spot.Y, part.Width, part.Height) : null);
        Hosts[Handle] = host;
        var above = IsRightAbove(host);
        if (above && Win32.Box(Handle) == spot)
        {
            return;
        }

        Win32.SetWindowPos(Handle, above ? 0 : Win32.GetWindow(host, Win32.Previous), spot.X, spot.Y, spot.Width, spot.Height,
            Win32.NoActivate | Win32.Async | (above ? Win32.NoOrder : 0));
    }

    // Waits for Lich too, so only the newest one counts.
    private void Cut(PixelRect? part)
    {
        if (_cut == part)
        {
            return;
        }

        _cut = part;
        _cutAgain = true;
        if (_cutting.IsCompleted)
        {
            _cutting = Task.Run(() =>
            {
                while (_cutAgain)
                {
                    _cutAgain = false;
                    Win32.Cut(Handle, _cut);
                }
            });
        }
    }

    /// <summary>
    /// Out of sight, but where it would be. Scripts save where their windows are, so it is not moved off the screen
    /// for this: it goes behind the host.
    /// </summary>
    public void Tuck(nint host)
    {
        if (_released)
        {
            return;
        }

        if (!Win32.IsWindow(host) || Win32.IsIconic(host))
        {
            Win32.SetWindowPos(Handle, 0, -30000, -30000, 0, 0, Win32.NoSize | Win32.NoOrder | Win32.NoActivate | Win32.Async);
            return;
        }

        var room = Win32.Box(host);
        var now = Win32.Box(Handle);
        var (width, height) = (Math.Min(now.Width, room.Width), Math.Min(now.Height, room.Height));
        Win32.SetWindowPos(Handle, host, Math.Clamp(now.X, room.X, room.Right - width), Math.Clamp(now.Y, room.Y, room.Bottom - height), width, height, Win32.NoActivate | Win32.Async);
    }

    /// <summary>Whether nothing that could be seen lies between it and the host.</summary>
    private bool IsRightAbove(nint host)
    {
        for (var at = Win32.GetWindow(host, Win32.Previous); at != 0; at = Win32.GetWindow(at, Win32.Previous))
        {
            if (at == Handle)
            {
                return true;
            }

            if (Win32.IsWindowVisible(at) && !Hosts.ContainsKey(at) && Win32.OwnerProcess(at) != Environment.ProcessId)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>It was clicked, so the host comes up from behind other programs with it.</summary>
    internal static void OnFront(nint window)
    {
        _front = Hosts.GetValueOrDefault(window) != 0 ? window : 0;
        if (_front != 0 && Hosts[window] is var host && Win32.IsWindow(host))
        {
            Win32.SetWindowPos(host, window, 0, 0, 0, 0, Win32.NoMove | Win32.NoSize | Win32.NoActivate);
        }
    }

    /// <summary>
    /// For the host's own messages. Clicking the host after a script's window would put the host on top for a moment
    /// before that window could follow, and it would blink; the host goes right below it instead.
    /// </summary>
    public static nint OnHostMessage(nint host, uint message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == Win32.PositionChanging && _front != 0 && lParam != 0 && Hosts.GetValueOrDefault(_front) == host)
        {
            var change = Marshal.PtrToStructure<Win32.Position>(lParam);
            if ((change.Flags & Win32.NoOrder) == 0 && change.After == 0 && Win32.IsWindowVisible(_front))
            {
                change.After = _front;
                Marshal.StructureToPtr(change, lParam, false);
            }
        }

        return 0;
    }

    /// <summary>What the button in its title bar did.</summary>
    public void AskToClose() => Win32.PostMessage(Handle, Win32.CloseMessage, 0, 0);

    /// <summary>An ordinary window again, as big as it was.</summary>
    internal void Release()
    {
        if (_released)
        {
            return;
        }

        _released = true;
        Hosts.Remove(Handle);
        _front = _front == Handle ? 0 : _front;
        if (!Win32.IsWindow(Handle))
        {
            return;
        }

        _cut = null;
        Leaving[Handle] = this;
        var before = Task.WhenAll(_styling, _cutting);
        _styling = Task.Run(async () =>
        {
            await before;
            Win32.Cut(Handle, null);
            Win32.SetWindowLongPtr(Handle, Win32.Style, _style);
            Win32.SetWindowLongPtr(Handle, Win32.ExtraStyle, _extra);
            Win32.RemoveProp(Handle, OldStyle);
            Win32.RemoveProp(Handle, OldExtra);
            Win32.SetWindowPos(Handle, (_extra & Win32.Topmost) != 0 ? Win32.OnTop : 0, _before.X, _before.Y, _before.Width, _before.Height, Win32.FrameChanged | Win32.NoActivate | Win32.Async);
            Win32.JoinTaskbar(Handle);
        });
    }

    /// <summary>Those that have their frame back need no remembering.</summary>
    internal static void ForgetLeft()
    {
        foreach (var done in Leaving.Where(pair => pair.Value._styling.IsCompleted).Select(pair => pair.Key).ToList())
        {
            Leaving.Remove(done);
        }
    }

    internal Task Settled => _styling;
}

/// <summary>Finds the windows that the scripts of one Lich open. Windows only; elsewhere they stay as they are.</summary>
public sealed partial class LichWindows : IDisposable
{
    private readonly Dictionary<nint, LichWindow> _here = [];
    private readonly HashSet<nint> _loose = [];
    private readonly DispatcherTimer _timer;
    private readonly List<nint> _hooks = [];
    private Win32.EventHook? _heard;
    private uint _process;

    public LichWindows()
    {
        // Mostly the hooks tell us sooner.
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(700), DispatcherPriority.Background, (_, _) => Look());
        _timer.Stop();
    }

    public event Action<LichWindow>? Opened;

    public event Action<LichWindow>? Closed;

    public event Action<LichWindow>? Renamed;

    /// <summary>Something may have moved or been reordered.</summary>
    public event Action? Stirred;

    /// <summary>Whether a window, by its id, should get a panel.</summary>
    public Func<string, bool> Wanted { get; set; } = _ => true;

    public IReadOnlyCollection<LichWindow> Here => _here.Values;

    /// <summary>Starts over with another Lich.</summary>
    public void Watch(int process)
    {
        Stop();
        if (!OperatingSystem.IsWindows() || process <= 0)
        {
            return;
        }

        _process = (uint)process;
        _heard = OnEvent;
        _hooks.Add(Win32.SetWinEventHook(Win32.Destroyed, Win32.Hidden, 0, _heard, _process, 0, 0));
        _hooks.Add(Win32.SetWinEventHook(Win32.NameChanged, Win32.NameChanged, 0, _heard, _process, 0, 0));
        _hooks.Add(Win32.SetWinEventHook(Win32.Foreground, Win32.Foreground, 0, _heard, 0, 0, 0));
        _timer.Start();
        Look();
    }

    /// <summary>Lets every window go.</summary>
    public void Stop()
    {
        _timer.Stop();
        _hooks.ForEach(hook => Win32.UnhookWinEvent(hook));
        _hooks.Clear();
        _process = 0;
        foreach (var window in _here.Values.ToList())
        {
            Drop(window);
        }

        _loose.Clear();
    }

    private void OnEvent(nint hook, uint kind, nint window, int what, int child, uint thread, uint time)
    {
        if (kind == Win32.Foreground)
        {
            LichWindow.OnFront(window);
            Stirred?.Invoke();
        }
        else if (what == 0 && child == 0)
        {
            Look();
        }
    }

    /// <summary>Compares what is open now with what was open before.</summary>
    public void Look()
    {
        if (_process == 0)
        {
            return;
        }

        var open = Win32.TopWindows().Where(IsScriptWindow).ToHashSet();
        _loose.IntersectWith(open);
        LichWindow.ForgetLeft();
        foreach (var gone in _here.Values.Where(window => !open.Contains(window.Handle)).ToList())
        {
            Drop(gone);
        }

        foreach (var window in _here.Values.ToList())
        {
            window.AskLeast();
            if (Win32.Title(window.Handle) is { Length: > 0 } title && title != window.Title)
            {
                window.Title = title;
                Renamed?.Invoke(window);
            }
        }

        foreach (var handle in open.Where(handle => !_here.ContainsKey(handle) && !_loose.Contains(handle)))
        {
            var id = IdFor(Win32.Title(handle));
            if (!Wanted(id))
            {
                continue;
            }

            var window = new LichWindow(handle, id);
            _here[handle] = window;
            window.Strip();
            window.AskLeast();
            Opened?.Invoke(window);
        }

        Stirred?.Invoke();
    }

    /// <summary>Makes it an ordinary window again, until the script opens it anew.</summary>
    public void LetGo(LichWindow window)
    {
        _loose.Add(window.Handle);
        Drop(window);
    }

    /// <summary>Looks again at windows that were let go.</summary>
    public void TakeBack()
    {
        _loose.Clear();
        Look();
    }

    private void Drop(LichWindow window)
    {
        if (_here.Remove(window.Handle))
        {
            window.Release();
            Closed?.Invoke(window);
        }
    }

    // A dialog that asks something, or belongs to another window, stays an ordinary window.
    private bool IsScriptWindow(nint handle) =>
        Win32.OwnerProcess(handle) == _process && Win32.IsWindowVisible(handle) && Win32.ClassOf(handle).StartsWith("gdkWindowToplevel", StringComparison.Ordinal) &&
        Win32.GetWindow(handle, Win32.Owner) == 0 && Win32.Title(handle).Length > 0 && (_here.ContainsKey(handle) || !IsDialog(handle));

    // Those cannot be minimised. Neither can the small tool windows, such as the map, but they are marked as such.
    private static bool IsDialog(nint handle) =>
        (Win32.GetWindowLongPtr(handle, Win32.Style) & (Win32.Caption | Win32.MinimizeButton)) == Win32.Caption &&
        (Win32.GetWindowLongPtr(handle, Win32.ExtraStyle) & Win32.ToolWindow) == 0;

    /// <summary>Titles often have a count or a version in them, which must not make it another window.</summary>
    private string IdFor(string title)
    {
        var id = "window:" + Digits().Replace(title, "#").Trim();
        var number = 1;
        while (_here.Values.Any(window => window.Id == (number == 1 ? id : $"{id} ({number})")))
        {
            number++;
        }

        return number == 1 ? id : $"{id} ({number})";
    }

    [GeneratedRegex(@"\d+(?:[.,:]\d+)*")]
    private static partial Regex Digits();

    public void Dispose()
    {
        var windows = _here.Values.ToList();
        Stop();

        // Lich still has to save things, and its windows need their frames back if it stays.
        Task.WaitAll(windows.Select(window => window.Settled).ToArray(), 500);
    }
}

/// <summary>The parts of Windows that <see cref="LichWindows"/> needs.</summary>
internal static class Win32
{
    public const int Style = -16;
    public const int ExtraStyle = -20;
    public const nint Caption = 0x00C00000;
    public const nint Frame = Caption | 0x00040000 | 0x00080000 | 0x00020000 | 0x00010000;
    public const nint MinimizeButton = 0x20000;
    public const nint ToolWindow = 0x80;
    public const nint AppWindow = 0x40000;
    public const nint Topmost = 0x8;
    public const nint OnTop = -1;
    public const nint NotTopmost = -2;
    public const uint NoSize = 0x1;
    public const uint NoMove = 0x2;
    public const uint NoOrder = 0x4;
    public const uint NoActivate = 0x10;
    public const uint FrameChanged = 0x20;
    public const uint Async = 0x4000;
    public const uint Previous = 3;
    public const uint Owner = 4;
    public const uint CloseMessage = 0x10;
    public const uint PositionChanging = 0x46;
    private const uint AskLimits = 0x24;
    public const uint Foreground = 0x3;
    public const uint Destroyed = 0x8001;
    public const uint Hidden = 0x8003;
    public const uint NameChanged = 0x800C;

    public delegate void EventHook(nint hook, uint kind, nint window, int what, int child, uint thread, uint time);

    private delegate bool Each(nint window, nint data);

    [StructLayout(LayoutKind.Sequential)]
    public struct Position
    {
        public nint Window;
        public nint After;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly PixelRect Rect => new(Left, Top, Right - Left, Bottom - Top);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Spot
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Limits
    {
        public Spot Reserved;
        public Spot MostSize;
        public Spot MostPosition;
        public Spot LeastTrack;
        public Spot MostTrack;
    }

    public static List<nint> TopWindows()
    {
        var found = new List<nint>();
        EnumWindows((window, _) =>
        {
            found.Add(window);
            return true;
        }, 0);
        return found;
    }

    public static PixelRect Box(nint window) => GetWindowRect(window, out var edges) ? edges.Rect : default;

    public static PixelSize InnerSize(nint window) => GetClientRect(window, out var edges) ? edges.Rect.Size : default;

    /// <summary>Null if it does not answer in time.</summary>
    public static PixelSize? LeastSize(nint window)
    {
        // Windows carries this message's contents over to the other program and back.
        var limits = new Limits { MostTrack = new Spot { X = 32000, Y = 32000 } };
        return SendMessageTimeout(window, AskLimits, 0, ref limits, 2, 400, out _) != 0 ? new PixelSize(Math.Max(0, limits.LeastTrack.X), Math.Max(0, limits.LeastTrack.Y)) : null;
    }

    /// <summary>Shows only a part of the window, or all of it.</summary>
    public static void Cut(nint window, PixelRect? part)
    {
        // The window owns the region once it has it.
        var region = part is { } seen ? CreateRectRgn(seen.X, seen.Y, seen.Right, seen.Bottom) : 0;
        if (SetWindowRgn(window, region, true) == 0 && region != 0)
        {
            DeleteObject(region);
        }
    }

    public static uint OwnerProcess(nint window)
    {
        _ = GetWindowThreadProcessId(window, out var process);
        return process;
    }

    // Reads the title Windows keeps, without asking the other program.
    public static string Title(nint window)
    {
        var text = new StringBuilder(256);
        return InternalGetWindowText(window, text, text.Capacity) > 0 ? text.ToString() : string.Empty;
    }

    public static string ClassOf(nint window)
    {
        var text = new StringBuilder(128);
        return GetClassName(window, text, text.Capacity) > 0 ? text.ToString() : string.Empty;
    }

    [SupportedOSPlatform("windows")]
    private static void Taskbar(Action<ITaskbarList> act)
    {
        try
        {
            var list = (ITaskbarList)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11d0-958A-006097C9A090"))!)!;
            list.HrInit();
            act(list);
            Marshal.ReleaseComObject(list);
        }
        catch (COMException)
        {
            // Then it keeps its button.
        }
    }

    public static void LeaveTaskbar(nint window)
    {
        if (OperatingSystem.IsWindows())
        {
            Taskbar(list => list.DeleteTab(window));
        }
    }

    public static void JoinTaskbar(nint window)
    {
        if (OperatingSystem.IsWindows())
        {
            Taskbar(list => list.AddTab(window));
        }
    }

    [ComImport]
    [Guid("56FDF342-FD6D-11d0-958A-006097C9A090")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList
    {
        void HrInit();

        void AddTab(nint window);

        void DeleteTab(nint window);
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern nint SendMessageTimeout(nint window, uint message, nint wParam, ref Limits limits, uint flags, uint wait, out nint answer);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(nint window, nint region, bool redraw);

    [DllImport("gdi32.dll")]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint item);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(Each each, nint data);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Edges edges);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint window, out Edges edges);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int InternalGetWindowText(nint window, StringBuilder text, int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder text, int size);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(nint window);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    public static extern nint GetWindow(nint window, uint which);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static extern nint GetWindowLongPtr(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    public static extern nint SetWindowLongPtr(nint window, int index, nint value);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    public static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll", EntryPoint = "SetPropW", CharSet = CharSet.Unicode)]
    public static extern bool SetProp(nint window, string name, nint value);

    [DllImport("user32.dll", EntryPoint = "GetPropW", CharSet = CharSet.Unicode)]
    public static extern nint GetProp(nint window, string name);

    [DllImport("user32.dll", EntryPoint = "RemovePropW", CharSet = CharSet.Unicode)]
    public static extern nint RemoveProp(nint window, string name);

    [DllImport("user32.dll")]
    public static extern nint SetWinEventHook(uint first, uint last, nint module, EventHook heard, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    public static extern bool UnhookWinEvent(nint hook);
}
