using System.Numerics;
using Mining.Core.Pipeline;

namespace Mining.Reader.Panel.Shape;

/// <summary>
/// The panel inks : one grey value per pixel, chosen so that one HUD's lettering stands out of the ground.
/// Numbers match the order the notes use.
/// </summary>
public enum PanelInk
{
    /// <summary>Least of R, G, B: white lettering stays white, a blue rock or an orange glow goes dark.</summary>
    Darkest = 0,
    /// <summary>Most of R, G, B.</summary>
    Brightest = 1,
    Green = 2,
    Red = 3,
    /// <summary>Red less blue (stops at 0): the MOLE's orange lettering. Rock is as red as it is blue.</summary>
    RedOverBlue = 4,
    /// <summary>Least less twice the colourfulness: white and nothing coloured (LAMP by day).</summary>
    Whiteness = 5,
    /// <summary>Twice green less red less blue: amber lettering (the Golem).</summary>
    Amber = 6,
    /// <summary>255 less grey: dark lettering on a washed-out ground.</summary>
    Inverted = 7,
}

/// <summary>A single-channel float image (row-major).</summary>
public sealed class GreyPlane
{
    public GreyPlane(int width, int height)
    {
        Width = width;
        Height = height;
        Data = new float[width * height];
    }

    public GreyPlane(int width, int height, float[] data)
    {
        if (data.Length != width * height) throw new ArgumentException("size mismatch", nameof(data));
        Width = width;
        Height = height;
        Data = data;
    }

    public int Width { get; }
    public int Height { get; }
    public float[] Data { get; }

    public float this[int x, int y] => Data[y * Width + x];

    /// <summary>The ink of one pixel (B, G, R bytes).</summary>
    public static float InkOf(PanelInk ink, byte b, byte g, byte r)
    {
        int least = Math.Min(r, Math.Min(g, b)), most = Math.Max(r, Math.Max(g, b));
        return ink switch
        {
            PanelInk.Darkest => least,
            PanelInk.Brightest => most,
            PanelInk.Green => g,
            PanelInk.Red => r,
            PanelInk.RedOverBlue => Math.Max(0, r - b),
            PanelInk.Whiteness => Math.Max(0, 3 * least - 2 * most),
            PanelInk.Amber => Math.Max(0, 2 * g - r - b),
            PanelInk.Inverted => 255f - (0.299f * r + 0.587f * g + 0.114f * b),
            _ => least,
        };
    }

