using System.Text;
using Mining.Core.Pipeline;

namespace Mining.Reader.Panel.Shape;

/// <summary>
/// A label-column shape: the stacked label words (MASS: / RESISTANCE: / INSTABILITY: or their short forms) as one grey
/// picture at size 1, starting <see cref="PanelLayouts.Inset"/> units before the labels each way. Cut from
/// the owner's own frames (<c>ReaderEval panel-labelboot</c>), averaged over many, and kept beside the panel templates
/// in <c>models\panel-columns\&lt;letter&gt;.col</c> (never committed).
/// </summary>
public sealed record LabelColumnShape(char Letter, GreyPlane Grey, int Frames)
{
    private const string Magic = "SUBSTRATE-COLUMN-1";

    public void Save(string path)
    {
        using var w = new BinaryWriter(File.Create(path), Encoding.UTF8);
        w.Write(Magic);
        w.Write(Letter);
        w.Write(Grey.Width);
        w.Write(Grey.Height);
        w.Write(Frames);
        foreach (var v in Grey.Data) w.Write(v);
    }

    public static LabelColumnShape Load(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path), Encoding.UTF8);
        if (r.ReadString() != Magic) throw new InvalidDataException($"{path}: not a label-column shape");
        var letter = r.ReadChar();
        var w = r.ReadInt32();
        var h = r.ReadInt32();
        var frames = r.ReadInt32();
        var data = new float[w * h];
        for (var i = 0; i < data.Length; i++) data[i] = r.ReadSingle();
        return new LabelColumnShape(letter, new GreyPlane(w, h, data), frames);
    }

    /// <summary>Every *.col in a folder (none when it does not exist).</summary>
    public static IReadOnlyList<LabelColumnShape> LoadFolder(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.col").Where(f => !Path.GetFileName(f).Contains('-')).Order(StringComparer.Ordinal).Select(Load).ToList()
            : [];

    /// <summary>The pinning words in a folder (&lt;layout&gt;-&lt;word&gt;.col), by layout letter and word letter (C, U).</summary>
    public static IReadOnlyDictionary<(char Layout, char Word), LabelColumnShape> LoadWords(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "?-?.col").ToDictionary(f => (Path.GetFileName(f)[0], Path.GetFileName(f)[2]), Load)
            : new Dictionary<(char, char), LabelColumnShape>();

    /// <summary>The shape drawn at a scale (pixels per unit).</summary>
    public GreyPlane At(double scale) =>
        Grey.Sized((int)Math.Round(Grey.Width * scale), (int)Math.Round(Grey.Height * scale));
}

/// <summary>A label column found on a frame: its shape, the anchor (labels' left edge, MASS label's top) in frame pixels, the scale (pixels per unit) and the match.</summary>
public sealed record LabelColumn(char Letter, double X, double Y, double Scale, double Score, PanelInk Ink);

/// <summary>
/// Stage 9: finds each seat's label column as one picture by normalised cross-correlation, each shape in
/// its own ink and at its own sizes, over the HUD band. Coarse: the band brought down (by halves, to no less than a
/// quarter) until the column is about 14-28 px wide, every size. Fine: full size, a few pixels about the coarse place, the
/// sizes 0.97-1.03 of the coarse one (0.94-1.06 when one size was asked for or the coarse step ran at a quarter). The best
/// column names the layout.
/// </summary>
public sealed class LabelColumnFinder
{
    private readonly IReadOnlyList<LabelColumnShape> _shapes;
    private readonly PanelLayouts _layouts;

    public LabelColumnFinder(IReadOnlyList<LabelColumnShape> shapes, PanelLayouts? layouts = null)
    {
        _layouts = layouts ?? PanelLayouts.Default;
        _shapes = shapes.Where(s => _layouts.ByLetter.ContainsKey(s.Letter)).ToList();
    }

    public IReadOnlyList<LabelColumnShape> Shapes => _shapes;

