using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Ocr;
using Mining.Reader.Ping;
using Xunit.Abstractions;

namespace Mining.Reader.Tests;

/// <summary>
/// The Windows built-in text recogniser (Windows.Media.Ocr) behind <see cref="ITextReader"/>: a second,
/// ship-independent reader. It must degrade to empty with a warning, never throw, never overlap engine calls,
/// and stop waiting on a hung engine (timeout breaker). Tests marked <see cref="OcrFactAttribute"/> need the real
/// engine and skip without it; the others use a fake recogniser through the internal seam.
/// </summary>
public class OcrTextReaderTests(ITestOutputHelper output)
{
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan CoolDown = TimeSpan.FromSeconds(10);

    private static string Digits(string s) => new(s.Where(char.IsDigit).ToArray());

    // ---- Real engine ----

    [Fact]
    public void Unavailable_language_reports_warning_and_returns_empty()
    {
        using var reader = new OcrTextReader("xx-XX");

        Assert.False(reader.Available);
        Assert.False(string.IsNullOrWhiteSpace(reader.Warning));
        var frame = Render("21,350", 24);
        Assert.Empty(reader.ReadLines(frame, new PixelRect(0, 0, frame.Width, frame.Height), OcrPrep.Tag));
    }

    [OcrFact]
    public void Reads_rendered_digits()
    {
        using var reader = new OcrTextReader();
        var frame = Render("21,350", 24);
        var region = new PixelRect(0, 0, frame.Width, frame.Height);
        var lines = reader.ReadLines(frame, region, OcrPrep.Tag);

        output.WriteLine(string.Join(" | ", lines.Select(l => $"'{l.Text}' {l.Bounds}")));
        var hit = Assert.Single(lines, l => Digits(l.Text) == "21350");
        // Bounds are reported in frame coordinates, inside the region.
        Assert.InRange(hit.Bounds.X, region.X, region.X + region.Width);
        Assert.InRange(hit.Bounds.Y, region.Y, region.Y + region.Height);
        Assert.True(hit.Bounds.X + hit.Bounds.Width <= region.X + region.Width, $"bounds {hit.Bounds} leave the region");
        Assert.True(hit.Bounds.Width > 20 && hit.Bounds.Height > 8, $"bounds {hit.Bounds} too small");
        Assert.Null(reader.Warning);
    }

    [OcrFact]
    public void Reads_rendered_digits_inside_a_larger_frame_in_frame_coordinates()
    {
        using var reader = new OcrTextReader();
        var text = Render("21,350", 24);
        var frame = Embed(text, 300, 200, 120, 90);
        var lines = reader.ReadLines(frame, new PixelRect(110, 80, text.Width + 20, text.Height + 20), OcrPrep.Tag);

        var hit = Assert.Single(lines, l => Digits(l.Text) == "21350");
        Assert.InRange(hit.Bounds.X, 115, 140);
        Assert.InRange(hit.Bounds.Y, 85, 110);
    }

    [OcrFact]
    public void Region_partly_past_the_frame_edge_is_clipped_and_reads_inside_the_frame()
    {
        using var reader = new OcrTextReader();
        var frame = Render("21,350", 24);
        var lines = reader.ReadLines(frame, new PixelRect(4, 2, frame.Width + 60, frame.Height + 40), OcrPrep.Tag);

        output.WriteLine(string.Join(" | ", lines.Select(l => $"'{l.Text}' {l.Bounds}")));
        var hit = Assert.Single(lines, l => Digits(l.Text) == "21350");
        Assert.True(hit.Bounds.X >= 4 && hit.Bounds.Y >= 2, $"bounds {hit.Bounds}");
        Assert.True(hit.Bounds.X + hit.Bounds.Width <= frame.Width && hit.Bounds.Y + hit.Bounds.Height <= frame.Height, $"bounds {hit.Bounds} leave the frame");
    }

