using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Refinery;

/// <summary>
/// A picture for the refinery reader: B, G, R (and A when it is the frame itself) per pixel, with the few image steps the
/// reader takes, each done the way the usual image library does it (area halving, a 256-entry table, a 5x5 box mean,
/// a closing with a rectangle, 8-connected pieces, luma).
/// </summary>
internal sealed class RefineryImage
{
    public int W { get; }
    public int H { get; }
    public byte[] P { get; }

    /// <summary>Bytes per pixel: 4 for a frame's BGRA, 3 otherwise.</summary>
    public int C { get; }

    public RefineryImage(int w, int h, byte[] p, int c)
    {
        W = w;
        H = h;
        P = p;
        C = c;
    }

    public static RefineryImage Of(Frame f) => new(f.Width, f.Height, f.Bgra, 4);

    public Frame AsFrame()
    {
        if (C == 4) return new Frame(W, H, P);
        var bgra = new byte[W * H * 4];
        for (int i = 0, j = 0; i < W * H; i++, j += 3)
        {
            bgra[i * 4] = P[j];
            bgra[i * 4 + 1] = P[j + 1];
            bgra[i * 4 + 2] = P[j + 2];
            bgra[i * 4 + 3] = 255;
        }
        return new Frame(W, H, bgra);
    }

    public int Index(int x, int y) => (y * W + x) * C;

    /// <summary>Half size by area: each pixel the rounded mean of the 2x2 it stands for.</summary>
    public RefineryImage Half()
    {
        int w = (int)Math.Round(W * 0.5, MidpointRounding.AwayFromZero), h = (int)Math.Round(H * 0.5, MidpointRounding.AwayFromZero);
        var p = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            int y0 = Math.Min(2 * y, H - 1), y1 = Math.Min(2 * y + 1, H - 1);
            for (var x = 0; x < w; x++)
            {
                int x0 = Math.Min(2 * x, W - 1), x1 = Math.Min(2 * x + 1, W - 1);
                int a = Index(x0, y0), b = Index(x1, y0), c = Index(x0, y1), d = Index(x1, y1);
                var o = (y * w + x) * 3;
                for (var k = 0; k < 3; k++) p[o + k] = (byte)((P[a + k] + P[b + k] + P[c + k] + P[d + k] + 2) >> 2);
            }
        }
        return new RefineryImage(w, h, p, 3);
    }

    /// <summary>Each colour channel through <paramref name="table"/>; the picture itself when there is none.</summary>
    public RefineryImage Map(byte[]? table)
    {
        if (table is null) return this;
        var p = (byte[])P.Clone();
        for (var i = 0; i < p.Length; i += C)
        {
            p[i] = table[p[i]];
            p[i + 1] = table[p[i + 1]];
            p[i + 2] = table[p[i + 2]];
        }
        return new RefineryImage(W, H, p, C);
    }

    /// <summary>Luma, as the usual BGR-to-grey conversion rounds it.</summary>
    public static int Grey(byte b, byte g, byte r) => (r * 4899 + g * 9617 + b * 1868 + 8192) >> 14;

    /// <summary>The grey of <paramref name="r"/> (inside the picture), row by row.</summary>
    public byte[] Grey(PixelRect r)
    {
        var g = new byte[r.Width * r.Height];
        for (var y = 0; y < r.Height; y++)
            for (var x = 0; x < r.Width; x++)
            {
                var i = Index(r.X + x, r.Y + y);
                g[y * r.Width + x] = (byte)Grey(P[i], P[i + 1], P[i + 2]);
            }
        return g;
    }

    /// <summary>The mean B, G, R over <paramref name="r"/> (inside the picture).</summary>
    public (double B, double G, double R) Mean(PixelRect r)
    {
        double b = 0, g = 0, rr = 0;
        for (var y = r.Y; y < r.Y + r.Height; y++)
            for (var x = r.X; x < r.X + r.Width; x++)
            {
                var i = Index(x, y);
                b += P[i];
                g += P[i + 1];
                rr += P[i + 2];
            }
        double n = Math.Max(1, r.Width * r.Height);
        return (b / n, g / n, rr / n);
    }

    public static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

    /// <summary><paramref name="r"/> cut to a w x h picture; empty (0 wide) when it lies outside.</summary>
    public static PixelRect Clip(PixelRect r, int w, int h)
    {
        int x0 = Math.Max(0, r.X), y0 = Math.Max(0, r.Y), x1 = Math.Min(w, r.X + r.Width), y1 = Math.Min(h, r.Y + r.Height);
        return x1 <= x0 || y1 <= y0 ? new PixelRect(0, 0, 0, 0) : new PixelRect(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>The 5x5 mean of a w x h plane, edges mirrored without repeating the edge, rounded.</summary>
    public static byte[] Blur5(byte[] v, int w, int h)
    {
        static int Mirror(int i, int n) => n == 1 ? 0 : i < 0 ? -i : i >= n ? 2 * n - 2 - i : i;
        var across = new int[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var s = 0;
                for (var d = -2; d <= 2; d++) s += v[y * w + Mirror(x + d, w)];
                across[y * w + x] = s;
            }
        var o = new byte[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var s = 0;
                for (var d = -2; d <= 2; d++) s += across[Mirror(y + d, h) * w + x];
                o[y * w + x] = (byte)((s + 12) / 25);
            }
        return o;
    }

    /// <summary>The largest (dilate) or smallest (erode) over a kw x kh rectangle; the picture's edge adds nothing.</summary>
    public static byte[] Spread(byte[] m, int w, int h, int kw, int kh, bool dilate)
    {
        var t = new byte[w * h];
        int ax = kw / 2, ay = kh / 2;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                int best = dilate ? 0 : 255;
                for (int xx = Math.Max(0, x - ax), e = Math.Min(w - 1, x - ax + kw - 1); xx <= e; xx++)
                    best = dilate ? Math.Max(best, m[y * w + xx]) : Math.Min(best, m[y * w + xx]);
                t[y * w + x] = (byte)best;
            }
        var o = new byte[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                int best = dilate ? 0 : 255;
                for (int yy = Math.Max(0, y - ay), e = Math.Min(h - 1, y - ay + kh - 1); yy <= e; yy++)
                    best = dilate ? Math.Max(best, t[yy * w + x]) : Math.Min(best, t[yy * w + x]);
                o[y * w + x] = (byte)best;
            }
        return o;
    }

    public static byte[] Close(byte[] m, int w, int h, int kw, int kh) => Spread(Spread(m, w, h, kw, kh, true), w, h, kw, kh, false);

    /// <summary>The 8-connected pieces of what is not 0: bounds and pixel count each.</summary>
    public static List<(int X, int Y, int W, int H, int Area)> Pieces(byte[] m, int w, int h)
    {
        var seen = new bool[w * h];
        var pieces = new List<(int, int, int, int, int)>();
        var stack = new Stack<int>();
        for (var start = 0; start < m.Length; start++)
        {
            if (m[start] == 0 || seen[start]) continue;
            seen[start] = true;
            stack.Push(start);
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1, area = 0;
            while (stack.Count > 0)
            {
                var i = stack.Pop();
                int x = i % w, y = i / w;
                area++;
                x0 = Math.Min(x0, x);
                x1 = Math.Max(x1, x);
                y0 = Math.Min(y0, y);
                y1 = Math.Max(y1, y);
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        var j = ny * w + nx;
                        if (m[j] == 0 || seen[j]) continue;
                        seen[j] = true;
                        stack.Push(j);
                    }
            }
            pieces.Add((x0, y0, x1 - x0 + 1, y1 - y0 + 1, area));
        }
        return pieces;
    }
}
