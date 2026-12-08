using System.Runtime.InteropServices;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Frames;
using static Mining.Reader.Capture.NativeMethods;

namespace Mining.Reader.Capture;

/// <summary>
/// Where the game is: its client area in physical screen pixels (may be negative on a monitor left
/// of or above the primary), the device name of the monitor it is on (e.g. \\.\DISPLAY2), and that
/// monitor's scale (1.5 = 150 %).
/// </summary>
public sealed record GameWindowInfo(PixelRect ScreenRect, string MonitorDeviceName, double DpiScale);

/// <summary>
/// Captures the game window's client area with BitBlt from the screen, in physical pixels on any
/// monitor at any size and Windows scaling. The window rectangle is re-read on every
/// <see cref="Capture"/>, so the game may be moved or resized mid-session.
/// Borderless windowed works; exclusive fullscreen may come back black (then Capture returns null).
/// </summary>
public sealed class GdiFrameSource : IGameFrames
{
    private volatile GameWindowInfo? _gameWindow;
    private readonly Func<nint> _findWindow;

    public GdiFrameSource(string processName = "StarCitizen")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(processName);
        ProcessName = processName;
        _findWindow = () => GameProcess.MainWindow(GameProcess.Ids(ProcessName));
    }

    /// <summary>
    /// Test seam: captures the window <paramref name="findWindow"/> returns (0 for none) instead of
    /// looking a process up by name. Called on the capture thread inside the per-monitor DPI scope.
    /// </summary>
    internal GdiFrameSource(Func<nint> findWindow)
    {
        ArgumentNullException.ThrowIfNull(findWindow);
        ProcessName = "";
        _findWindow = findWindow;
    }

    public string ProcessName { get; }

    /// <summary>
    /// The game window found by the last <see cref="Capture"/>: null when the window is absent,
    /// minimised or zero-sized. Still set when the copy came back all black (the window is there,
    /// only its pixels are unreadable), so the overlay can be placed over it.
    /// </summary>
    public GameWindowInfo? GameWindow => _gameWindow;

    /// <summary>
    /// The game's client area as a 32-bit BGRA top-down frame (alpha 255), or null when the window is
    /// absent, minimised, zero-sized, oversized, or the copy is all black. Never throws.
    /// </summary>
    public Frame? Capture()
    {
        try
        {
            using var dpi = PerMonitorDpiScope.Enter();

            var hwnd = _findWindow();
            if (hwnd == 0 || IsIconic(hwnd) || LocateClient(hwnd) is not { } rect || !IsCapturableSize(rect.Width, rect.Height))
            {
                _gameWindow = null;
                return null;
            }

            _gameWindow = new GameWindowInfo(rect, MonitorName(hwnd), MonitorScale(hwnd));
            return CopyScreen(rect);
        }
        catch (Exception)
        {
            _gameWindow = null;
            return null;
        }
    }

    /// <summary>
    /// A piece of the game's client area (client pixels), copied from the screen where the game was at the last
    /// <see cref="Capture"/>: for following the scan panel every frame (a few hundred pixels, not the whole screen).
    /// Null when the game was not found then, the piece does not lie wholly inside the client area, or the copy fails.
    /// Never throws.
    /// </summary>
    public Frame? CaptureRegion(PixelRect clientRegion)
    {
        try
        {
            if (_gameWindow is not { } game) return null;
            var client = game.ScreenRect;
            if (clientRegion.Width < 8 || clientRegion.Height < 8 || clientRegion.X < 0 || clientRegion.Y < 0
                || clientRegion.X + clientRegion.Width > client.Width || clientRegion.Y + clientRegion.Height > client.Height)
                return null;
            using var dpi = PerMonitorDpiScope.Enter();
            return CopyScreen(new PixelRect(client.X + clientRegion.X, client.Y + clientRegion.Y, clientRegion.Width, clientRegion.Height));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Maps a client rectangle (client coordinates, normally at 0,0) to screen pixels given where
    /// the client origin is on the screen. Pure, so it is tested without a window.
    /// </summary>
    public static PixelRect ClientRectToScreen(PixelRect client, int clientOriginX, int clientOriginY) =>
        new(clientOriginX + client.X, clientOriginY + client.Y, client.Width, client.Height);

    /// <summary>Positive on both sides and within <see cref="ScaleAwarePixelBudget.MaxPixels"/>.</summary>
    public static bool IsCapturableSize(int width, int height) =>
        width > 0 && height > 0 && (long)width * height <= ScaleAwarePixelBudget.MaxPixels;

    /// <summary>True when every pixel's blue, green and red are 0 (alpha is ignored).</summary>
    public static bool IsAllBlack(byte[] bgra)
    {
        ArgumentNullException.ThrowIfNull(bgra);
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            if ((bgra[i] | bgra[i + 1] | bgra[i + 2]) != 0)
                return false;
        }
        return true;
    }

    /// <summary>Effective DPI to a scale factor (144 -> 1.5); an unknown DPI of 0 is 1.0.</summary>
    public static double DpiToScale(uint dpi) => dpi == 0 ? 1.0 : dpi / 96.0;

    /// <summary>The client area in screen pixels (physical, as the thread is per-monitor aware), or null.</summary>
    internal static PixelRect? LocateClient(nint hwnd)
    {
        if (!GetClientRect(hwnd, out var c))
            return null;
        var origin = new POINT();
        if (!ClientToScreen(hwnd, ref origin))
            return null;
        return ClientRectToScreen(new PixelRect(c.Left, c.Top, c.Right - c.Left, c.Bottom - c.Top), origin.X, origin.Y);
    }

    internal static string MonitorName(nint hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFOEX { cbSize = (uint)Marshal.SizeOf<MONITORINFOEX>(), szDevice = "" };
        return monitor != 0 && GetMonitorInfo(monitor, ref info) ? info.szDevice ?? "" : "";
    }

    internal static double MonitorScale(nint hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == 0) return 1.0;
        try
        {
            return GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 ? DpiToScale(dpiX) : 1.0;
        }
        catch (Exception)
        {
            return 1.0;
        }
    }

    /// <summary>BitBlt of a screen rectangle into a top-down 32-bit DIB; null if the copy fails or is all black.</summary>
    private static Frame? CopyScreen(PixelRect rect)
    {
        var width = rect.Width;
        var height = rect.Height;

        nint screenDc = 0, memDc = 0, bitmap = 0, old = 0;
        try
        {
            screenDc = GetDC(0);
            if (screenDc == 0) return null;
            memDc = CreateCompatibleDC(screenDc);
            if (memDc == 0) return null;

            var header = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height, // negative: top-down rows
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BI_RGB,
            };
            bitmap = CreateDIBSection(screenDc, ref header, DIB_RGB_COLORS, out var bits, 0, 0);
            if (bitmap == 0 || bits == 0) return null;
            old = SelectObject(memDc, bitmap);

            if (!BitBlt(memDc, 0, 0, width, height, screenDc, rect.X, rect.Y, SRCCOPY))
                return null;
            GdiFlush();

            var bgra = new byte[width * height * 4];
            Marshal.Copy(bits, bgra, 0, bgra.Length);

            // One pass: GDI leaves alpha undefined (usually 0) and frames from PNGs are opaque, so set
            // it to 255, and note whether any pixel has colour (an all-black copy is unreadable).
            var colour = 0;
            for (var i = 0; i < bgra.Length; i += 4)
            {
                colour |= bgra[i] | bgra[i + 1] | bgra[i + 2];
                bgra[i + 3] = 255;
            }
            return colour == 0 ? null : new Frame(width, height, bgra);
        }
        finally
        {
            if (old != 0) SelectObject(memDc, old);
            if (bitmap != 0) DeleteObject(bitmap);
            if (memDc != 0) DeleteDC(memDc);
            if (screenDc != 0) ReleaseDC(0, screenDc);
        }
    }
}
