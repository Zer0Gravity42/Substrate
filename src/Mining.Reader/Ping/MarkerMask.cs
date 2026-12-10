namespace Mining.Reader.Ping;

/// <summary>
/// Which pixels of a frame are small, sharp, bright shapes standing out from their own neighbourhood: the digits of a
/// ping tag, in whatever colour the ship's HUD happens to be. The level is learnt from the frame, never fixed.
/// <para>
/// A top-hat (the plane minus its opening by a square larger than any glyph) keeps what is brighter than the
/// <see cref="Kernel"/>-pixel square round it, and the cut between the digits and everything else is learnt (Otsu) from
/// the result. The plane is the whiteness of a pixel, the weakest of its three channels: digits are white-ish in every
/// HUD colour (cyan-white on orange, lavender-white on indigo, cyan on teal) while the plate behind them has little
/// of at least one channel. A fixed "light and barely tinted" rule fails as soon as a HUD tints its digits further.
/// </para>
/// </summary>
internal static class MarkerMask
{
    /// <summary>The square the opening uses: wider and taller than any digit (at most <see cref="PingTagFinder.MaxDigitHeight"/> px at the 2160 px reference).</summary>
    public const int Kernel = 51;

    /// <summary>A cut learnt below this is noise: the frame holds nothing to separate (an empty view), so this is the cut instead.</summary>
    public const int Floor = 25;

    /// <summary>The weakest channel of every pixel of a BGRA frame.</summary>
    public static byte[] Whiteness(byte[] bgra, int width, int height)
    {
        var plane = new byte[width * height];
        Parallel.For(0, height, y =>
        {
            var o = y * width;
            for (var x = 0; x < width; x++)
            {
                var i = (o + x) * 4;
                byte b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
                plane[o + x] = Math.Min(b, Math.Min(g, r));
            }
        });
        return plane;
    }

    /// <summary>The plane minus its opening by a <paramref name="kernel"/> px square: what is brighter than that square's surroundings.</summary>
    public static byte[] TopHat(byte[] plane, int width, int height, int kernel = Kernel)
    {
        var eroded = Extreme(plane, width, height, kernel, max: false);
        var opened = Extreme(eroded, width, height, kernel, max: true);
        var result = new byte[plane.Length];
        Parallel.For(0, height, y =>
        {
            var o = y * width;
            for (var x = 0; x < width; x++)
                result[o + x] = (byte)Math.Max(0, plane[o + x] - opened[o + x]);
        });
        return result;
    }

    /// <summary>The Otsu level of the plane (the cut that best splits its histogram in two), as OpenCV counts it: a pixel above it is bright.</summary>
    public static int OtsuLevel(byte[] plane)
    {
        var histogram = new long[256];
        foreach (var v in plane) histogram[v]++;
        return OtsuLevel(histogram);
    }

    /// <summary>The Otsu level of a 256-bin histogram.</summary>
    public static int OtsuLevel(long[] histogram)
    {
        double total = histogram.Sum(), sum = 0;
        for (var i = 0; i < 256; i++) sum += i * (double)histogram[i];
        double sumBelow = 0, weightBelow = 0, best = -1;
        var level = 0;
        for (var t = 0; t < 256; t++)
        {
            weightBelow += histogram[t];
            if (weightBelow == 0) continue;
            var weightAbove = total - weightBelow;
            if (weightAbove == 0) break;
            sumBelow += t * (double)histogram[t];
            var meanBelow = sumBelow / weightBelow;
            var meanAbove = (sum - sumBelow) / weightAbove;
            var between = weightBelow * weightAbove * (meanBelow - meanAbove) * (meanBelow - meanAbove);
            if (between > best) { best = between; level = t; }
        }
        return level;
    }

    /// <summary>The mask of the bright small shapes of a BGRA frame: its whiteness top-hat, cut at the learnt level (at least <see cref="Floor"/>).</summary>
    public static bool[] Build(byte[] bgra, int width, int height, out byte[] tophat)
    {
        tophat = TopHat(Whiteness(bgra, width, height), width, height);
        var level = OtsuLevel(tophat);
        var mask = new bool[tophat.Length];
        if (level < Floor)
        {
            for (var i = 0; i < mask.Length; i++) mask[i] = tophat[i] >= Floor;
        }
        else
        {
            for (var i = 0; i < mask.Length; i++) mask[i] = tophat[i] > level;
        }
        return mask;
    }

