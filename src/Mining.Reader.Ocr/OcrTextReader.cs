using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using OcrLine = Mining.Core.Reading.OcrLine;

namespace Mining.Reader.Ocr;

// OcrLine, OcrPrep and ITextReader live in Mining.Core.Reading (TextReading.cs), so Mining.Reader can combine
// OCR with template matching without a WinRT reference.

/// <summary>The preprocessed image handed to the recogniser (BGRA, opaque, top-down).</summary>
internal sealed record PreparedImage(int Width, int Height, byte[] Bgra);

/// <summary>A recognised line in the prepared image's coordinates.</summary>
internal sealed record RawLine(string Text, double X, double Y, double Width, double Height);

/// <summary>
/// <see cref="ITextReader"/> over Windows' built-in text recognition (<c>Windows.Media.Ocr</c>). Screen pixels only.
/// <para>
/// Recognition runs on one dedicated background thread fed by a queue, so engine calls never overlap and never run on
/// the caller's (possibly UI) thread. The caller waits for its result with a timeout; it should still be the reader
/// worker, not the UI thread, because the wait blocks.
/// </para>
/// <para>
/// Timeout breaker: when a call times out, the engine call still running is the orphan. Until it completes and a
/// cool-down has passed, every read returns empty at once (Available stays true, Warning says why). Then one probe read
/// is let through; success closes the breaker and clears the warning, another timeout opens it again.
/// </para>
/// </summary>
public sealed class OcrTextReader : ITextReader, IDisposable
{
    internal const int Scale = 3;
    internal const int TagPad = 40;
    internal const int PanelPad = 20;

    /// <summary>Largest prepared bitmap accepted (pixels): bigger regions are refused rather than churn the large-object heap.</summary>
    internal const long MaxPreparedPixels = 16_000_000;

    /// <summary>Consecutive good reads that clear a runtime warning.</summary>
    internal const int GoodReadsToClear = 3;

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DefaultCoolDown = TimeSpan.FromSeconds(10);

    private readonly Func<PreparedImage, IReadOnlyList<RawLine>>? _recognise;
    private readonly string? _unavailable;
    private readonly int _maxDimension;
    private readonly TimeSpan _timeout;
    private readonly TimeSpan _coolDown;
    private readonly Func<TimeSpan> _now;
    private readonly BlockingCollection<Job> _queue = new();
    private readonly Thread? _worker;
    private readonly object _state = new();

    // Guarded by _state.
    private Breaker _breaker = Breaker.Closed;
    private TimeSpan _openUntil;
    private string? _runtimeWarning;
    private int _goodReads;

    private volatile Job? _running;
    private volatile bool _disposed;

    public OcrTextReader(string language = "en-US")
        : this(CreateEngine(language, out var warning), warning)
    {
    }

    private OcrTextReader(OcrEngine? engine, string? warning)
        : this(engine is null ? null : image => RecogniseWithEngine(engine, image),
               engine is null ? 0 : (int)OcrEngine.MaxImageDimension,
               DefaultTimeout, DefaultCoolDown, null, warning)
    {
    }

