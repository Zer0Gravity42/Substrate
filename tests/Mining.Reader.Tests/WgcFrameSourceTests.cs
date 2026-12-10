using System.Runtime.InteropServices;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Capture;

namespace Mining.Reader.Tests;

[Collection("Desktop windows")] // the test windows are on screen: never in parallel with the GDI screen tests
public sealed class WgcFrameSourceTests
{
    [Fact]
    public void Client_rectangle_is_cut_out_of_the_window_frame()
    {
        // A window frame at (100, 50) with a 31-pixel title bar and 8-pixel borders around the client.
        var frame = new PixelRect(100, 50, 800, 600);
        var client = new PixelRect(108, 81, 784, 561);

        Assert.Equal(new PixelRect(8, 31, 784, 561), WgcFrameSource.ClientInFrame(client, frame));
    }

    [Theory]
    [InlineData(0, 0, 8, 8, 100, 100, true)]
    [InlineData(92, 92, 8, 8, 100, 100, true)]
    [InlineData(93, 0, 8, 8, 100, 100, false)]
    [InlineData(0, 0, 7, 8, 100, 100, false)]
    [InlineData(-1, 0, 8, 8, 100, 100, false)]
    public void Client_region_must_be_at_least_eight_pixels_and_inside_the_client(
        int x, int y, int w, int h, int clientW, int clientH, bool expected)
    {
        Assert.Equal(expected, WgcFrameSource.ClientRegionFits(new PixelRect(x, y, w, h), clientW, clientH));
    }

    [Fact]
    public void Cropping_a_client_frame_keeps_the_right_pixels()
    {
        // 4 by 3 frame; the blue byte of each pixel is its index (0..11).
        var bytes = new byte[4 * 3 * 4];
        for (var i = 0; i < 12; i++) bytes[i * 4] = (byte)i;
        var frame = new Frame(4, 3, bytes);

        var piece = WgcFrameSource.CropClient(frame, new PixelRect(1, 1, 2, 2));

        Assert.Equal(2, piece.Width);
        Assert.Equal(2, piece.Height);
        Assert.Equal(new byte[] { 5, 6, 9, 10 }, Enumerable.Range(0, 4).Select(p => piece.Bgra[p * 4]).ToArray());
    }

    [InteractiveDesktopFact]
    public void Game_window_capture_never_contains_an_overlay_drawn_on_top_of_it()
    {
        // Process-wide DPI awareness, so the window's client area and the capture are both physical pixels.
        var previous = TestWindows.SetPerMonitorAware();
        try
        {
            using var windows = new TestWindows();
            var game = windows.CreateGame(red: true);
            var overlay = windows.CreateOverlay(game, green: true);

            // The overlay is drawn over the game, and it is really there (the window is captured on its own).
            using var overlaySource = new WgcFrameSource(() => overlay);
            var overlayFrame = WaitForFrame(overlaySource, overlay);
            Assert.NotNull(overlayFrame);
            Assert.True(Share(overlayFrame!, IsGreen) > 0.95, "control: the overlay window did not capture as green");

            using var gameSource = new WgcFrameSource(() => game);
            var gameFrame = WaitForFrame(gameSource, game);
            Assert.NotNull(gameFrame);
            Assert.Equal(TestWindows.ClientSize(game), (gameFrame!.Width, gameFrame.Height));
            Assert.Equal(0, Count(gameFrame, IsGreen));
            Assert.True(Share(gameFrame, IsRed) > 0.95, "the game window did not capture as its own red");
        }
        finally
        {
            TestWindows.RestoreDpiAwareness(previous);
        }
    }

