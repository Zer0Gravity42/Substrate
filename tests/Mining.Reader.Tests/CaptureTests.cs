using System.Drawing;
using System.Drawing.Imaging;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Capture;
using Mining.Reader.Frames;

namespace Mining.Reader.Tests;

[Collection("Desktop windows")] // shares the screen with the on-screen test windows of WgcFrameSourceTests: never in parallel
public sealed class CaptureTests : IDisposable
{
    private const string NoSuchProcess = "NoSuchProcessXyz";

    private readonly string _dir;

    public CaptureTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"MiningOverlayCaptureTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private string SavePng(string name, int width, int height, Color fill)
    {
        var path = Path.Combine(_dir, name);
        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
            g.Clear(fill);
        bmp.Save(path, ImageFormat.Png);
        return path;
    }

    // ---- ReplayFrameSource ----

    [Fact]
    public void Replay_HoldsEachScreenshotForTwoCaptures_ByDefault()
    {
        // Two agreeing reads are needed before a value shows, so each screenshot is read twice.
        var a = SavePng("a.png", 16, 16, Color.Red);
        var b = SavePng("b.png", 20, 20, Color.Blue);
        var source = new ReplayFrameSource([a, b]);

        var widths = Enumerable.Range(0, 5).Select(_ => source.Capture()!.Width).ToList();

        Assert.Equal(2, ReplayFrameSource.DefaultHold);
        Assert.Equal([16, 16, 20, 20, 16], widths);
    }

    [Fact]
    public void Replay_HeldCaptures_ReturnTheSameFrame()
    {
        var a = SavePng("a.png", 16, 16, Color.Red);
        var b = SavePng("b.png", 20, 20, Color.Blue);
        var source = new ReplayFrameSource([a, b]);

        Assert.Same(source.Capture(), source.Capture());
    }

    [Fact]
    public void Replay_Pass_CountsCompletedCycles_OfTheLastCapturedFrame()
    {
        var a = SavePng("a.png", 16, 16, Color.Red);
        var b = SavePng("b.png", 20, 20, Color.Blue);
        var source = new ReplayFrameSource([a, b]);

        var passes = Enumerable.Range(0, 6).Select(_ => { source.Capture(); return source.LastPass; }).ToList();

        Assert.Equal([0, 0, 0, 0, 1, 1], passes);
    }

