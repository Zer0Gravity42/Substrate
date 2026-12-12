using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Text;

/// <summary>
/// A neural line recogniser: reads one line of text from a box of the frame, whatever the font, the glow or the colour.
/// It does not find text; the panel locator says where the fields are and this says what they read.
/// <para>
/// The model is the recognition half of PaddleOCR (PP-OCRv4, ch_PP-OCRv4_rec, Apache-2.0) in ONNX form with its input
/// fixed to 1 x 3 x 48 x 320, plus its character list (one per line). Input: the box resized to 48 high keeping its
/// aspect (at most 320 wide), BGR, scaled to -1..1, the rest of the 320 left at 0. Output: per time step a softmax over
/// blank + the characters + space; read greedily (CTC: repeats and blanks dropped). Only printable ASCII is kept: the
/// HUD writes nothing else.
/// </para>
/// </summary>
public sealed class LineTextModel : IDisposable
{
    public const int InputHeight = 48;
    public const int InputWidth = 320;
    public const string ModelFile = "textline.onnx";
    public const string KeysFile = "textline_keys.txt";

    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly string[] _chars;

    private LineTextModel(InferenceSession session, string[] chars)
    {
        _session = session;
        _inputName = session.InputMetadata.Keys.First();
        _chars = chars;
    }

    /// <summary>The model in <paramref name="folder"/>, or null with <paramref name="warning"/> saying why not.</summary>
    public static LineTextModel? TryLoad(string folder, out string? warning)
    {
        warning = null;
        var model = Path.Combine(folder, ModelFile);
        var keys = Path.Combine(folder, KeysFile);
        if (!File.Exists(model) || !File.Exists(keys))
        {
            warning = $"line reader model missing ({model})";
            return null;
        }
        try
        {
            var options = new SessionOptions { IntraOpNumThreads = 1, ExecutionMode = ExecutionMode.ORT_SEQUENTIAL };
            var session = new InferenceSession(model, options);
            return new LineTextModel(session, Characters(File.ReadAllLines(keys)));
        }
        catch (Exception e) when (e is OnnxRuntimeException or IOException or InvalidOperationException or DllNotFoundException)
        {
            warning = $"line reader model could not load: {e.Message}";
            return null;
        }
    }

    /// <summary>The model's classes: blank, then each key line, then space.</summary>
    internal static string[] Characters(IReadOnlyList<string> keyLines)
    {
        var keys = keyLines.Count > 0 && keyLines[^1].Length == 0 ? keyLines.Take(keyLines.Count - 1) : keyLines;
        return ["", .. keys, " "];
    }

    /// <summary>
    /// The text in <paramref name="region"/> of <paramref name="f"/> (clipped to the frame) and the least certainty of
    /// its characters (0 for nothing read). Never throws: on any failure, empty.
    /// </summary>
    public (string Text, double Least) Read(Frame f, PixelRect region, double stretch = 1.0)
    {
        var (text, least, _) = ReadLine(f, region, stretch);
        return (text, least);
    }

    /// <summary>Like <see cref="Read"/>, with the mean certainty of the characters kept as well (0 for nothing read).</summary>
    public (string Text, double Least, double Mean) ReadLine(Frame f, PixelRect region, double stretch = 1.0)
    {
        ArgumentNullException.ThrowIfNull(f);
        var x0 = Math.Max(0, region.X);
        var y0 = Math.Max(0, region.Y);
        var x1 = Math.Min(f.Width, region.X + region.Width);
        var y1 = Math.Min(f.Height, region.Y + region.Height);
        if (x1 - x0 < 2 || y1 - y0 < 2) return ("", 0, 0);
        try
        {
            var input = Prepare(f, x0, y0, x1 - x0, y1 - y0, stretch);
            using var results = _session.Run([NamedOnnxValue.CreateFromTensor(_inputName, input)]);
            var output = results.First().AsTensor<float>();
            var dims = output.Dimensions;
            return DecodeLine(output.ToArray(), dims[1], dims[2], _chars);
        }
        catch (Exception e) when (e is OnnxRuntimeException or InvalidOperationException or ArgumentException)
        {
            return ("", 0, 0);
        }
    }

    /// <summary>
    /// The crop resized to 48 high (bilinear), <paramref name="stretch"/> times wider than its aspect, BGR scaled to -1..1,
    /// padded with 0 to 320 wide.
    /// </summary>
    internal static DenseTensor<float> Prepare(Frame f, int x, int y, int w, int h, double stretch = 1.0)
    {
        var nw = Math.Clamp((int)Math.Ceiling(InputHeight * stretch * w / h), 1, InputWidth);
        var t = new DenseTensor<float>([1, 3, InputHeight, InputWidth]);
        var px = f.Bgra;
        for (var oy = 0; oy < InputHeight; oy++)
        {
            var sy = Math.Clamp((oy + 0.5) * h / InputHeight - 0.5, 0, h - 1);
            var iy = (int)sy;
            var fy = sy - iy;
            var iy1 = Math.Min(iy + 1, h - 1);
            for (var ox = 0; ox < nw; ox++)
            {
                var sx = Math.Clamp((ox + 0.5) * w / nw - 0.5, 0, w - 1);
                var ix = (int)sx;
                var fx = sx - ix;
                var ix1 = Math.Min(ix + 1, w - 1);
                for (var c = 0; c < 3; c++) // B, G, R: the frame's order and the model's
                {
                    double P(int yy, int xx) => px[((y + yy) * f.Width + x + xx) * 4 + c];
                    var v = (P(iy, ix) * (1 - fx) + P(iy, ix1) * fx) * (1 - fy) + (P(iy1, ix) * (1 - fx) + P(iy1, ix1) * fx) * fy;
                    t[0, c, oy, ox] = (float)(v / 255.0 - 0.5) / 0.5f;
                }
            }
        }
        return t;
    }

