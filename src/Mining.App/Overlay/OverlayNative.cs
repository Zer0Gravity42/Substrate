using System.Runtime.InteropServices;
using Mining.Core.Reading;

namespace Mining.App.Overlay;

/// <summary>Win32 calls the overlay window needs: click-through styles, capture exclusion, placement in physical pixels.</summary>
internal static class OverlayNative
{
    public const int GWL_EXSTYLE = -20;
    public const long WS_EX_TRANSPARENT = 0x00000020;
    public const long WS_EX_TOOLWINDOW = 0x00000080;
    public const long WS_EX_LAYERED = 0x00080000;
    public const long WS_EX_NOACTIVATE = 0x08000000;

    /// <summary>WDA_EXCLUDEFROMCAPTURE (Windows 10 2004+): screen captures, ours included, never see the window.</summary>
    public const uint WDA_EXCLUDEFROMCAPTURE = 0x11;

    /// <summary>WDA_NONE: the window is shown in captures like any other.</summary>
    public const uint WDA_NONE = 0;

    public static readonly nint HWND_TOPMOST = -1;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_NOOWNERZORDER = 0x0200;
    public const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtr64(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr64(nint hwnd, int index, nint value);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(nint hwnd, int index, int value);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    public struct CursorPoint
    {
        public int X;
        public int Y;
    }

    /// <summary>The cursor's position on the screen, whatever messages have or have not arrived.</summary>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out CursorPoint point);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(nint hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromRect(ref RECT rect, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MONITORINFOEX info);

    /// <summary>Adds <paramref name="flags"/> to the window's extended style.</summary>
    public static void AddExStyle(nint hwnd, long flags)
    {
        if (IntPtr.Size == 8)
            SetWindowLongPtr64(hwnd, GWL_EXSTYLE, (nint)((long)GetWindowLongPtr64(hwnd, GWL_EXSTYLE) | flags));
        else
            SetWindowLong32(hwnd, GWL_EXSTYLE, (int)((uint)GetWindowLong32(hwnd, GWL_EXSTYLE) | (uint)flags));
    }

    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindow(nint hwnd);

    /// <summary>Removes <paramref name="flags"/> from the window's extended style.</summary>
    public static void RemoveExStyle(nint hwnd, long flags)
    {
        if (IntPtr.Size == 8)
            SetWindowLongPtr64(hwnd, GWL_EXSTYLE, (nint)((long)GetWindowLongPtr64(hwnd, GWL_EXSTYLE) & ~flags));
        else
            SetWindowLong32(hwnd, GWL_EXSTYLE, (int)((uint)GetWindowLong32(hwnd, GWL_EXSTYLE) & ~(uint)flags));
    }

    /// <summary>The whole monitor (physical pixels) nearest to a screen rectangle, and its device name; null if unknown.</summary>
    public static (PixelRect Bounds, string Device)? MonitorFor(PixelRect screenRect)
    {
        var r = new RECT { Left = screenRect.X, Top = screenRect.Y, Right = screenRect.X + screenRect.Width, Bottom = screenRect.Y + screenRect.Height };
        var monitor = MonitorFromRect(ref r, MONITOR_DEFAULTTONEAREST);
        if (monitor == 0)
            return null;
        var info = new MONITORINFOEX { cbSize = (uint)Marshal.SizeOf<MONITORINFOEX>(), szDevice = "" };
        if (!GetMonitorInfo(monitor, ref info))
            return null;
        var m = info.rcMonitor;
        return (new PixelRect(m.Left, m.Top, m.Right - m.Left, m.Bottom - m.Top), info.szDevice ?? "");
    }
}