    /// <summary>The ink over a region of a BGRA frame (clipped to it); the plane's (0,0) is the region's corner.</summary>
    public static GreyPlane FromFrame(Frame f, PanelInk ink, int x0, int y0, int w, int h)
    {
        ArgumentNullException.ThrowIfNull(f);
        var plane = new GreyPlane(Math.Max(1, w), Math.Max(1, h));
        var px = f.Bgra;
        void Row(int y)
        {
            var fy = y0 + y;
            if (fy < 0 || fy >= f.Height) return;
            var row = y * w;
            for (var x = 0; x < w; x++)
            {
                var fx = x0 + x;
                if (fx < 0 || fx >= f.Width) continue;
                var i = (fy * f.Width + fx) * 4;
                plane.Data[row + x] = InkOf(ink, px[i], px[i + 1], px[i + 2]);
            }
        }
        // A HUD band's worth (millions of pixels) in rows shared out like a match's; a panel's piece on this thread.
        if ((long)w * h < 200_000)
            for (var y = 0; y < h; y++) Row(y);
        else
            Parallel.For(0, h, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Ncc.Threads) }, () => ReaderThreads.Lowered(),
                (y, _, lowered) => { Row(y); return lowered; }, lowered => lowered.Dispose());
        return plane;
    }

    /// <summary>Shrinks by a whole factor, averaging each block (area resampling).</summary>
    public GreyPlane Shrink(int factor)
    {
        if (factor <= 1) return this;
        var w = Width / factor;
        var h = Height / factor;
        var o = new GreyPlane(Math.Max(1, w), Math.Max(1, h));
        var inv = 1f / (factor * factor);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var s = 0f;
                for (var dy = 0; dy < factor; dy++)
                {
                    var row = (y * factor + dy) * Width + x * factor;
                    for (var dx = 0; dx < factor; dx++) s += Data[row + dx];
                }
                o.Data[y * w + x] = s * inv;
            }
        return o;
    }

    /// <summary>Bilinear sample with the edge repeated.</summary>
    public float Sample(double x, double y)
    {
        x = Math.Clamp(x, 0, Width - 1);
        y = Math.Clamp(y, 0, Height - 1);
        var x0 = (int)x;
        var y0 = (int)y;
        var x1 = Math.Min(x0 + 1, Width - 1);
        var y1 = Math.Min(y0 + 1, Height - 1);
        var fx = (float)(x - x0);
        var fy = (float)(y - y0);
        var a = Data[y0 * Width + x0] + (Data[y0 * Width + x1] - Data[y0 * Width + x0]) * fx;
        var b = Data[y1 * Width + x0] + (Data[y1 * Width + x1] - Data[y1 * Width + x0]) * fx;
        return a + (b - a) * fy;
    }

    /// <summary>
    /// A w x h cut whose pixel (u, v) covers the source square from (x0 + u*step, y0 + v*step), step wide, averaged over
    /// a grid of bilinear samples (area resampling when step &gt; 1). Used both to size a shape (step = 1/scale) and to
    /// cut the screen back to size 1 (step = scale).
    /// </summary>
    public GreyPlane Resample(double x0, double y0, double step, int w, int h)
    {
        var o = new GreyPlane(Math.Max(1, w), Math.Max(1, h));
        var n = Math.Max(1, (int)Math.Ceiling(step - 1e-9));
        var inv = 1f / (n * n);
        for (var v = 0; v < h; v++)
            for (var u = 0; u < w; u++)
            {
                var s = 0f;
                for (var j = 0; j < n; j++)
                    for (var i = 0; i < n; i++)
                        s += Sample(x0 + (u + (i + 0.5) / n) * step - 0.5, y0 + (v + (j + 0.5) / n) * step - 0.5);
                o.Data[v * w + u] = s * inv;
            }
        return o;
    }

    /// <summary>This plane drawn at another size: w x h output pixels over the whole plane.</summary>
    public GreyPlane Sized(int w, int h)
    {
        w = Math.Max(3, w);
        h = Math.Max(3, h);
        var o = new GreyPlane(w, h);
        var sx = (double)Width / w;
        var sy = (double)Height / h;
        var nx = Math.Max(1, (int)Math.Ceiling(sx - 1e-9));
        var ny = Math.Max(1, (int)Math.Ceiling(sy - 1e-9));
        var inv = 1f / (nx * ny);
        for (var v = 0; v < h; v++)
            for (var u = 0; u < w; u++)
            {
                var s = 0f;
                for (var j = 0; j < ny; j++)
                    for (var i = 0; i < nx; i++)
                        s += Sample((u + (i + 0.5) / nx) * sx - 0.5, (v + (j + 0.5) / ny) * sy - 0.5);
                o.Data[v * w + u] = s * inv;
            }
        return o;
    }

    /// <summary>Zero mean, unit standard deviation (a flat plane stays zero).</summary>
    public GreyPlane Standardised()
    {
        var mean = Data.Average();
        var sd = Math.Sqrt(Data.Sum(v => (v - mean) * (v - mean)) / Data.Length);
        var o = new GreyPlane(Width, Height);
        if (sd < 1e-9) return o;
        for (var i = 0; i < Data.Length; i++) o.Data[i] = (float)((Data[i] - mean) / sd);
        return o;
    }
}

/// <summary>A match peak: where the template's top-left lands and its normalised cross-correlation.</summary>
public readonly record struct MatchPeak(double X, double Y, double Score);

/// <summary>
/// Normalised cross-correlation with the mean removed (the "correlation coefficient" match): the template and each window
/// it covers are made zero-mean, and the score is their dot product over the product of their lengths, -1 to 1.
/// Window sums come from integral images; the dot product runs over SIMD lanes, rows in parallel.
/// The rows share at most <see cref="Threads"/> threads, each lowered to the readers' priority (<see cref="ReaderThreads"/>), like the
/// other readers: an unbounded loop at normal priority took every core for half a second on each read, and the overlay
/// and its edit mode stuttered with it (owner, 2026-12-04).
/// </summary>
public static class Ncc
{
    /// <summary>The most threads one match uses.</summary>
    public static int Threads { get; set; } = Ping.TemplatePingReader.DefaultMaxThreads;