    /// <summary>Greedy CTC over <paramref name="steps"/> x <paramref name="classes"/> softmax scores; printable ASCII only.</summary>
    internal static (string Text, double Least) Decode(ReadOnlySpan<float> scores, int steps, int classes, IReadOnlyList<string> chars)
    {
        var (text, least, _) = DecodeLine(scores, steps, classes, chars);
        return (text, least);
    }

    /// <summary>
    /// <see cref="Decode"/> with the mean certainty of the characters kept. The full-width comma and full stop of the
    /// model's alphabet are kept as their plain forms.
    /// </summary>
    internal static (string Text, double Least, double Mean) DecodeLine(ReadOnlySpan<float> scores, int steps, int classes, IReadOnlyList<string> chars)
    {
        var text = new System.Text.StringBuilder();
        var least = 1.0;
        var sum = 0.0;
        var kept = 0;
        var any = false;
        var previous = 0;
        for (var s = 0; s < steps; s++)
        {
            var row = scores.Slice(s * classes, classes);
            var best = 0;
            for (var k = 1; k < classes; k++)
                if (row[k] > row[best]) best = k;
            if (best != 0 && best != previous && best < chars.Count)
            {
                var ch = chars[best] switch { "\uFF0C" => ",", "\uFF0E" => ".", var c => c };
                if (ch.Length == 1 && ch[0] is >= ' ' and <= '~')
                {
                    text.Append(ch);
                    least = Math.Min(least, row[best]);
                    sum += row[best];
                    kept++;
                    any = true;
                }
            }
            previous = best;
        }
        return (text.ToString().Trim(), any ? least : 0, kept > 0 ? sum / kept : 0);
    }

    /// <summary>
    /// Like <see cref="ReadLine"/>, the crop prepared as the reference line reader prepares it: resized to 48 high by cubic
    /// interpolation (a = -0.75, edges repeated, rounded to bytes), as wide as its aspect rounded to the nearest pixel.
    /// </summary>
    public (string Text, double Least, double Mean) ReadLineCubic(Frame f, PixelRect region)
    {
        ArgumentNullException.ThrowIfNull(f);
        var x0 = Math.Max(0, region.X);
        var y0 = Math.Max(0, region.Y);
        var x1 = Math.Min(f.Width, region.X + region.Width);
        var y1 = Math.Min(f.Height, region.Y + region.Height);
        if (x1 - x0 < 2 || y1 - y0 < 2) return ("", 0, 0);
        try
        {
            var input = PrepareCubic(f, x0, y0, x1 - x0, y1 - y0);
            using var results = _session.Run([NamedOnnxValue.CreateFromTensor(_inputName, input)]);
            var output = results.First().AsTensor<float>();
            var dims = output.Dimensions;
            return DecodeLine(output.ToArray(), dims[1], dims[2], _chars);
        }
        catch (Exception e) when (e is OnnxRuntimeException or InvalidOperationException or ArgumentException)
        {
            return ("", 0, 0);
        }
    }

    /// <summary>The cubic weights of the usual image library (a = -0.75) for a fraction t.</summary>
    private static void CubicWeights(double t, Span<double> w)
    {
        const double a = -0.75;
        w[0] = ((a * (t + 1) - 5 * a) * (t + 1) + 8 * a) * (t + 1) - 4 * a;
        w[1] = ((a + 2) * t - (a + 3)) * t * t + 1;
        w[2] = ((a + 2) * (1 - t) - (a + 3)) * (1 - t) * (1 - t) + 1;
        w[3] = 1 - w[0] - w[1] - w[2];
    }

    internal static DenseTensor<float> PrepareCubic(Frame f, int x, int y, int w, int h)
    {
        var nw = Math.Clamp((int)Math.Round(w * (double)InputHeight / h, MidpointRounding.AwayFromZero), 1, InputWidth);
        var t = new DenseTensor<float>([1, 3, InputHeight, InputWidth]);
        var px = f.Bgra;
        Span<double> wy = stackalloc double[4];
        Span<double> wx = stackalloc double[4];
        double sxScale = (double)w / nw, syScale = (double)h / InputHeight;
        for (var oy = 0; oy < InputHeight; oy++)
        {
            var fy = (oy + 0.5) * syScale - 0.5;
            var iy = (int)Math.Floor(fy);
            CubicWeights(fy - iy, wy);
            for (var ox = 0; ox < nw; ox++)
            {
                var fx = (ox + 0.5) * sxScale - 0.5;
                var ix = (int)Math.Floor(fx);
                CubicWeights(fx - ix, wx);
                for (var c = 0; c < 3; c++)
                {
                    double v = 0;
                    for (var j = 0; j < 4; j++)
                    {
                        var yy = Math.Clamp(iy - 1 + j, 0, h - 1);
                        double row = 0;
                        for (var i = 0; i < 4; i++)
                        {
                            var xx = Math.Clamp(ix - 1 + i, 0, w - 1);
                            row += wx[i] * px[((y + yy) * f.Width + x + xx) * 4 + c];
                        }
                        v += wy[j] * row;
                    }
                    var b = Math.Clamp(Math.Round(v, MidpointRounding.ToEven), 0, 255);
                    t[0, c, oy, ox] = (float)(b / 127.5 - 1.0);
                }
            }
        }
        return t;
    }

    public void Dispose() => _session.Dispose();
}
