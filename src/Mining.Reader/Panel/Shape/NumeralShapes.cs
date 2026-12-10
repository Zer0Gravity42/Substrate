using System.Text;

namespace Mining.Reader.Panel.Shape;

/// <summary>
/// One panel font's numerals as grey shapes at size 1 (0-9 then '%'), each the average of the owner's own glyphs
/// (<c>ReaderEval panel-numeralboot</c>), kept in <c>models\panel-numerals\&lt;font&gt;.num</c> (never committed). A
/// numeral's cell is <see cref="CellW"/> x <see cref="CellH"/> units from its centre's left half and the top of the sky
/// above it; the '%' cell is <see cref="PctW"/> wide.
/// </summary>
public sealed class NumeralShapes
{
    public const int CellW = 9;
    public const int CellH = 15;
    public const int PctW = 14;
    public const string Glyphs = "0123456789%";
    private const string Magic = "SUBSTRATE-NUMERALS-1";

    public NumeralShapes(string font, IReadOnlyList<GreyPlane?> shapes, IReadOnlyList<int> counts)
    {
        if (shapes.Count != 11 || counts.Count != 11) throw new ArgumentException("0-9 and %");
        Font = font;
        Shapes = shapes;
        Counts = counts;
        BuildBook();
    }

    public string Font { get; }

    /// <summary>The shapes of 0-9 and '%' (null where no glyph was harvested).</summary>
    public IReadOnlyList<GreyPlane?> Shapes { get; }

    /// <summary>How many glyphs each shape averages.</summary>
    public IReadOnlyList<int> Counts { get; }

    public bool Complete => Shapes.All(s => s is not null);

    /// <summary>
    /// How much softer than the numerals' own capture a frame is, as a Gaussian width in units. The shapes are averaged from
    /// 4K captures; a 1080p or 1440p frame is enlarged to the 2160 reference, so each numeral is a handful of source pixels
    /// and its holes fill in (a 6 or an 8 reads as a 0). Matching against the shapes softened to the same degree stops
    /// that: measured on the labelled frames shrunk to 1080p and 1440p and on testers' own 1080p and 1600p captures, 0.75 at a factor of 1.35 and 1.0 at 2.
    /// </summary>
    public static double SoftnessFor(double sourceFactor) =>
        sourceFactor <= 1.1 ? 0
        : sourceFactor <= 1.35 ? 0.75 * (sourceFactor - 1.1) / 0.25
        : Math.Min(1.0, 0.75 + 0.25 * (sourceFactor - 1.35) / 0.65);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, NumeralShapes> _soft = new();

    /// <summary>These numerals as a softer capture would show them: each shape smoothed by a Gaussian of <paramref name="sigma"/> units (kept per width).</summary>
    public NumeralShapes Blurred(double sigma)
    {
        if (sigma < 0.05) return this;
        return _soft.GetOrAdd((int)Math.Round(sigma * 20), key => Smooth(key / 20.0));
    }

    private NumeralShapes Smooth(double sigma)
    {
        var radius = Math.Max(1, (int)Math.Ceiling(sigma * 3));
        var kernel = new float[2 * radius + 1];
        for (var i = -radius; i <= radius; i++) kernel[i + radius] = (float)Math.Exp(-i * i / (2 * sigma * sigma));
        var sum = kernel.Sum();
        for (var i = 0; i < kernel.Length; i++) kernel[i] /= sum;
        GreyPlane? Soft(GreyPlane? s)
        {
            if (s is null) return null;
            var tmp = new float[s.Data.Length];
            var o = new float[s.Data.Length];
            for (var y = 0; y < s.Height; y++)
                for (var x = 0; x < s.Width; x++)
                {
                    float a = 0;
                    for (var k = -radius; k <= radius; k++) a += kernel[k + radius] * s.Data[y * s.Width + Math.Clamp(x + k, 0, s.Width - 1)];
                    tmp[y * s.Width + x] = a;
                }
            for (var y = 0; y < s.Height; y++)
                for (var x = 0; x < s.Width; x++)
                {
                    float a = 0;
                    for (var k = -radius; k <= radius; k++) a += kernel[k + radius] * tmp[Math.Clamp(y + k, 0, s.Height - 1) * s.Width + x];
                    o[y * s.Width + x] = a;
                }
            return new GreyPlane(s.Width, s.Height, o);
        }
        return new NumeralShapes(Font, Shapes.Select(Soft).ToList(), Counts);
    }

    public void Save(string path)
    {
        using var w = new BinaryWriter(File.Create(path), Encoding.UTF8);
        w.Write(Magic);
        w.Write(Font);
        for (var k = 0; k < 11; k++)
        {
            var s = Shapes[k];
            w.Write(Counts[k]);
            w.Write(s?.Width ?? 0);
            w.Write(s?.Height ?? 0);
            if (s is not null) foreach (var v in s.Data) w.Write(v);
        }
    }