    /// <summary>
    /// The smallest (or largest) value in the <paramref name="k"/> x <paramref name="k"/> square round every pixel; the border
    /// counts as neutral (it never lowers a minimum or raises a maximum). Two passes of a sliding window (van Herk), each
    /// three comparisons a pixel whatever the window, on several threads.
    /// </summary>
    internal static byte[] Extreme(byte[] plane, int width, int height, int k, bool max)
    {
        var across = new byte[plane.Length];
        Parallel.For(0, height, () => (Prefix: new byte[width + 2 * k], Suffix: new byte[width + 2 * k]), (y, _, buffers) =>
        {
            Window(plane.AsSpan(y * width, width), across.AsSpan(y * width, width), k, max, buffers.Prefix, buffers.Suffix);
            return buffers;
        }, _ => { });

        // Down the columns: the same window, taken over whole rows so the memory is read in order.
        var result = new byte[plane.Length];
        var neutral = max ? (byte)0 : (byte)255;
        var radius = k / 2;
        var chunk = 256;
        Parallel.For(0, (width + chunk - 1) / chunk, c =>
        {
            var x0 = c * chunk;
            var x1 = Math.Min(width, x0 + chunk);
            var span = x1 - x0;
            var padded = height + 2 * k;
            var prefix = new byte[padded * span];
            var suffix = new byte[padded * span];
            // padded row p is source row p - k (k rows of border above and below)
            byte Pad(int row, int x) { var s = row - k; return s < 0 || s >= height ? neutral : across[s * width + x]; }
            for (var row = 0; row < padded; row++)
            {
                var start = row % k == 0;
                for (var x = x0; x < x1; x++)
                {
                    var v = Pad(row, x);
                    var previous = start ? v : prefix[(row - 1) * span + x - x0];
                    prefix[row * span + x - x0] = max ? Math.Max(previous, v) : Math.Min(previous, v);
                }
            }
            for (var row = padded - 1; row >= 0; row--)
            {
                var end = row % k == k - 1 || row == padded - 1;
                for (var x = x0; x < x1; x++)
                {
                    var v = Pad(row, x);
                    var next = end ? v : suffix[(row + 1) * span + x - x0];
                    suffix[row * span + x - x0] = max ? Math.Max(next, v) : Math.Min(next, v);
                }
            }
            // the window of source rows y-radius .. y+radius starts at padded row y-radius+k
            for (var y = 0; y < height; y++)
            {
                var from = y - radius + k;
                var to = from + k - 1;
                for (var x = x0; x < x1; x++)
                {
                    var a = suffix[from * span + x - x0];
                    var b = prefix[to * span + x - x0];
                    result[y * width + x] = max ? Math.Max(a, b) : Math.Min(a, b);
                }
            }
        });
        return result;
    }

    private static byte At(ReadOnlySpan<byte> line, int i, byte neutral) => i < 0 || i >= line.Length ? neutral : line[i];

    /// <summary>One line of the sliding window: out[i] is the extreme of in[i-k/2 .. i+k/2], the ends counting as neutral.</summary>
    private static void Window(ReadOnlySpan<byte> line, Span<byte> output, int k, bool max, byte[] prefix, byte[] suffix)
    {
        var n = line.Length;
        var radius = k / 2;
        var neutral = max ? (byte)0 : (byte)255;
        var padded = n + 2 * k;
        for (var p = 0; p < padded; p++)
        {
            var v = At(line, p - k, neutral);
            var previous = p % k == 0 ? v : prefix[p - 1];
            prefix[p] = max ? Math.Max(previous, v) : Math.Min(previous, v);
        }
        for (var p = padded - 1; p >= 0; p--)
        {
            var v = At(line, p - k, neutral);
            var next = p % k == k - 1 || p == padded - 1 ? v : suffix[p + 1];
            suffix[p] = max ? Math.Max(next, v) : Math.Min(next, v);
        }
        for (var i = 0; i < n; i++)
        {
            var from = i - radius + k;
            var a = suffix[from];
            var b = prefix[from + k - 1];
            output[i] = max ? Math.Max(a, b) : Math.Min(a, b);
        }
    }
}