    /// <summary>
    /// The match of <paramref name="template"/> at every place inside the window (x0, y0, w, h) of <paramref name="image"/>
    /// (the window clipped to the image). Returns the score map, indexed from the window's (clipped) corner, or null when
    /// the window is smaller than the template.
    /// </summary>
    public static (float[] Map, int Cols, int Rows, int X0, int Y0)? Map(GreyPlane image, GreyPlane template, int x0, int y0, int w, int h)
    {
        var cx0 = Math.Max(0, x0);
        var cy0 = Math.Max(0, y0);
        var cx1 = Math.Min(image.Width, x0 + w);
        var cy1 = Math.Min(image.Height, y0 + h);
        var tw = template.Width;
        var th = template.Height;
        var cols = cx1 - cx0 - tw + 1;
        var rows = cy1 - cy0 - th + 1;
        if (cols <= 0 || rows <= 0) return null;

        // Zero-mean template and its length.
        var n = tw * th;
        var tmean = template.Data.Average();
        var t = new float[n];
        double tss = 0;
        for (var i = 0; i < n; i++)
        {
            t[i] = (float)(template.Data[i] - tmean);
            tss += t[i] * (double)t[i];
        }
        var tlen = Math.Sqrt(tss);
        var map = new float[cols * rows];
        if (tlen < 1e-9) return (map, cols, rows, cx0, cy0);

        // Integral images of the window region (sum and sum of squares).
        var iw = cx1 - cx0;
        var ih = cy1 - cy0;
        var s1 = new double[(iw + 1) * (ih + 1)];
        var s2 = new double[(iw + 1) * (ih + 1)];
        for (var y = 0; y < ih; y++)
        {
            double r1 = 0, r2 = 0;
            var src = (cy0 + y) * image.Width + cx0;
            for (var x = 0; x < iw; x++)
            {
                double v = image.Data[src + x];
                r1 += v;
                r2 += v * v;
                s1[(y + 1) * (iw + 1) + x + 1] = s1[y * (iw + 1) + x + 1] + r1;
                s2[(y + 1) * (iw + 1) + x + 1] = s2[y * (iw + 1) + x + 1] + r2;
            }
        }

        var lanes = Vector<float>.Count;
        var data = image.Data;
        var stride = image.Width;
        Parallel.For(0, rows, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Threads) }, () => ReaderThreads.Lowered(), (ry, _, lowered) =>
        {
            for (var rx = 0; rx < cols; rx++)
            {
                var dot = 0f;
                for (var ty = 0; ty < th; ty++)
                {
                    var src = (cy0 + ry + ty) * stride + cx0 + rx;
                    var trow = ty * tw;
                    var acc = Vector<float>.Zero;
                    var k = 0;
                    for (; k <= tw - lanes; k += lanes)
                        acc += new Vector<float>(data, src + k) * new Vector<float>(t, trow + k);
                    var d = Vector.Dot(acc, Vector<float>.One);
                    for (; k < tw; k++) d += data[src + k] * t[trow + k];
                    dot += d;
                }
                var a = ry * (iw + 1) + rx;
                var b = a + tw;
                var c = (ry + th) * (iw + 1) + rx;
                var e = c + tw;
                var sum = s1[e] - s1[b] - s1[c] + s1[a];
                var sq = s2[e] - s2[b] - s2[c] + s2[a];
                var varI = sq - sum * sum / n;
                map[ry * cols + rx] = varI <= 1e-6 ? 0f : (float)(dot / (Math.Sqrt(varI) * tlen));
            }
            return lowered;
        }, lowered => lowered.Dispose());
        return (map, cols, rows, cx0, cy0);
    }

    /// <summary>The best place in a window, to a fraction of a pixel (a parabola through the peak and its neighbours, each way, at most half a pixel).</summary>
    public static MatchPeak? Peak(GreyPlane image, GreyPlane template, int x0, int y0, int w, int h)
    {
        if (Map(image, template, x0, y0, w, h) is not { } m) return null;
        var best = 0;
        for (var i = 1; i < m.Map.Length; i++)
            if (m.Map[i] > m.Map[best]) best = i;
        var bx = best % m.Cols;
        var by = best / m.Cols;
        var score = m.Map[best];
        static double Offset(double before, double peak, double after)
        {
            var curve = before - 2 * peak + after;
            return Math.Abs(curve) < 1e-9 ? 0 : Math.Clamp((before - after) / (2 * curve), -0.5, 0.5);
        }
        var dx = bx > 0 && bx + 1 < m.Cols ? Offset(m.Map[best - 1], score, m.Map[best + 1]) : 0;
        var dy = by > 0 && by + 1 < m.Rows ? Offset(m.Map[best - m.Cols], score, m.Map[best + m.Cols]) : 0;
        return new MatchPeak(m.X0 + bx + dx, m.Y0 + by + dy, score);
    }
}
