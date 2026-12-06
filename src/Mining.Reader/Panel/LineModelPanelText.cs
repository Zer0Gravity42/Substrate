using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Text;

namespace Mining.Reader.Panel;

/// <summary>
/// <see cref="IPanelTextSource"/> over the neural line reader (<see cref="LineTextModel"/>): each item's box, with a
/// little room round it, read as one line. A short box that reads nothing, or only a "%", is read once more stretched
/// to twice its width, which brings back a narrow 0 ("0%").
/// </summary>
public sealed class LineModelPanelText(LineTextModel model) : IPanelTextSource
{
    /// <summary>Room round each box, in box heights (the line box is the cap band).</summary>
    public const double PadY = 0.35;
    public const double PadX = 0.3;

    /// <summary>A box narrower than this many heights is read again stretched when it reads nothing useful.</summary>
    public const double ShortBox = 4.0;

    /// <summary>Fields read at once (the model runs one thread per read): a panel of about 20 fields in a quarter of the time.</summary>
    public const int Parallelism = 4;

    /// <summary>
    /// A box whose pixels differ from the last read of the same box by at most this much (mean, 0-255, sampled every
    /// other pixel) keeps its text: while the player holds a scan the panel is still, and a read costs about 15 ms.
    /// </summary>
    public const double SameCrop = 3.0;

    private const int MaxCached = 512;

    private readonly LineTextModel _model = model ?? throw new ArgumentNullException(nameof(model));
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int X, int Y, int W, int H, int Stretch), (byte[] Look, string Text)> _cache = new();

    public bool Available => true;

    public string? Warning => null;

    public IReadOnlyList<string> Read(Frame f, IReadOnlyList<PanelOcrItem> items)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(items);
        var texts = new string[items.Count];
        Parallel.For(0, items.Count, new ParallelOptions { MaxDegreeOfParallelism = Parallelism }, i =>
        {
            var r = items[i].Region;
            var px = (int)Math.Round(PadX * r.Height);
            var py = (int)Math.Round(PadY * r.Height);
            var box = new PixelRect(r.X - px, r.Y - py, r.Width + 2 * px, r.Height + 2 * py);
            var key = (r.X, r.Y, r.Width, r.Height, 10);
            var look = Look(f, r);
            if (_cache.TryGetValue(key, out var kept) && Same(kept.Look, look))
            {
                texts[i] = kept.Text;
                return;
            }
            var text = _model.Read(f, box).Text;
            if ((text.Length == 0 || text == "%") && r.Width < ShortBox * r.Height)
            {
                var again = _model.Read(f, box, 2.0).Text;
                if (again.Length > text.Length) text = again;
            }
            texts[i] = text;
            if (_cache.Count >= MaxCached) _cache.Clear();
            _cache[key] = (look, text);
        });
        return texts;
    }

    /// <summary>
    /// One box read <paramref name="stretch"/> times wider than its aspect (the second look at a figure that did not
    /// read in its format), kept like the others while its pixels stay the same.
    /// </summary>
    public string ReadStretched(Frame f, PixelRect r, double stretch)
    {
        ArgumentNullException.ThrowIfNull(f);
        var key = (r.X, r.Y, r.Width, r.Height, (int)Math.Round(stretch * 10));
        var look = Look(f, r);
        if (_cache.TryGetValue(key, out var kept) && Same(kept.Look, look)) return kept.Text;
        var px = (int)Math.Round(PadX * r.Height);
        var py = (int)Math.Round(PadY * r.Height);
        var text = _model.Read(f, new PixelRect(r.X - px, r.Y - py, r.Width + 2 * px, r.Height + 2 * py), stretch).Text;
        if (_cache.Count >= MaxCached) _cache.Clear();
        _cache[key] = (look, text);
        return text;
    }

    /// <summary>The box's grey levels, every other pixel each way (clipped to the frame).</summary>
    internal static byte[] Look(Frame f, PixelRect r)
    {
        var x0 = Math.Max(0, r.X);
        var y0 = Math.Max(0, r.Y);
        var x1 = Math.Min(f.Width, r.X + r.Width);
        var y1 = Math.Min(f.Height, r.Y + r.Height);
        var look = new List<byte>();
        for (var y = y0; y < y1; y += 2)
            for (var x = x0; x < x1; x += 2)
            {
                var i = (y * f.Width + x) * 4;
                look.Add((byte)((f.Bgra[i] + f.Bgra[i + 1] + f.Bgra[i + 2]) / 3));
            }
        return [.. look];
    }

    internal static bool Same(byte[] a, byte[] b)
    {
        if (a.Length != b.Length || a.Length == 0) return false;
        long sum = 0;
        for (var i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return sum <= SameCrop * a.Length;
    }
}