    [OcrFact]
    public void Panel_preset_reads_rendered_text()
    {
        using var reader = new OcrTextReader();
        var frame = Render("SCAN RESULTS", 20);
        var lines = reader.ReadLines(frame, new PixelRect(0, 0, frame.Width, frame.Height), OcrPrep.Panel);

        output.WriteLine(string.Join(" | ", lines.Select(l => l.Text)));
        Assert.Contains(lines, l => l.Text.Replace(" ", "").Contains("SCANRESULTS", StringComparison.OrdinalIgnoreCase));
    }

    [OcrFact]
    public void Reads_from_many_threads_at_once()
    {
        using var reader = new OcrTextReader();
        var frame = Render("21,350", 24);
        var region = new PixelRect(0, 0, frame.Width, frame.Height);

        var results = RunConcurrently(8, () => string.Join(" ", reader.ReadLines(frame, region, OcrPrep.Tag).Select(l => Digits(l.Text))));

        Assert.All(results, r => Assert.Equal("21350", r));
        Assert.Null(reader.Warning);
    }

    /// <summary>The Argo capture with one 17,080 tag (fixtures, git-ignored): OCR on the tag's text box.</summary>
    [OcrFact(Screen = "capture-20261203-035919.png")]
    public void Fixture_reads_argo_17080_tag()
    {
        var png = Path.Combine(FixtureFactAttribute.ScreensDirectory()!, "capture-20261203-035919.png");
        var frame = FrameLoader.FromPng(png);
        var tags = PingTagFinder.FindTags(PingTagFinder.Analyse(frame));
        Assert.NotEmpty(tags);

        using var reader = new OcrTextReader();
        var reads = new List<string>();
        var times = new List<double>();
        foreach (var tag in tags)
        {
            var b = tag.Text.Bounds;
            var region = new PixelRect(b.X - 4, b.Y - 4, b.Width + 8, b.Height + 6);
            reader.ReadLines(frame, region, OcrPrep.Tag); // warm-up
            var sw = Stopwatch.StartNew();
            var lines = reader.ReadLines(frame, region, OcrPrep.Tag);
            sw.Stop();
            times.Add(sw.Elapsed.TotalMilliseconds);
            reads.Add(string.Join(" ", lines.Select(l => l.Text)));
        }

        output.WriteLine($"tags {tags.Count}: {string.Join(" | ", reads.Select(r => $"'{r}'"))}; ms per crop {string.Join(", ", times.Select(t => t.ToString("F1")))}");
        Assert.Contains(reads, r => Digits(r) == "17080");
    }

    // ---- Fake recogniser (no engine needed) ----