    private static Frame? WaitForFrame(WgcFrameSource source, nint window)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < until)
        {
            TestWindows.Repaint(window); // a real game redraws all the time; WGC only sends frames for new content
            TestWindows.Pump(50);
            if (source.Capture() is { } frame) return frame;
        }
        return null;
    }

    private static bool IsRed(byte b, byte g, byte r) => r > 200 && g < 60 && b < 60;

    private static bool IsGreen(byte b, byte g, byte r) => g > 200 && r < 60 && b < 60;

    private static int Count(Frame frame, Func<byte, byte, byte, bool> pixel)
    {
        var n = 0;
        for (var i = 0; i + 3 < frame.Bgra.Length; i += 4)
        {
            if (pixel(frame.Bgra[i], frame.Bgra[i + 1], frame.Bgra[i + 2])) n++;
        }
        return n;
    }

    private static double Share(Frame frame, Func<byte, byte, byte, bool> pixel) =>
        (double)Count(frame, pixel) / (frame.Width * frame.Height);

    /// <summary>
    /// Two plain Win32 windows for the test: a "game" with a solid client and an overlay on top of it. Windows that are
    /// off the desktop are not composed, so Windows.Graphics.Capture gets only black frames from them. They are shown
    /// briefly (no activation, destroyed at the end of the test).
    /// </summary>
    private sealed class TestWindows : IDisposable
    {
        private const int TestX = 100;
        private const int TestY = 100;
        private const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
        private const uint WS_POPUP = 0x80000000;
        private const uint WS_VISIBLE = 0x10000000;
        private const uint WS_EX_TOPMOST = 0x00000008;
        private const uint WS_EX_TOOLWINDOW = 0x00000080;
        private const uint WS_EX_NOACTIVATE = 0x08000000;
        private const uint PM_REMOVE = 0x0001;
        private static readonly nint PerMonitorAwareV2 = -4;

        private readonly List<nint> _windows = [];
        private readonly List<nint> _brushes = [];
        private readonly List<string> _classes = [];
        private readonly WndProc _proc = DefWindowProc;

        public nint CreateGame(bool red)
        {
            var brush = Brush(red ? 0x000000FFu : 0x0000FF00u); // COLORREF is 0x00BBGGRR
            var className = RegisterClass(brush);
            var hwnd = CreateWindowEx(WS_EX_NOACTIVATE, className, "Substrate test game", WS_OVERLAPPEDWINDOW | WS_VISIBLE,
                TestX, TestY, 400, 300, 0, 0, 0, 0);
            Assert.NotEqual(0, hwnd);
            _windows.Add(hwnd);
            Pump(200);
            return hwnd;
        }

        public nint CreateOverlay(nint game, bool green)
        {
            var brush = Brush(green ? 0x0000FF00u : 0x000000FFu);
            var className = RegisterClass(brush);
            GetClientRect(game, out var client);
            var origin = new POINT();
            ClientToScreen(game, ref origin);
            var hwnd = CreateWindowEx(WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, className, "Substrate test overlay",
                WS_POPUP | WS_VISIBLE, origin.X + 100, origin.Y + 100, 100, 100, 0, 0, 0, 0);
            Assert.NotEqual(0, hwnd);
            _windows.Add(hwnd);
            Pump(200);
            return hwnd;
        }

        public static (int, int) ClientSize(nint hwnd)
        {
            GetClientRect(hwnd, out var rect);
            return (rect.Right - rect.Left, rect.Bottom - rect.Top);
        }

        public static nint SetPerMonitorAware() => SetThreadDpiAwarenessContext(PerMonitorAwareV2);

        public static void RestoreDpiAwareness(nint previous) => SetThreadDpiAwarenessContext(previous);

        public static void Repaint(nint hwnd) => InvalidateRect(hwnd, 0, true);

        public static void Pump(int milliseconds)
        {
            var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
            do
            {
                while (PeekMessage(out var msg, 0, 0, 0, PM_REMOVE))
                {
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }
                Thread.Sleep(10);
            }
            while (DateTime.UtcNow < until);
        }

        public void Dispose()
        {
            foreach (var hwnd in _windows) DestroyWindow(hwnd);
            _windows.Clear();
            foreach (var name in _classes) UnregisterClass(name, 0);
            _classes.Clear();
            foreach (var brush in _brushes) DeleteObject(brush);
            _brushes.Clear();
        }

        private nint Brush(uint colorref)
        {
            var brush = CreateSolidBrush(colorref);
            _brushes.Add(brush);
            return brush;
        }

        private string RegisterClass(nint brush)
        {
            var name = "SubstrateTest-" + Guid.NewGuid().ToString("N");
            var wc = new WNDCLASSW
            {
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
                hbrBackground = brush,
                lpszClassName = name,
            };
            Assert.NotEqual((ushort)0, RegisterClassW(ref wc));
            _classes.Add(name);
            return name;
        }

        private delegate nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern nint DefWindowProc(nint hwnd, uint msg, nint wParam, nint lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ushort RegisterClassW(ref WNDCLASSW wc);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool UnregisterClass(string name, nint instance);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern nint CreateWindowEx(uint exStyle, string className, string windowName, uint style,
            int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(nint hwnd);

        [DllImport("user32.dll")]
        private static extern bool InvalidateRect(nint hwnd, nint rect, bool erase);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(nint hwnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(nint hwnd, ref POINT point);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PeekMessage(out MSG msg, nint hwnd, uint min, uint max, uint remove);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG msg);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern nint DispatchMessage(ref MSG msg);

        [DllImport("user32.dll")]
        private static extern nint SetThreadDpiAwarenessContext(nint context);

        [DllImport("gdi32.dll")]
        private static extern nint CreateSolidBrush(uint colour);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(nint obj);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSW
        {
            public uint style;
            public nint lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public nint hInstance;
            public nint hIcon;
            public nint hCursor;
            public nint hbrBackground;
            public string? lpszMenuName;
            public string lpszClassName;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public nint hwnd;
            public uint message;
            public nint wParam;
            public nint lParam;
            public uint time;
            public POINT pt;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X, Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }
    }
}
