namespace Mining.Reader.Templates;

/// <summary>
/// One harvested shape: a digit or comma cell, or a tag icon, as a binary mask in reference-height
/// pixels. <see cref="Name"/> is the character ("0".."9", ",") or the icon name ("rock", "heat", "em").
/// </summary>
public sealed class GlyphTemplate
{
    /// <summary>Side of the square every mask is fitted into (aspect kept, centred) before comparing.</summary>
    public const int Size = 32;

    public GlyphTemplate(string name, bool[,] pixels)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(pixels);
        Name = name;
        Pixels = pixels;
        Normalized = Normalize(pixels);
    }

    public string Name { get; }

    /// <summary>[row, column]; true = ink.</summary>
    public bool[,] Pixels { get; }

    internal float[] Normalized { get; }

    /// <summary>
    /// Fits the mask into a <see cref="Size"/> x <see cref="Size"/> square, keeping its aspect and
    /// centring it, as ink coverage (0..1) by area averaging.
    /// </summary>
    internal static float[] Normalize(bool[,] mask)
    {
        var rows = mask.GetLength(0);
        var cols = mask.GetLength(1);
        var output = new float[Size * Size];
        if (rows == 0 || cols == 0) return output;

        var scale = Math.Min((double)Size / rows, (double)Size / cols);
        var w = scale * cols;
        var h = scale * rows;
        var ox = (Size - w) / 2;
        var oy = (Size - h) / 2;

        for (var y = 0; y < Size; y++)
        {
            // Output row y covers source rows [sy0, sy1).
            var sy0 = (y - oy) / scale;
            var sy1 = (y + 1 - oy) / scale;
            for (var x = 0; x < Size; x++)
            {
                var sx0 = (x - ox) / scale;
                var sx1 = (x + 1 - ox) / scale;
                double ink = 0;
                for (var r = Math.Max(0, (int)Math.Floor(sy0)); r < Math.Min(rows, Math.Ceiling(sy1)); r++)
                {
                    var oyr = Math.Min(sy1, r + 1) - Math.Max(sy0, r);
                    if (oyr <= 0) continue;
                    for (var c = Math.Max(0, (int)Math.Floor(sx0)); c < Math.Min(cols, Math.Ceiling(sx1)); c++)
                    {
                        if (!mask[r, c]) continue;
                        var oxc = Math.Min(sx1, c + 1) - Math.Max(sx0, c);
                        if (oxc > 0) ink += oyr * oxc;
                    }
                }
                // The output pixel's area in source pixels is (1 / scale)^2.
                output[y * Size + x] = (float)(ink * scale * scale);
            }
        }
        return Blur(output);
    }

    /// <summary>
    /// A 5x5 binomial blur (sigma about 1 cell, a third of a source pixel at tag size), so a one-pixel
    /// difference in anti-aliasing or stroke width costs little.
    /// </summary>
    private static float[] Blur(float[] src)
    {
        ReadOnlySpan<float> k = [1 / 16f, 4 / 16f, 6 / 16f, 4 / 16f, 1 / 16f];
        var tmp = new float[src.Length];
        var dst = new float[src.Length];
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                float s = 0;
                for (var i = -2; i <= 2; i++)
                {
                    var xx = x + i;
                    if (xx >= 0 && xx < Size) s += k[i + 2] * src[y * Size + xx];
                }
                tmp[y * Size + x] = s;
            }
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                float s = 0;
                for (var i = -2; i <= 2; i++)
                {
                    var yy = y + i;
                    if (yy >= 0 && yy < Size) s += k[i + 2] * tmp[yy * Size + x];
                }
                dst[y * Size + x] = s;
            }
        return dst;
    }

    /// <summary>Largest shift tried, in cells of the fitted square: about one source pixel at tag size.</summary>
    internal const int MaxShift = 2;

    private Shape? _shape;

    /// <summary>The template's matching form, computed on first use (safe when several threads match at once).</summary>
    internal Shape Matching => Volatile.Read(ref _shape) ?? MakeShape();

    private Shape MakeShape()
    {
        Interlocked.CompareExchange(ref _shape, new Shape(Normalized), null); // the first one made wins; all are equal
        return _shape!;
    }

    /// <summary>
    /// The best Pearson correlation (-1..1; 0 when either is flat) of two normalised masks over shifts
    /// of up to <see cref="MaxShift"/> cells each way, so a one-pixel offset in where a glyph sits in
    /// its cell does not count against it. Cells shifted in from outside are empty.
    /// </summary>
    internal static double Similarity(float[] a, float[] b) => Similarity(new Shape(a), new Shape(b));

    /// <summary>
    /// <see cref="Similarity(float[], float[])"/> of two prepared shapes. Bit for bit the original per-shift
    /// computation: every sum is taken in the same order over the same terms, only the terms that were exactly zero
    /// (cells shifted in from outside) are skipped, and the sums that do not depend on the other mask are taken once.
    /// </summary>
    internal static double Similarity(Shape a, Shape b)
    {
        const int n = Size * Size;
        var best = double.NegativeInfinity;
        var k = 0;
        for (var dy = -MaxShift; dy <= MaxShift; dy++)
            for (var dx = -MaxShift; dx <= MaxShift; dx++, k++)
            {
                double sab = 0;
                var (y0, y1, x0, x1) = Overlap(dx, dy);
                for (var y = y0; y < y1; y++)
                {
                    var ra = y * Size;
                    var rb = (y + dy) * Size + dx;
                    for (var x = x0; x < x1; x++)
                        sab += a.Values[ra + x] * b.Values[rb + x];
                }
                double sa = a.Sum, saa = a.SumOfSquares, sb = b.ShiftedSum[k], sbb = b.ShiftedSumOfSquares[k];
                var cov = sab - sa * sb / n;
                var va2 = saa - sa * sa / n;
                var vb2 = sbb - sb * sb / n;
                best = Math.Max(best, va2 <= 1e-12 || vb2 <= 1e-12 ? 0 : cov / Math.Sqrt(va2 * vb2));
            }
        return best;
    }

    /// <summary>
    /// Added to the bound's dot product (not to the correlation) to cover rounding. Both dot products (the exact one in
    /// <see cref="Similarity(Shape, Shape)"/> and the bound's) are sums of at most 1,024 non-negative terms of size at
    /// most 1 (values are ink coverage, 0..1), so each is off from its true value by under about 1,100 x 1,024 x 1.1e-16,
    /// i.e. 1.3e-10, plus about the same for the bound's residual product. 1e-9 covers both with room to spare.
    /// It is added before dividing by the standard deviations, so it scales with 1 / sqrt(va2 * vb2): a nearly flat mask
    /// (a variance just over 1e-12) gets a large slack and is simply scored exactly.
    /// </summary>
    private const double DotSlack = 1e-9;

    /// <summary>
    /// A cheap upper bound on <see cref="Similarity(Shape, Shape)"/>: per shift, the dot product of the probe shifted
    /// and the template is split into its part in the space of block-constant masks (<see cref="Shape.Block"/>-cell
    /// blocks, 64 numbers) and the rest, and the rest is bounded by Cauchy-Schwarz:
    /// &lt;A, b&gt; = &lt;PA, Pb&gt; + &lt;QA, Qb&gt; &lt;= &lt;PA, Pb&gt; + |QA| |Qb|.
    /// <para>
    /// What is guaranteed, as computed in floating point: the returned value is never below the value
    /// <see cref="Similarity(Shape, Shape)"/> returns. Per shift, the bound's dot product plus <see cref="DotSlack"/> is at
    /// least the exact computed dot product (the true values are ordered, and each computed one is within half the slack
    /// of its true value); everything after that (subtracting the same mean product, dividing by the same, identically
    /// computed standard deviations, taking the maximum over shifts) is monotonic under rounding. A flat mask (variance at
    /// most 1e-12) scores exactly 0 and gets the bound 0.
    /// </para>
    /// </summary>
    internal static double UpperBound(Probe a, Shape b)
    {
        const int n = Size * Size;
        const double blockArea = Shape.Block * Shape.Block;
        var best = double.NegativeInfinity;
        for (var k = 0; k < Shifts; k++)
        {
            var blocks = a.ShiftedBlockSums[k];
            double coarse = 0;
            for (var i = 0; i < blocks.Length; i++)
                coarse += blocks[i] * b.BlockSums[i];
            var sab = coarse / blockArea + a.ShiftedResidual[k] * b.Residual + DotSlack;
            double sa = a.Sum, saa = a.SumOfSquares, sb = b.ShiftedSum[k], sbb = b.ShiftedSumOfSquares[k];
            var cov = sab - sa * sb / n;
            var va2 = saa - sa * sa / n;
            var vb2 = sbb - sb * sb / n;
            best = Math.Max(best, va2 <= 1e-12 || vb2 <= 1e-12 ? 0 : cov / Math.Sqrt(va2 * vb2));
        }
        return best;
    }

    /// <summary>Number of shifts tried: (2 <see cref="MaxShift"/> + 1) squared, in the order dy, then dx, from -MaxShift.</summary>
    internal const int Shifts = (2 * MaxShift + 1) * (2 * MaxShift + 1);

    /// <summary>Rows [y0, y1) and columns [x0, x1) of the probe that meet the template moved by (dx, dy).</summary>
    private static (int Y0, int Y1, int X0, int X1) Overlap(int dx, int dy) =>
        (Math.Max(0, -dy), Math.Min(Size, Size - dy), Math.Max(0, -dx), Math.Min(Size, Size - dx));

    /// <summary>A normalised mask prepared for matching: its values, its sums, and per shift the sums of the part that stays inside.</summary>
    internal class Shape
    {
        /// <summary>Side of the blocks the coarse bound works on.</summary>
        internal const int Block = 4;
        private const int Blocks = Size / Block;

        internal Shape(float[] normalized)
        {
            Values = new double[normalized.Length];
            for (var i = 0; i < Values.Length; i++)
            {
                Values[i] = normalized[i];
                Sum += Values[i];
                SumOfSquares += Values[i] * Values[i];
            }

            // As the template: the sums over the cells that the probe meets at each shift, in row order.
            ShiftedSum = new double[Shifts];
            ShiftedSumOfSquares = new double[Shifts];
            var k = 0;
            for (var dy = -MaxShift; dy <= MaxShift; dy++)
                for (var dx = -MaxShift; dx <= MaxShift; dx++, k++)
                {
                    var (y0, y1, x0, x1) = Overlap(dx, dy);
                    for (var y = y0; y < y1; y++)
                        for (var x = x0; x < x1; x++)
                        {
                            var v = Values[(y + dy) * Size + x + dx];
                            ShiftedSum[k] += v;
                            ShiftedSumOfSquares[k] += v * v;
                        }
                }

            (BlockSums, Residual) = Coarse(Values);
        }

        internal double[] Values { get; }
        internal double Sum { get; }
        internal double SumOfSquares { get; }
        internal double[] ShiftedSum { get; }
        internal double[] ShiftedSumOfSquares { get; }

        /// <summary>Sum of each <see cref="Block"/> x <see cref="Block"/> block, row by row.</summary>
        internal double[] BlockSums { get; }

        /// <summary>Length of the mask minus its block means (taken as a sum of squares, so it never cancels).</summary>
        internal double Residual { get; }

        protected static (double[] Sums, double Residual) Coarse(double[] v)
        {
            var sums = new double[Blocks * Blocks];
            for (var y = 0; y < Size; y++)
                for (var x = 0; x < Size; x++)
                    sums[y / Block * Blocks + x / Block] += v[y * Size + x];
            double residual = 0;
            for (var y = 0; y < Size; y++)
                for (var x = 0; x < Size; x++)
                {
                    var d = v[y * Size + x] - sums[y / Block * Blocks + x / Block] / (Block * Block);
                    residual += d * d;
                }
            return (sums, Math.Sqrt(residual));
        }
    }

    /// <summary>A glyph being matched: also, per shift, the coarse form of the probe moved against the template.</summary>
    internal sealed class Probe : Shape
    {
        internal Probe(float[] normalized) : base(normalized)
        {
            ShiftedBlockSums = new double[Shifts][];
            ShiftedResidual = new double[Shifts];
            var moved = new double[Size * Size];
            var k = 0;
            for (var dy = -MaxShift; dy <= MaxShift; dy++)
                for (var dx = -MaxShift; dx <= MaxShift; dx++, k++)
                {
                    // The template cell (y + dy, x + dx) meets probe cell (y, x): the probe moved by (dx, dy), empty outside.
                    Array.Clear(moved);
                    var (y0, y1, x0, x1) = Overlap(dx, dy);
                    for (var y = y0; y < y1; y++)
                        for (var x = x0; x < x1; x++)
                            moved[(y + dy) * Size + x + dx] = Values[y * Size + x];
                    (ShiftedBlockSums[k], ShiftedResidual[k]) = Coarse(moved);
                }
        }

        internal double[][] ShiftedBlockSums { get; }
        internal double[] ShiftedResidual { get; }
    }
}