    /// <summary>The HUD band: from centre x - 0.05 H, centre y - 0.45 H, 1.05 H wide and 0.85 H tall, clipped.</summary>
    public static (int X, int Y, int W, int H) HudBand(int width, int height)
    {
        var x0 = (int)Math.Round(width / 2.0 - 0.05 * height);
        var y0 = (int)Math.Round(height / 2.0 - 0.45 * height);
        var x1 = Math.Min(width, x0 + (int)Math.Round(1.05 * height));
        var y1 = Math.Min(height, y0 + (int)Math.Round(0.85 * height));
        x0 = Math.Max(0, x0);
        y0 = Math.Max(0, y0);
        return (x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>The whole frame is searched on every this-many-th pass (the reference's turn for everywhere).</summary>
    public const int WholeFrameEvery = 12;

    /// <summary>A glance looks this many units about the last column's anchor, at its last size.</summary>
    public const double GlanceMargin = 80;

    /// <summary>
    /// Where a full look searches (the reference method): the whole frame on every <see cref="WholeFrameEvery"/>-th
    /// pass, else 700 x 520 units about the last column's anchor when there is one, else the HUD band. Clipped.
    /// </summary>
    public static (int X, int Y, int W, int H) WindowFor(int width, int height, LabelColumn? last, int pass)
    {
        // The whole frame only while a panel was seen lately (a look with none stays on the band).
        if (last is null) return HudBand(width, height);
        if (pass % WholeFrameEvery == WholeFrameEvery - 1) return (0, 0, width, height);
        var (w, h) = ((int)Math.Round(700 * last.Scale), (int)Math.Round(520 * last.Scale));
        var x = Math.Clamp((int)Math.Round(last.X - w / 2.0), 0, Math.Max(0, width - w));
        var y = Math.Clamp((int)Math.Round(last.Y - h / 2.0), 0, Math.Max(0, height - h));
        return (x, y, Math.Min(w, width - x), Math.Min(h, height - y));
    }

    /// <summary>
    /// The last column again, at its last size and within <see cref="GlanceMargin"/> units of its anchor: a few
    /// milliseconds where a full look takes hundreds. Null when it is not there at its trial bar (or <paramref name="floor"/>).
    /// </summary>
    public LabelColumn? Glance(Frame f, LabelColumn last, double? floor = null)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(last);
        if (_shapes.FirstOrDefault(s => s.Letter == last.Letter) is not { } shape) return null;
        var layout = _layouts.ByLetter[last.Letter];
        var m = (int)Math.Round(GlanceMargin * last.Scale);
        var x0 = Math.Max(0, (int)Math.Round(last.X) - m);
        var y0 = Math.Max(0, (int)Math.Round(last.Y) - m);
        var x1 = Math.Min(f.Width, (int)Math.Round(last.X + shape.Grey.Width * last.Scale) + m);
        var y1 = Math.Min(f.Height, (int)Math.Round(last.Y + shape.Grey.Height * last.Scale) + m);
        if (x1 - x0 < 8 || y1 - y0 < 8) return null;
        var plane = GreyPlane.FromFrame(f, layout.Ink, x0, y0, x1 - x0, y1 - y0);
        if (Find(plane, shape, [last.Scale]) is not { } c || c.Score < (floor ?? layout.Bar - _layouts.Trial)) return null;
        return c with { X = c.X + x0, Y = c.Y + y0, Ink = layout.Ink };
    }

    /// <summary>The best column of each shape over the band, best first.</summary>
    public IReadOnlyList<LabelColumn> Search(Frame f, (int X, int Y, int W, int H)? where = null) => Search(f, null, where);

    /// <summary>
    /// The preferred seats' columns first (the ship the player is in), the reference method's order: when one of them
    /// clears its full bar, those are the answer; when none does, every other seat is searched as well (the ship may be
    /// wrong, e.g. the player boarded another one), best first. Null or empty prefers none.
    /// </summary>
    public IReadOnlyList<LabelColumn> Search(Frame f, IReadOnlySet<char>? preferred, (int X, int Y, int W, int H)? where = null)
    {
        ArgumentNullException.ThrowIfNull(f);
        var band = where ?? HudBand(f.Width, f.Height);
        var inks = new Dictionary<PanelInk, GreyPlane>();
        if (preferred is { Count: > 0 })
        {
            var first = SearchShapes(f, band, inks, _shapes.Where(s => preferred.Contains(s.Letter)));
            if (first.Count > 0 && first[0].Score >= _layouts.ByLetter[first[0].Letter].Bar) return first;
            return first.Concat(SearchShapes(f, band, inks, _shapes.Where(s => !preferred.Contains(s.Letter))))
                .OrderByDescending(c => c.Score).ToList();
        }
        return SearchShapes(f, band, inks, _shapes);
    }

    private List<LabelColumn> SearchShapes(Frame f, (int X, int Y, int W, int H) band, Dictionary<PanelInk, GreyPlane> inks, IEnumerable<LabelColumnShape> shapes)
    {
        var found = new List<LabelColumn>();
        foreach (var shape in shapes)
        {
            var layout = _layouts.ByLetter[shape.Letter];
            if (!inks.TryGetValue(layout.Ink, out var plane))
                using (StageClock.Time("  search: ink plane"))
                    inks[layout.Ink] = plane = GreyPlane.FromFrame(f, layout.Ink, band.X, band.Y, band.W, band.H);
            var r = f.Height / 1440.0;
            using var shapeClock = StageClock.Time($"  search: column {shape.Letter}");
            if (Find(plane, shape, layout.Sizes.Select(s => s * r).ToList()) is { } c)
                found.Add(c with { X = c.X + band.X, Y = c.Y + band.Y, Ink = layout.Ink });
        }
        return found.OrderByDescending(c => c.Score).ToList();
    }

    /// <summary>
    /// The coarse search brings the plane down by halves to at most this: the reference stops at a quarter on its 1440-line
    /// pictures, where the column is then 14 to 28 px wide; our frames are normalised to 2160 lines, half as tall again,
    /// and at a quarter the column stood 35 to 70 px wide, which cost a cold look 400 ms of matching.
    /// </summary>
    public const int MaxShrink = 8;

    /// <summary>
    /// The coarse search brings the plane down only while the column stays at least this wide (px). The reference's comment
    /// says "some twenty pixels"; at 14 the Hyun's column at size 1.41 (16 x 12 px at an eighth) was found in the wrong
    /// place on 7 of 45 Hyun frames.
    /// </summary>
    public const double CoarseWidth = 20;

    /// <summary>One shape at a few sizes over a plane; the anchor in the plane's pixels.</summary>
    public LabelColumn? Find(GreyPlane plane, LabelColumnShape shape, IReadOnlyList<double> scales)
    {
        var shrunk = new Dictionary<int, GreyPlane>();
        GreyPlane Shrunk(int key)
        {
            if (shrunk.TryGetValue(key, out var small)) return small;
            using (StageClock.Time("    column: shrink"))
                return shrunk[key] = plane.Shrink(key);
        }
        double bestScore = -2, bestScale = 0, bestX = 0, bestY = 0;
        var bestKey = 1;
        foreach (var scale in scales)
        {
            // Brought down by halves while the column stays at least 14 px wide (see MaxShrink).
            var key = 1;
            while (key < MaxShrink && shape.Grey.Width * scale / (key * 2) >= CoarseWidth) key *= 2;
            var small = Shrunk(key);
            var templ = shape.At(scale / key);
            MatchPeak? coarse;
            using (StageClock.Time($"    column: coarse match 1/{key}"))
                coarse = Ncc.Peak(small, templ, 0, 0, small.Width, small.Height);
            if (coarse is not { } p) continue;
            if (p.Score > bestScore)
            {
                bestScore = p.Score;
                bestScale = scale;
                bestX = p.X * key;
                bestY = p.Y * key;
                bestKey = key;
            }
        }
        if (bestScore < -1) return null;

        double[] steps = scales.Count == 1 || bestKey >= 4 ? [0.94, 0.96, 0.98, 1.0, 1.02, 1.04, 1.06] : [0.97, 0.985, 1.0, 1.015, 1.03];
        // From further down than half, the place is first found again at half size, a few pixels about the coarse find, so
        // the full-size search stays a few pixels wide.
        var placeKey = bestKey;
        if (bestKey > 2)
        {
            using var midClock = StageClock.Time("    column: half-size place");
            var half = Shrunk(2);
            var templ = shape.At(bestScale / 2);
            var reach = bestKey / 2 + 1;
            var hx = (int)Math.Round(bestX / 2) - reach;
            var hy = (int)Math.Round(bestY / 2) - reach;
            if (Ncc.Peak(half, templ, hx, hy, templ.Width + 2 * reach, templ.Height + 2 * reach) is { } mid)
            {
                bestX = mid.X * 2;
                bestY = mid.Y * 2;
                placeKey = 2;
            }
        }

        var fineClock = StageClock.Time("    column: fine");
        var slack = (int)Math.Ceiling(2.0 * placeKey) + 2;
        MatchPeak? fine = null;
        var fineScale = bestScale;
        foreach (var step in steps)
        {
            var scale = bestScale * step;
            var templ = shape.At(scale);
            var x0 = (int)Math.Round(bestX) - slack;
            var y0 = (int)Math.Round(bestY) - slack;
            if (Ncc.Peak(plane, templ, x0, y0, templ.Width + 2 * slack, templ.Height + 2 * slack) is not { } p) continue;
            if (fine is null || p.Score > fine.Value.Score)
            {
                fine = p;
                fineScale = scale;
            }
        }
        fineClock.Dispose();
        var inset = _layouts.Inset;
        return fine is { } q
            ? new LabelColumn(shape.Letter, q.X + inset * fineScale, q.Y + inset * fineScale, fineScale, q.Score, default)
            : new LabelColumn(shape.Letter, bestX + inset * bestScale, bestY + inset * bestScale, bestScale, bestScore, default);
    }
}