    [Fact]
    public void Replay_HoldBelowOne_IsRejected()
    {
        var a = SavePng("a.png", 16, 16, Color.Red);
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReplayFrameSource([a], hold: 0));
    }

    [Fact]
    public void Replay_ReturnsTheLoadedPngsSize_AndCycles()
    {
        var a = SavePng("a.png", 64, 36, Color.Red);
        var b = SavePng("b.png", 32, 20, Color.Blue);
        var source = new ReplayFrameSource([a, b], hold: 1);

        var first = source.Capture();
        var second = source.Capture();
        var third = source.Capture();

        Assert.NotNull(first);
        Assert.Equal((64, 36), (first.Width, first.Height));
        Assert.Equal(64 * 36 * 4, first.Bgra.Length);
        Assert.Equal((32, 20), (second!.Width, second.Height));
        Assert.Equal((64, 36), (third!.Width, third.Height));
        // BGRA: pure red is B=0, G=0, R=255, A=255.
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, first.Bgra[..4]);
    }

    [Fact]
    public void Replay_MissingFile_ReturnsNull_AndKeepsCycling()
    {
        var a = SavePng("a.png", 16, 16, Color.White);
        var source = new ReplayFrameSource([Path.Combine(_dir, "missing.png"), a], hold: 1);

        Assert.Null(source.Capture());
        Assert.NotNull(source.Capture());
        Assert.Null(source.Capture());
    }

    [Fact]
    public void Replay_DecodesOnCapture_SoNothingButTheCurrentFrameIsKept()
    {
        // A file changed between cycles is read again: frames are not all cached.
        var a = SavePng("a.png", 16, 16, Color.Red);
        var b = SavePng("b.png", 20, 20, Color.Blue);
        var source = new ReplayFrameSource([a, b], hold: 1);

        Assert.Equal(16, source.Capture()!.Width);
        Assert.Equal(20, source.Capture()!.Width);
        SavePng("a.png", 24, 12, Color.Green);
        Assert.Equal(24, source.Capture()!.Width);
    }

    [Fact]
    public void Replay_OneFile_IsDecodedOnceAndReused()
    {
        var a = SavePng("a.png", 16, 16, Color.Red);
        var source = new ReplayFrameSource([a]);
        Assert.Same(source.Capture(), source.Capture());
    }

    [Fact]
    public void Replay_EmptyList_IsRejected()
    {
        Assert.Throws<ArgumentException>(() => new ReplayFrameSource([]));
    }

    // ---- GdiFrameSource ----

    [Fact]
    public void Gdi_NoSuchProcess_CaptureIsNull_AndGameWindowIsNull()
    {
        var source = new GdiFrameSource(NoSuchProcess);

        var frame = source.Capture();

        Assert.Null(frame);
        Assert.Null(source.GameWindow);
    }

    [Fact]
    public void Gdi_FinderReturnsNoWindow_CaptureIsNull_AndGameWindowIsNull()
    {
        var source = new GdiFrameSource(() => 0);

        Assert.Null(source.Capture());
        Assert.Null(source.GameWindow);
    }

    // Quadrant colours of the live test window (R, G, B): distinct in every channel.
    private static readonly Color TopLeft = Color.FromArgb(200, 30, 40);
    private static readonly Color TopRight = Color.FromArgb(20, 180, 60);
    private static readonly Color BottomLeft = Color.FromArgb(30, 60, 220);
    private static readonly Color BottomRight = Color.FromArgb(240, 220, 10);

    [InteractiveDesktopFact]
    public void Gdi_LiveWindow_IsCapturedAtItsPhysicalClientSize_TopDown_Bgra_Opaque()
    {
        using var window = PatternWindow.Show(TopLeft, TopRight, BottomLeft, BottomRight);
        var expected = PhysicalClientSize(window.Handle);
        var source = new GdiFrameSource(() => window.Handle);

        // DWM may show the first paint a frame or two late: capture until the pattern is on screen.
        Frame? frame = null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(5))
        {
            frame = source.Capture();
            if (frame is not null && Near(Sample(frame, 0.25, 0.25), TopLeft))
                break;
            Thread.Sleep(50);
        }

        Assert.NotNull(frame);
        Assert.Equal(expected, (frame.Width, frame.Height));
        Assert.Equal(frame.Width * frame.Height * 4, frame.Bgra.Length);
        var info = Assert.IsType<GameWindowInfo>(source.GameWindow);
        Assert.Equal(expected, (info.ScreenRect.Width, info.ScreenRect.Height));
        Assert.True(info.DpiScale >= 1.0);
        Assert.False(string.IsNullOrEmpty(info.MonitorDeviceName));

        // Quadrant centres: the top row band holds the top colours, so rows run top-down, and the
        // byte order is B, G, R, A.
        AssertPixel(frame, 0.25, 0.25, TopLeft);
        AssertPixel(frame, 0.75, 0.25, TopRight);
        AssertPixel(frame, 0.25, 0.75, BottomLeft);
        AssertPixel(frame, 0.75, 0.75, BottomRight);
        // Near the corners too, a few pixels in.
        AssertPixelAt(frame, 3, 3, TopLeft);
        AssertPixelAt(frame, frame.Width - 4, frame.Height - 4, BottomRight);

        for (var i = 3; i < frame.Bgra.Length; i += 4)
        {
            if (frame.Bgra[i] != 255)
                Assert.Fail($"alpha {frame.Bgra[i]} at byte {i}; every pixel must be opaque");
        }
    }

    private static (int Width, int Height) PhysicalClientSize(nint hwnd)
    {
        using var dpi = PerMonitorDpiScope.Enter();
        Assert.True(NativeMethods.GetClientRect(hwnd, out var r));
        return (r.Right - r.Left, r.Bottom - r.Top);
    }

    private static byte[] Sample(Frame f, double fx, double fy) =>
        SampleAt(f, (int)(f.Width * fx), (int)(f.Height * fy));

    private static byte[] SampleAt(Frame f, int x, int y) => f.Bgra[((y * f.Width + x) * 4)..((y * f.Width + x) * 4 + 4)];

    // A small tolerance for colour management on the desktop surface; the quadrants are solid.
    private static bool Near(byte[] bgra, Color c) =>
        Math.Abs(bgra[0] - c.B) <= 3 && Math.Abs(bgra[1] - c.G) <= 3 && Math.Abs(bgra[2] - c.R) <= 3 && bgra[3] == 255;

    private static void AssertPixel(Frame f, double fx, double fy, Color c) =>
        AssertPixelAt(f, (int)(f.Width * fx), (int)(f.Height * fy), c);

    private static void AssertPixelAt(Frame f, int x, int y, Color c)
    {
        var px = SampleAt(f, x, y);
        Assert.True(Near(px, c),
            $"pixel ({x},{y}) is BGRA {px[0]},{px[1]},{px[2]},{px[3]}; expected {c.B},{c.G},{c.R},255");
    }

    /// <summary>A borderless, topmost, non-activating window painted in four solid quadrants, run on its own STA thread.</summary>
    private sealed class PatternWindow : IDisposable
    {
        private readonly Form _form;
        private readonly Thread _thread;

        private PatternWindow(Form form, Thread thread, nint handle)
        {
            _form = form;
            _thread = thread;
            Handle = handle;
        }

        public nint Handle { get; }

        public static PatternWindow Show(Color tl, Color tr, Color bl, Color br)
        {
            using var shown = new ManualResetEventSlim(false);
            Form? form = null;
            nint handle = 0;
            Exception? failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    form = new QuadrantForm(tl, tr, bl, br);
                    form.Shown += (_, _) =>
                    {
                        handle = form.Handle;
                        form.Refresh();
                        shown.Set();
                    };
                    Application.Run(form);
                }
                catch (Exception ex)
                {
                    failure = ex;
                    shown.Set();
                }
            }) { IsBackground = true, Name = "PatternWindow" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            Assert.True(shown.Wait(TimeSpan.FromSeconds(10)), "the test window was not shown within 10 s");
            if (failure is not null)
                throw new InvalidOperationException("the test window could not be created", failure);
            return new PatternWindow(form!, thread, handle);
        }

        public void Dispose()
        {
            try
            {
                _form.BeginInvoke(_form.Close);
            }
            catch (InvalidOperationException)
            {
                // Already closed.
            }
            _thread.Join(TimeSpan.FromSeconds(5));
        }
    }

    private sealed class QuadrantForm : Form
    {
        private readonly Color[] _colours;

        public QuadrantForm(Color tl, Color tr, Color bl, Color br)
        {
            _colours = [tl, tr, bl, br];
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(60, 60);
            ClientSize = new Size(320, 240);
            BackColor = tl;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override bool ShowWithoutActivation => true;

        protected override void OnPaint(PaintEventArgs e)
        {
            var w = ClientSize.Width;
            var h = ClientSize.Height;
            var halfW = w / 2;
            var halfH = h / 2;
            Rectangle[] quadrants = [new(0, 0, halfW, halfH), new(halfW, 0, w - halfW, halfH), new(0, halfH, halfW, h - halfH), new(halfW, halfH, w - halfW, h - halfH)];
            for (var i = 0; i < 4; i++)
            {
                using var brush = new SolidBrush(_colours[i]);
                e.Graphics.FillRectangle(brush, quadrants[i]);
            }
        }
    }

    [Fact]
    public void Gdi_DefaultProcessName_IsStarCitizen()
    {
        Assert.Equal("StarCitizen", new GdiFrameSource().ProcessName);
    }

    [Theory]
    // Primary monitor, window at the origin.
    [InlineData(0, 0, 1920, 1080)]
    [InlineData(0, 0, 2560, 1440)]
    [InlineData(0, 0, 3840, 2160)]
    [InlineData(0, 0, 5120, 1440)]
    // Second monitor to the left of / above the primary: negative screen coordinates.
    [InlineData(-1920, 0, 1920, 1080)]
    [InlineData(-2560, -360, 2560, 1440)]
    [InlineData(-3840, 0, 3840, 2160)]
    [InlineData(-5120, -1440, 5120, 1440)]
    // Second monitor to the right of a 4K primary, windowed with an offset.
    [InlineData(3848, 31, 1920, 1080)]
    public void ClientRectToScreen_OffsetsTheClientRectByTheClientOrigin(int originX, int originY, int width, int height)
    {
        var screen = GdiFrameSource.ClientRectToScreen(new PixelRect(0, 0, width, height), originX, originY);

        Assert.Equal(new PixelRect(originX, originY, width, height), screen);
    }

    [Fact]
    public void ClientRectToScreen_KeepsANonZeroClientOffset()
    {
        var screen = GdiFrameSource.ClientRectToScreen(new PixelRect(5, 7, 100, 50), -1920, -200);

        Assert.Equal(new PixelRect(-1915, -193, 100, 50), screen);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-1, 1080, false)]
    [InlineData(1920, 0, false)]
    [InlineData(1920, 1080, true)]
    [InlineData(1, 1, true)]
    [InlineData(10_000, 10_000, false)] // over the 64 Mpx budget
    public void IsCapturableSize_RejectsEmptyAndOversized(int width, int height, bool expected)
    {
        Assert.Equal(expected, GdiFrameSource.IsCapturableSize(width, height));
    }

    [Fact]
    public void IsAllBlack_IgnoresAlpha_AndSeesAnyColouredPixel()
    {
        var black = new byte[16 * 16 * 4];
        for (var i = 3; i < black.Length; i += 4)
            black[i] = 255;
        Assert.True(GdiFrameSource.IsAllBlack(black));

        black[16 * 4 * 8 + 5] = 1; // one green value in the middle
        Assert.False(GdiFrameSource.IsAllBlack(black));
    }

    [Theory]
    [InlineData(96u, 1.0)]
    [InlineData(144u, 1.5)]
    [InlineData(192u, 2.0)]
    [InlineData(0u, 1.0)] // unknown DPI is treated as 100 %
    public void DpiToScale_Is_Dpi_Over_96(uint dpi, double expected)
    {
        Assert.Equal(expected, GdiFrameSource.DpiToScale(dpi));
    }

    // ---- Win32ForegroundProbe ----

    [Fact]
    public void Foreground_NoSuchProcess_IsFalse()
    {
        Assert.False(new Win32ForegroundProbe(NoSuchProcess).GameIsForeground);
        Assert.False(new Win32ForegroundProbe(NoSuchProcess).GameIsRunning);
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        Assert.True(new Win32ForegroundProbe(self.ProcessName).GameIsRunning);
    }

    [Fact]
    public void Foreground_DefaultProcessName_IsStarCitizen()
    {
        Assert.Equal("StarCitizen", new Win32ForegroundProbe().ProcessName);
    }

    // ---- ReadScheduler (single flight) ----

    [Fact]
    public async Task SingleFlight_WhileARunIsInProgress_FurtherRequestsAreSkipped_NotQueued()
    {
        var scheduler = new ReadScheduler<string>();
        using var release = new ManualResetEventSlim(false);
        var calls = 0;
        string SlowRead()
        {
            Interlocked.Increment(ref calls);
            release.Wait(TimeSpan.FromSeconds(10));
            return "first";
        }

        var running = scheduler.RunSingleFlight(SlowRead);
        var skipped1 = scheduler.RunSingleFlight(SlowRead);
        var skipped2 = scheduler.RunSingleFlight(SlowRead);

        // Skipped requests complete at once with the last result (none yet).
        Assert.True(skipped1.IsCompletedSuccessfully);
        Assert.Null(await skipped1);
        Assert.Null(await skipped2);
        Assert.True(scheduler.IsRunning);

        release.Set();
        Assert.Equal("first", await running);
        Assert.False(scheduler.IsRunning);
        Assert.Equal(1, Volatile.Read(ref calls));
        Assert.Equal("first", scheduler.Last);
    }

    [Fact]
    public async Task SingleFlight_SkippedRequest_ReturnsTheLastResult()
    {
        var scheduler = new ReadScheduler<string>();
        Assert.Equal("one", await scheduler.RunSingleFlight(() => "one"));

        using var release = new ManualResetEventSlim(false);
        var running = scheduler.RunSingleFlight(() =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return "two";
        });

        Assert.Equal("one", await scheduler.RunSingleFlight(() => "never"));

        release.Set();
        Assert.Equal("two", await running);
        Assert.Equal("three", await scheduler.RunSingleFlight(() => "three"));
    }

    [Fact]
    public async Task SingleFlight_AFailedRun_FaultsItsTask_AndFreesTheScheduler()
    {
        var scheduler = new ReadScheduler<string>();
        Assert.Equal("ok", await scheduler.RunSingleFlight(() => "ok"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => scheduler.RunSingleFlight(() => throw new InvalidOperationException("boom")));

        Assert.False(scheduler.IsRunning);
        Assert.Equal("ok", scheduler.Last);
        Assert.Equal("again", await scheduler.RunSingleFlight(() => "again"));
    }

    // ---- Pixel budget in the scale-aware readers ----

    private sealed class CountingPingReader : IPingReader
    {
        public int Calls { get; private set; }

        public IReadOnlyList<PingReading> Read(Frame f)
        {
            Calls++;
            return [new PingReading(PingReadKind.Number, new PixelRect(0, 0, 1, 1), 3200, "3200")];
        }
    }

    private sealed class CountingPanelReader : IPanelReader
    {
        public int Calls { get; private set; }

        public PanelReading? Read(Frame f)
        {
            Calls++;
            return null;
        }
    }

    [Fact]
    public void ScaleAware_TinyUiHeight_OverThePixelBudget_ReturnsNoReadings_WithoutThrowing()
    {
        var frame = new Frame(100, 100, new byte[100 * 100 * 4]);
        var pings = new CountingPingReader();
        var panel = new CountingPanelReader();

        // uiHeight 1 means a factor of 2160: 216000 x 216000 normalised pixels.
        Assert.Empty(new ScaleAwarePingReader(pings, _ => 1).Read(frame));
        Assert.Null(new ScaleAwarePanelReader(panel, _ => 1).Read(frame));
        Assert.Equal(0, pings.Calls);
        Assert.Equal(0, panel.Calls);
    }

    [Fact]
    public void ScaleAware_WideFrameWithHugeFactor_OverThePixelBudget_ReturnsNoReadings()
    {
        // 40000 x 20 at factor 108 would be 4.32 M x 2160 = 9.3 G pixels (int overflow territory).
        var frame = new Frame(40_000, 20, new byte[40_000 * 20 * 4]);
        var pings = new CountingPingReader();

        Assert.Empty(new ScaleAwarePingReader(pings).Read(frame));
        Assert.Equal(0, pings.Calls);
    }

    [Fact]
    public void ScaleAware_UnderThePixelBudget_StillReads()
    {
        // 7680 x 2160 is 16.6 Mpx at factor 1: well inside the budget.
        var frame = new Frame(7680, 2160, new byte[7680 * 2160 * 4]);
        var pings = new CountingPingReader();

        Assert.Single(new ScaleAwarePingReader(pings).Read(frame));
        Assert.Equal(1, pings.Calls);
    }

    [Theory]
    [InlineData(3840, 2160, 2160, true)]
    [InlineData(100, 100, 1, false)]
    [InlineData(8000, 8000, 2160, true)]    // exactly 64 M
    [InlineData(8001, 8000, 2160, false)]
    public void ScaleAware_FitsPixelBudget(int width, int height, int uiHeight, bool expected)
    {
        Assert.Equal(expected, ScaleAwarePixelBudget.Fits(width, height, uiHeight));
    }
}