    [Theory]
    [InlineData(-50, -50, 10, 10)]
    [InlineData(5000, 5000, 40, 20)]
    [InlineData(10, 10, 0, 0)]
    [InlineData(10, 10, -5, 20)]
    public void Region_outside_frame_returns_empty_no_throw(int x, int y, int w, int h)
    {
        var fake = new FakeEngine();
        using var reader = fake.Reader();
        var frame = Dark(100, 60);

        Assert.Empty(reader.ReadLines(frame, new PixelRect(x, y, w, h), OcrPrep.Tag));
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public void Malformed_frame_returns_empty_no_throw()
    {
        var fake = new FakeEngine();
        using var reader = fake.Reader();

        Assert.Empty(reader.ReadLines(new Frame(100, 50, new byte[10]), new PixelRect(0, 0, 100, 50), OcrPrep.Tag));
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public void Region_partly_past_the_frame_edge_maps_lines_back_into_the_frame()
    {
        // Crop is (80, 40, 20, 20); the prepared image is 3x plus the tag padding on each side.
        var pad = OcrTextReader.TagPad;
        const int k = OcrTextReader.Scale;
        var fake = new FakeEngine
        {
            Lines = _ =>
            [
                new RawLine("inside", pad + k * 2, pad + k * 3, k * 10, k * 6),
                new RawLine("past the edge", pad + k * 15, pad, k * 20, k * 5),
            ],
        };
        using var reader = fake.Reader();
        var frame = Dark(100, 60);

        var lines = reader.ReadLines(frame, new PixelRect(80, 40, 50, 40), OcrPrep.Tag);

        Assert.Equal((20 * k + 2 * pad, 20 * k + 2 * pad), fake.LastSize);
        Assert.Equal(new PixelRect(82, 43, 10, 6), Assert.Single(lines, l => l.Text == "inside").Bounds);
        Assert.Equal(new PixelRect(95, 40, 5, 5), Assert.Single(lines, l => l.Text == "past the edge").Bounds);
        Assert.All(lines, l => Assert.True(l.Bounds.X + l.Bounds.Width <= 100 && l.Bounds.Y + l.Bounds.Height <= 60));
    }

    [Fact]
    public void Hung_engine_times_out_once_then_reads_return_empty_at_once_without_overlapping_calls_until_recovery()
    {
        var clock = TimeSpan.Zero;
        var fake = new FakeEngine { Hang = true };
        using var reader = fake.Reader(() => clock);
        var frame = Dark(60, 30);
        var region = new PixelRect(0, 0, 60, 30);

        // 1. The hung call times out.
        var sw = Stopwatch.StartNew();
        Assert.Empty(reader.ReadLines(frame, region, OcrPrep.Tag));
        Assert.True(sw.Elapsed >= ShortTimeout - TimeSpan.FromMilliseconds(20), $"returned after {sw.ElapsedMilliseconds} ms");
        Assert.True(reader.Available);
        Assert.Contains("did not finish", reader.Warning);
        Assert.Equal(1, fake.Calls);

        // 2. During the cool-down: empty at once, no new engine call.
        sw.Restart();
        for (var i = 0; i < 5; i++) Assert.Empty(reader.ReadLines(frame, region, OcrPrep.Tag));
        Assert.True(sw.Elapsed < ShortTimeout, $"cool-down reads took {sw.ElapsedMilliseconds} ms");
        Assert.Equal(1, fake.Calls);

        // 3. Cool-down over but the orphan is still inside the engine: still no new call.
        clock += CoolDown + TimeSpan.FromSeconds(1);
        sw.Restart();
        Assert.Empty(reader.ReadLines(frame, region, OcrPrep.Tag));
        Assert.True(sw.Elapsed < ShortTimeout);
        Assert.Equal(1, fake.Calls);

        // 4. The orphan completes: the next read probes, succeeds and clears the warning.
        fake.Hang = false;
        fake.Release.Set();
        Assert.True(SpinWait.SpinUntil(() => reader.ReadLines(frame, region, OcrPrep.Tag).Count > 0, TimeSpan.FromSeconds(5)));
        Assert.Equal(2, fake.Calls);
        Assert.Equal(1, fake.MaxActive);
        Assert.Null(reader.Warning);
    }

    [Fact]
    public void After_the_orphan_completes_reads_wait_for_the_cool_down()
    {
        var clock = TimeSpan.Zero;
        var fake = new FakeEngine { Hang = true };
        using var reader = fake.Reader(() => clock);
        var frame = Dark(60, 30);
        var region = new PixelRect(0, 0, 60, 30);

        Assert.Empty(reader.ReadLines(frame, region, OcrPrep.Tag));
        fake.Hang = false;
        fake.Release.Set();
        Assert.True(fake.Finished.Wait(TimeSpan.FromSeconds(5)));

        Assert.Empty(reader.ReadLines(frame, region, OcrPrep.Tag));
        Assert.Equal(1, fake.Calls);

        clock += CoolDown;
        Assert.True(SpinWait.SpinUntil(() => reader.ReadLines(frame, region, OcrPrep.Tag).Count > 0, TimeSpan.FromSeconds(5)));
        Assert.Equal(2, fake.Calls);
        Assert.Null(reader.Warning);
    }

    [Fact]
    public void Failed_probe_reopens_the_breaker()
    {
        var clock = TimeSpan.Zero;
        var fake = new FakeEngine { Hang = true };
        using var reader = fake.Reader(() => clock);
        var frame = Dark(60, 30);
        var region = new PixelRect(0, 0, 60, 30);

        Assert.Empty(reader.ReadLines(frame, region, OcrPrep.Tag));
        fake.Hang = false;
        fake.Throw = true;
        fake.Release.Set();
        Assert.True(fake.Finished.Wait(TimeSpan.FromSeconds(5)));
        clock += CoolDown;

        // The probe reaches the engine and fails; the breaker opens again.
        Assert.True(SpinWait.SpinUntil(() => { reader.ReadLines(frame, region, OcrPrep.Tag); return fake.Calls == 2; }, TimeSpan.FromSeconds(5)));
        Assert.Contains("failed", reader.Warning);
        fake.Throw = false;
        Assert.Empty(reader.ReadLines(frame, region, OcrPrep.Tag));
        Assert.Equal(2, fake.Calls);

        clock += CoolDown;
        Assert.NotEmpty(reader.ReadLines(frame, region, OcrPrep.Tag));
        Assert.Null(reader.Warning);
    }

    [Fact]
    public void Concurrent_callers_never_overlap_engine_calls()
    {
        var fake = new FakeEngine { Delay = TimeSpan.FromMilliseconds(5) };
        using var reader = fake.Reader(timeout: TimeSpan.FromSeconds(10));
        var frame = Dark(60, 30);
        var region = new PixelRect(0, 0, 60, 30);

        var results = RunConcurrently(16, () => reader.ReadLines(frame, region, OcrPrep.Tag).Count);

        Assert.All(results, r => Assert.Equal(1, r));
        Assert.Equal(16, fake.Calls);
        Assert.Equal(1, fake.MaxActive);
        Assert.Null(reader.Warning);
    }

    [Fact]
    public void Engine_failure_sets_a_warning_that_good_reads_clear()
    {
        var fake = new FakeEngine { Throw = true };
        using var reader = fake.Reader();
        var frame = Dark(60, 30);
        var region = new PixelRect(0, 0, 60, 30);

        Assert.Empty(reader.ReadLines(frame, region, OcrPrep.Tag));
        Assert.Contains("failed", reader.Warning);

        fake.Throw = false;
        for (var i = 0; i < OcrTextReader.GoodReadsToClear - 1; i++)
        {
            Assert.NotEmpty(reader.ReadLines(frame, region, OcrPrep.Tag));
            Assert.NotNull(reader.Warning);
        }
        Assert.NotEmpty(reader.ReadLines(frame, region, OcrPrep.Tag));
        Assert.Null(reader.Warning);

        // A later failure is reported again.
        fake.Throw = true;
        Assert.Empty(reader.ReadLines(frame, region, OcrPrep.Tag));
        Assert.Contains("failed", reader.Warning);
    }

    [Fact]
    public void Oversized_region_is_refused_with_a_warning()
    {
        var fake = new FakeEngine();
        using var reader = fake.Reader();
        var frame = Dark(2000, 2000); // 3x plus padding: about 36 megapixels

        Assert.Empty(reader.ReadLines(frame, new PixelRect(0, 0, 2000, 2000), OcrPrep.Panel));
        Assert.Equal(0, fake.Calls);
        Assert.Contains("too large", reader.Warning);
    }

    [Fact]
    public void Disposed_reader_returns_empty()
    {
        var fake = new FakeEngine();
        var reader = fake.Reader();
        reader.Dispose();

        Assert.False(reader.Available);
        Assert.Empty(reader.ReadLines(Dark(60, 30), new PixelRect(0, 0, 60, 30), OcrPrep.Tag));
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public void The_recogniser_worker_runs_at_the_readers_priority()
    {
        var before = ReaderThreads.Priority;
        try
        {
            using (var normal = new FakeEngine().Reader())
                Assert.Equal(ThreadPriority.Normal, normal.WorkerPriority);

            ReaderThreads.Priority = ThreadPriority.BelowNormal; // what the app sets at start-up (final review I4)
            using var lowered = new FakeEngine().Reader();
            Assert.Equal(ThreadPriority.BelowNormal, lowered.WorkerPriority);
        }
        finally
        {
            ReaderThreads.Priority = before;
        }
    }

    private sealed class FakeEngine
    {
        private int _calls, _active, _maxActive;

        public volatile bool Hang;
        public volatile bool Throw;
        public TimeSpan Delay { get; init; }
        public ManualResetEventSlim Release { get; } = new(false);
        public ManualResetEventSlim Finished { get; } = new(false);
        public Func<PreparedImage, IReadOnlyList<RawLine>> Lines { get; init; } =
            img => [new RawLine("12,345", OcrTextReader.TagPad, OcrTextReader.TagPad, 30, 12)];
        public (int Width, int Height) LastSize { get; private set; }

        public int Calls => Volatile.Read(ref _calls);
        public int MaxActive => Volatile.Read(ref _maxActive);

        public OcrTextReader Reader(Func<TimeSpan>? now = null, TimeSpan? timeout = null) =>
            new(Recognise, 10_000, timeout ?? ShortTimeout, CoolDown, now);

        private IReadOnlyList<RawLine> Recognise(PreparedImage image)
        {
            Interlocked.Increment(ref _calls);
            var active = Interlocked.Increment(ref _active);
            int seen;
            while (active > (seen = Volatile.Read(ref _maxActive)) && Interlocked.CompareExchange(ref _maxActive, active, seen) != seen)
            {
            }

            try
            {
                LastSize = (image.Width, image.Height);
                if (Hang) Release.Wait();
                if (Delay > TimeSpan.Zero) Thread.Sleep(Delay);
                if (Throw) throw new InvalidOperationException("fake engine failure");
                return Lines(image);
            }
            finally
            {
                Interlocked.Decrement(ref _active);
                Finished.Set();
            }
        }
    }

    /// <summary>Runs <paramref name="count"/> callers on their own threads, released together.</summary>
    private static T[] RunConcurrently<T>(int count, Func<T> call)
    {
        var results = new T[count];
        using var start = new Barrier(count);
        var threads = Enumerable.Range(0, count).Select(i => new Thread(() =>
        {
            start.SignalAndWait();
            results[i] = call();
        })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        return results;
    }

    private static Frame Dark(int width, int height)
    {
        var bytes = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            bytes[i * 4] = 32; bytes[i * 4 + 1] = 24; bytes[i * 4 + 2] = 18; bytes[i * 4 + 3] = 255;
        }
        return new Frame(width, height, bytes);
    }

    /// <summary>White text on a dark HUD-like background, drawn with GDI at the given pixel size.</summary>
    internal static Frame Render(string text, int pixelSize)
    {
        using var font = new Font("Segoe UI", pixelSize, FontStyle.Regular, GraphicsUnit.Pixel);
        Size size;
        using (var probe = new Bitmap(1, 1))
        using (var g = Graphics.FromImage(probe))
        {
            size = Size.Ceiling(g.MeasureString(text, font));
        }

        var w = size.Width + 16;
        var h = size.Height + 12;
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(255, 18, 24, 32));
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var brush = new SolidBrush(Color.FromArgb(255, 240, 240, 240));
            g.DrawString(text, font, brush, 8, 6);
        }

        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bytes = new byte[w * h * 4];
        for (var r = 0; r < h; r++)
        {
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + r * data.Stride, bytes, r * w * 4, w * 4);
        }
        bmp.UnlockBits(data);
        return new Frame(w, h, bytes);
    }

    /// <summary>Copies <paramref name="inner"/> into a dark frame of the given size at (x, y).</summary>
    private static Frame Embed(Frame inner, int width, int height, int x, int y)
    {
        var frame = Dark(width, height);
        for (var r = 0; r < inner.Height; r++)
        {
            Array.Copy(inner.Bgra, r * inner.Width * 4, frame.Bgra, ((y + r) * width + x) * 4, inner.Width * 4);
        }
        return frame;
    }
}