    /// <summary>Test seam: a fake recogniser, timings and clock; no Windows engine needed.</summary>
    internal OcrTextReader(Func<PreparedImage, IReadOnlyList<RawLine>>? recognise, int maxDimension,
        TimeSpan timeout, TimeSpan coolDown, Func<TimeSpan>? now = null, string? unavailableWarning = null)
    {
        _recognise = recognise;
        _maxDimension = maxDimension;
        _timeout = timeout;
        _coolDown = coolDown;
        var clock = Stopwatch.StartNew();
        _now = now ?? (() => clock.Elapsed);
        _unavailable = recognise is null
            ? unavailableWarning ?? "Windows text recognition is unavailable; the second reader is off."
            : null;

        if (_unavailable is not null)
        {
            Trace.TraceWarning(_unavailable);
            return;
        }

        // Reader work: at the readers' priority (final review I4; Normal unless the app lowered it at start-up).
        _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "OCR recogniser", Priority = ReaderThreads.Priority };
        _worker.Start();
    }

    /// <summary>The recogniser worker thread's priority (tests), or null when there is no worker.</summary>
    internal ThreadPriority? WorkerPriority => _worker?.Priority;

    public bool Available => _recognise is not null && !_disposed;

    public string? Warning
    {
        get
        {
            if (_unavailable is not null) return _unavailable;
            lock (_state) return _runtimeWarning;
        }
    }

    public IReadOnlyList<OcrLine> ReadLines(Frame f, PixelRect region, OcrPrep prep)
    {
        if (_recognise is null || _disposed)
        {
            return [];
        }

        var probe = false;
        try
        {
            if (f is null || f.Width <= 0 || f.Height <= 0 || f.Bgra is null || f.Bgra.Length < (long)f.Width * f.Height * 4)
            {
                return [];
            }

            var x0 = Math.Max(0, region.X);
            var y0 = Math.Max(0, region.Y);
            var x1 = Math.Min(f.Width, (long)region.X + region.Width);
            var y1 = Math.Min(f.Height, (long)region.Y + region.Height);
            if (region.Width <= 0 || region.Height <= 0 || x1 - x0 < 1 || y1 - y0 < 1)
            {
                return [];
            }

            var crop = new PixelRect(x0, y0, (int)(x1 - x0), (int)(y1 - y0));
            var pad = prep == OcrPrep.Panel ? PanelPad : TagPad;
            var scale = Scale;
            while (scale > 1 && Math.Max(crop.Width, crop.Height) * scale + 2 * pad > _maxDimension)
            {
                scale--;
            }
            var pixels = ((long)crop.Width * scale + 2 * pad) * ((long)crop.Height * scale + 2 * pad);
            if (Math.Max(crop.Width, crop.Height) * scale + 2 * pad > _maxDimension || pixels > MaxPreparedPixels)
            {
                Fail($"Windows text recognition: region {crop.Width}x{crop.Height} is too large to read; reads of it are empty.");
                return [];
            }

            if (!TryEnter(out probe))
            {
                return [];
            }

            var image = Prepare(f, crop, scale, pad, grey: prep == OcrPrep.Tag);
            var job = new Job(image);
            try
            {
                _queue.Add(job);
            }
            catch (InvalidOperationException)
            {
                Release(probe);
                return []; // disposed meanwhile
            }

            if (!job.Done.Wait(_timeout))
            {
                job.Abandon();
                Trip();
                return [];
            }

            if (job.Error is { } error)
            {
                Fail($"Windows text recognition failed ({error.GetType().Name}: {error.Message}); reads are empty.", probe);
                return [];
            }

            Succeed(probe);
            return Map(job.Result!, crop, scale, pad);
        }
        catch (Exception e)
        {
            Fail($"Windows text recognition failed ({e.GetType().Name}: {e.Message}); reads are empty.", probe);
            return [];
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.CompleteAdding();
    }

    private enum Breaker { Closed, Open, Probing }

    /// <summary>Whether a new engine call may start now (breaker logic).</summary>
    private bool TryEnter(out bool probe)
    {
        probe = false;
        lock (_state)
        {
            switch (_breaker)
            {
                case Breaker.Closed:
                    return true;
                case Breaker.Probing:
                    return false; // one probe at a time
                default:
                    if (_now() < _openUntil || _running is not null)
                    {
                        return false; // cooling down, or the orphan is still inside the engine
                    }
                    _breaker = Breaker.Probing;
                    probe = true;
                    return true;
            }
        }
    }

    private void Trip()
    {
        lock (_state)
        {
            _breaker = Breaker.Open;
            _openUntil = _now() + _coolDown;
            SetWarning($"Windows text recognition did not finish within {_timeout.TotalSeconds:0.##} s; reads are paused for {_coolDown.TotalSeconds:0.##} s.");
        }
    }

    /// <summary>A probe that never reached the engine: let the next call probe instead.</summary>
    private void Release(bool probe)
    {
        if (!probe) return;
        lock (_state)
        {
            if (_breaker == Breaker.Probing) _breaker = Breaker.Open;
        }
    }

    /// <summary>Records a failure; a failed probe reopens the breaker for another cool-down.</summary>
    private void Fail(string message, bool probe = false)
    {
        lock (_state)
        {
            if (probe && _breaker == Breaker.Probing)
            {
                _breaker = Breaker.Open;
                _openUntil = _now() + _coolDown;
            }
            SetWarning(message);
        }
    }

    private void Succeed(bool probe)
    {
        lock (_state)
        {
            if (probe && _breaker == Breaker.Probing)
            {
                _breaker = Breaker.Closed;
                _runtimeWarning = null; // recovered
                _goodReads = 0;
                return;
            }
            if (_breaker == Breaker.Closed && _runtimeWarning is not null && ++_goodReads >= GoodReadsToClear)
            {
                _runtimeWarning = null;
                _goodReads = 0;
            }
        }
    }

    /// <summary>Sets the runtime warning (caller holds _state); logs when the message changes, so an episode logs once.</summary>
    private void SetWarning(string message)
    {
        _goodReads = 0;
        if (_runtimeWarning != message)
        {
            _runtimeWarning = message;
            Trace.TraceWarning(message);
        }
    }

    private void WorkerLoop()
    {
        try
        {
            foreach (var job in _queue.GetConsumingEnumerable())
            {
                _running = job; // set before starting, so a caller that times out always sees the orphan
                if (!job.TryStart())
                {
                    _running = null;
                    continue; // its caller gave up while it waited in the queue
                }

                try
                {
                    job.Result = _recognise!(job.Image);
                }
                catch (Exception e)
                {
                    job.Error = e;
                }
                finally
                {
                    _running = null;
                    job.Complete();
                }
            }
        }
        catch (Exception e)
        {
            Trace.TraceWarning($"OCR recogniser thread stopped ({e.GetType().Name}: {e.Message}).");
        }
    }

    private sealed class Job(PreparedImage image)
    {
        private const int Pending = 0, Running = 1, Finished = 2, Abandoned = 3;
        private int _state;

        public PreparedImage Image { get; private set; } = image;
        public IReadOnlyList<RawLine>? Result { get; set; }
        public Exception? Error { get; set; }
        public ManualResetEventSlim Done { get; } = new();

        public bool TryStart() => Interlocked.CompareExchange(ref _state, Running, Pending) == Pending;

        public void Complete()
        {
            Volatile.Write(ref _state, Finished);
            Image = null!; // release the buffer
            Done.Set();
        }

        public void Abandon() => Interlocked.CompareExchange(ref _state, Abandoned, Pending);
    }

    private static List<OcrLine> Map(IReadOnlyList<RawLine> raw, PixelRect crop, int scale, int pad)
    {
        var lines = new List<OcrLine>(raw.Count);
        foreach (var line in raw)
        {
            if (string.IsNullOrWhiteSpace(line.Text) || line.Width <= 0 || line.Height <= 0)
            {
                continue;
            }

            // Back from the padded, scaled image to frame coordinates, clipped to the crop.
            var l = Math.Clamp((int)Math.Floor((line.X - pad) / scale) + crop.X, crop.X, crop.X + crop.Width);
            var t = Math.Clamp((int)Math.Floor((line.Y - pad) / scale) + crop.Y, crop.Y, crop.Y + crop.Height);
            var r = Math.Clamp((int)Math.Ceiling((line.X + line.Width - pad) / scale) + crop.X, crop.X, crop.X + crop.Width);
            var b = Math.Clamp((int)Math.Ceiling((line.Y + line.Height - pad) / scale) + crop.Y, crop.Y, crop.Y + crop.Height);
            if (r > l && b > t)
            {
                lines.Add(new OcrLine(line.Text, new PixelRect(l, t, r - l, b - t)));
            }
        }
        return lines;
    }

    private static OcrEngine? CreateEngine(string language, out string? warning)
    {
        warning = null;
        try
        {
            if (!Language.IsWellFormed(language))
            {
                warning = $"Windows text recognition: '{language}' is not a valid language tag; the second reader is off.";
                return null;
            }

            var engine = OcrEngine.TryCreateFromLanguage(new Language(language));
            if (engine is null)
            {
                warning = $"Windows text recognition for {language} is not installed (Settings > Time & language > Language); the second reader is off.";
            }
            return engine;
        }
        catch (Exception e)
        {
            warning = $"Windows text recognition is unavailable ({e.GetType().Name}: {e.Message}); the second reader is off.";
            return null;
        }
    }

    /// <summary>Runs on the recogniser thread: one blocking engine call.</summary>
    private static IReadOnlyList<RawLine> RecogniseWithEngine(OcrEngine engine, PreparedImage image)
    {
        using var bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, image.Width, image.Height, BitmapAlphaMode.Premultiplied);
        bitmap.CopyFromBuffer(image.Bgra.AsBuffer());
        var result = engine.RecognizeAsync(bitmap).AsTask().GetAwaiter().GetResult();

        var lines = new List<RawLine>(result.Lines.Count);
        foreach (var line in result.Lines)
        {
            if (line.Words.Count == 0)
            {
                continue;
            }

            double l = double.MaxValue, t = double.MaxValue, r = double.MinValue, b = double.MinValue;
            foreach (var w in line.Words)
            {
                var rect = w.BoundingRect;
                l = Math.Min(l, rect.X); t = Math.Min(t, rect.Y);
                r = Math.Max(r, rect.X + rect.Width); b = Math.Max(b, rect.Y + rect.Height);
            }
            lines.Add(new RawLine(line.Text, l, t, r - l, b - t));
        }
        return lines;
    }

    /// <summary>Crop, optionally grey, upscale (bicubic) and pad with the crop's median border colour. Alpha is opaque.</summary>
    private static PreparedImage Prepare(Frame f, PixelRect crop, int scale, int pad, bool grey)
    {
        var cw = crop.Width;
        var ch = crop.Height;
        var src = new byte[cw * ch * 4];
        for (var row = 0; row < ch; row++)
        {
            Array.Copy(f.Bgra, ((crop.Y + row) * f.Width + crop.X) * 4, src, row * cw * 4, cw * 4);
        }
        for (var i = 0; i < cw * ch; i++)
        {
            if (grey)
            {
                var lum = (byte)((src[i * 4] + src[i * 4 + 1] + src[i * 4 + 2]) / 3);
                src[i * 4] = src[i * 4 + 1] = src[i * 4 + 2] = lum;
            }
            src[i * 4 + 3] = 255;
        }

        var fill = BorderMedian(src, cw, ch);
        var sw = cw * scale;
        var sh = ch * scale;
        var w = sw + 2 * pad;
        var h = sh + 2 * pad;

        using var srcBmp = new Bitmap(cw, ch, PixelFormat.Format32bppArgb);
        Write(srcBmp, src);
        using var dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(dst))
        {
            g.Clear(Color.FromArgb(255, fill[2], fill[1], fill[0]));
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY); // no dark fringe at the crop edge
            g.DrawImage(srcBmp, new Rectangle(pad, pad, sw, sh), 0, 0, cw, ch, GraphicsUnit.Pixel, attributes);
        }

        var outBytes = new byte[w * h * 4];
        var data = dst.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (var row = 0; row < h; row++)
            {
                Marshal.Copy(data.Scan0 + row * data.Stride, outBytes, row * w * 4, w * 4);
            }
        }
        finally
        {
            dst.UnlockBits(data);
        }
        for (var i = 3; i < outBytes.Length; i += 4)
        {
            outBytes[i] = 255;
        }
        return new PreparedImage(w, h, outBytes);
    }

    private static void Write(Bitmap bmp, byte[] bgra)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (var row = 0; row < bmp.Height; row++)
            {
                Marshal.Copy(bgra, row * bmp.Width * 4, data.Scan0 + row * data.Stride, bmp.Width * 4);
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    /// <summary>Per-channel median of the crop's outer ring: the background behind the text.</summary>
    private static byte[] BorderMedian(byte[] bgra, int w, int h)
    {
        var ring = new List<int>(2 * (w + h));
        for (var x = 0; x < w; x++) { ring.Add(x); ring.Add((h - 1) * w + x); }
        for (var y = 1; y < h - 1; y++) { ring.Add(y * w); ring.Add(y * w + w - 1); }

        var result = new byte[3];
        var channel = new byte[ring.Count];
        for (var c = 0; c < 3; c++)
        {
            for (var i = 0; i < ring.Count; i++)
            {
                channel[i] = bgra[ring[i] * 4 + c];
            }
            Array.Sort(channel);
            result[c] = channel[channel.Length / 2];
        }
        return result;
    }
}