    public static NumeralShapes Load(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path), Encoding.UTF8);
        if (r.ReadString() != Magic) throw new InvalidDataException($"{path}: not a numeral shape file");
        var font = r.ReadString();
        var shapes = new GreyPlane?[11];
        var counts = new int[11];
        for (var k = 0; k < 11; k++)
        {
            counts[k] = r.ReadInt32();
            var w = r.ReadInt32();
            var h = r.ReadInt32();
            if (w == 0) continue;
            var data = new float[w * h];
            for (var i = 0; i < data.Length; i++) data[i] = r.ReadSingle();
            shapes[k] = new GreyPlane(w, h, data);
        }
        return new NumeralShapes(font, shapes, counts);
    }

    /// <summary>Every *.num in a folder, by font name.</summary>
    public static IReadOnlyDictionary<string, NumeralShapes> LoadFolder(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.num").Select(Load).ToDictionary(n => n.Font)
            : new Dictionary<string, NumeralShapes>();

    // The likeness book (for fonts whose numerals do not fall into clusters): each numeral standardised;
    // each pixel weighted by how much the ten numerals differ there (at least a quarter of the mean weight, so a speck
    // still costs), so the oval that 0, 6, 8 and 9 share does not swamp the strokes that tell them apart.
    private float[][] _book = [];
    private double[] _norms = [];
    private float[] _weight = [];
    private double _weightSum;

    private void BuildBook()
    {
        var n = CellW * CellH;
        var stack = new float[10][];
        for (var d = 0; d < 10; d++)
        {
            stack[d] = new float[n];
            if (Shapes[d] is not { } s || s.Width != CellW || s.Height != CellH) continue;
            var z = s.Standardised().Data;
            var len = Math.Sqrt(z.Sum(v => (double)v * v));
            for (var i = 0; i < n; i++) stack[d][i] = (float)(z[i] / Math.Max(1e-6, len));
        }
        var weight = new float[n];
        for (var i = 0; i < n; i++)
        {
            double mean = 0;
            for (var d = 0; d < 10; d++) mean += stack[d][i];
            mean /= 10;
            double spread = 0;
            for (var d = 0; d < 10; d++) spread += (stack[d][i] - mean) * (stack[d][i] - mean);
            weight[i] = (float)Math.Sqrt(spread / 10);
        }
        var avg = weight.Average();
        for (var i = 0; i < n; i++) weight[i] = Math.Max(0.25f, weight[i] / Math.Max(1e-9f, avg));
        _weight = weight;
        _weightSum = weight.Sum(v => (double)v);
        _book = new float[10][];
        _norms = new double[10];
        for (var d = 0; d < 10; d++)
        {
            var t = (float[])stack[d].Clone();
            var m = 0.0;
            for (var i = 0; i < n; i++) m += t[i] * weight[i];
            m /= _weightSum;
            double norm = 0;
            for (var i = 0; i < n; i++)
            {
                t[i] -= (float)m;
                norm += t[i] * t[i] * weight[i];
            }
            _book[d] = t;
            _norms[d] = Math.Sqrt(norm);
        }
    }

    /// <summary>
    /// The likeness of a numeral cell (CellW x CellH, cut at the shapes' size) to each of 0-9: weighted correlation with
    /// each numeral's average. Returns the best digit (or -1 for a flat cell), the ten likenesses and the lead.
    /// </summary>
    public int Nearest(GreyPlane cell, float[] likeness, out float lead)
    {
        Array.Fill(likeness, -2f);
        lead = 0;
        var n = CellW * CellH;
        if (cell.Data.Length != n) return -1;
        double m = 0;
        for (var i = 0; i < n; i++) m += cell.Data[i] * _weight[i];
        m /= _weightSum;
        var p = new double[n];
        double len = 0;
        for (var i = 0; i < n; i++)
        {
            p[i] = cell.Data[i] - m;
            len += p[i] * p[i] * _weight[i];
        }
        len = Math.Sqrt(len);
        if (len < 1e-6) return -1;
        for (var d = 0; d < 10; d++)
        {
            if (_norms[d] < 1e-9) continue;
            double dot = 0;
            for (var i = 0; i < n; i++) dot += p[i] * _weight[i] * _book[d][i];
            likeness[d] = (float)(dot / (len * _norms[d]));
        }
        var top = 0;
        for (var d = 1; d < 10; d++) if (likeness[d] > likeness[top]) top = d;
        var second = -2f;
        for (var d = 0; d < 10; d++) if (d != top && likeness[d] > second) second = likeness[d];
        lead = likeness[top] - second;
        return top;
    }
}
