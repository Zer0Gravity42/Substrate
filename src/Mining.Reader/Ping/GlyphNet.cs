using System.Buffers.Binary;

namespace Mining.Reader.Ping;

/// <summary>
/// The small convolutional network that names one tag glyph (0-9, the thousands comma, or "other"). It is trained
/// offline from the user's own captures plus renders of the HUD font (<c>ml/glyphnet.py</c>), exported with its batch
/// normalisation folded into the convolutions (<c>ml/export.py</c>), and run here with plain loops: no native runtime.
/// <para>
/// Input: a <see cref="Window"/> x <see cref="Window"/> window of the glyph (0 = plate, 1 = digit, contrast
/// normalised per tag) and three shape numbers (width, height and vertical offset of the glyph's box, in digit
/// heights). Output: softmax over <see cref="Classes"/> classes, index 0-9 = digits, 10 = comma, 11 = other.
/// Three 3x3 convolutions (16, 32, 48 channels, each followed by ReLU and a 2x2 max pool), then a 96 unit hidden
/// layer. About 1.3 million multiply-adds per glyph.
/// </para>
/// File format: "GNET", int32 version 1, then little-endian float32 tensors in order: conv1 w (16,1,3,3) b (16),
/// conv2 w (32,16,3,3) b (32), conv3 w (48,32,3,3) b (48), fc1 w (96,435) b (96), fc2 w (12,96) b (12).
/// </summary>
public sealed class GlyphNet
{
    public const int Window = 24;
    public const int Classes = 12;
    public const int Comma = 10;
    public const int Other = 11;

    private const int C1 = 16, C2 = 32, C3 = 48, Hidden = 96, Flat = C3 * 3 * 3, Extra = 3;
    private static readonly int[] TensorSizes =
    [
        C1 * 1 * 9, C1, C2 * C1 * 9, C2, C3 * C2 * 9, C3, Hidden * (Flat + Extra), Hidden, Classes * Hidden, Classes,
    ];

    private readonly float[] _c1w, _c1b, _c2w, _c2b, _c3w, _c3b, _f1w, _f1b, _f2w, _f2b;

    private GlyphNet(float[][] t)
    {
        (_c1w, _c1b, _c2w, _c2b, _c3w, _c3b, _f1w, _f1b, _f2w, _f2b) = (t[0], t[1], t[2], t[3], t[4], t[5], t[6], t[7], t[8], t[9]);
    }

    /// <summary>Parses the weight file; throws <see cref="InvalidDataException"/> for anything that is not exactly it.</summary>
    public static GlyphNet FromBytes(ReadOnlySpan<byte> data)
    {
        var expected = 8 + TensorSizes.Sum() * 4;
        if (data.Length != expected || data[0] != 'G' || data[1] != 'N' || data[2] != 'E' || data[3] != 'T')
            throw new InvalidDataException($"not a glyph network file (expected {expected} bytes starting GNET, got {data.Length})");
        if (BinaryPrimitives.ReadInt32LittleEndian(data[4..]) != 1)
            throw new InvalidDataException("unsupported glyph network version");
        var t = new float[TensorSizes.Length][];
        var pos = 8;
        for (var i = 0; i < t.Length; i++)
        {
            t[i] = new float[TensorSizes[i]];
            for (var j = 0; j < t[i].Length; j++, pos += 4)
            {
                var v = BinaryPrimitives.ReadSingleLittleEndian(data[pos..]);
                if (!float.IsFinite(v)) throw new InvalidDataException("glyph network holds a non-finite weight");
                t[i][j] = v;
            }
        }
        return new GlyphNet(t);
    }

    /// <summary>Loads the weight file, or null (with the reason) when it is missing or unusable. Never throws.</summary>
    public static GlyphNet? TryLoad(string path, out string? problem)
    {
        try
        {
            if (!File.Exists(path)) { problem = $"no glyph network file at {path}"; return null; }
            problem = null;
            return FromBytes(File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            problem = $"glyph network could not be read: {ex.Message}";
            return null;
        }
    }

    /// <summary>Class probabilities for one glyph. <paramref name="window"/> is Window*Window (row-major), <paramref name="shape"/> three numbers.</summary>
    public float[] Predict(ReadOnlySpan<float> window, ReadOnlySpan<float> shape)
    {
        if (window.Length != Window * Window || shape.Length != Extra) throw new ArgumentException("wrong glyph input size");
        var a = Conv(window, 1, Window, _c1w, _c1b, C1);            // 16 x 24 x 24, ReLU
        var p1 = Pool(a, C1, Window);                                // 16 x 12 x 12
        var b = Conv(p1, C1, Window / 2, _c2w, _c2b, C2);
        var p2 = Pool(b, C2, Window / 2);                            // 32 x 6 x 6
        var c = Conv(p2, C2, Window / 4, _c3w, _c3b, C3);
        var p3 = Pool(c, C3, Window / 4);                            // 48 x 3 x 3
        var x = new float[Flat + Extra];
        p3.CopyTo(x, 0);
        for (var i = 0; i < Extra; i++) x[Flat + i] = shape[i];
        var h = new float[Hidden];
        for (var o = 0; o < Hidden; o++)
        {
            var s = _f1b[o];
            var row = o * (Flat + Extra);
            for (var i = 0; i < x.Length; i++) s += _f1w[row + i] * x[i];
            h[o] = s > 0 ? s : 0;
        }
        var logits = new float[Classes];
        for (var o = 0; o < Classes; o++)
        {
            var s = _f2b[o];
            for (var i = 0; i < Hidden; i++) s += _f2w[o * Hidden + i] * h[i];
            logits[o] = s;
        }
        var max = logits.Max();
        var sum = 0f;
        for (var i = 0; i < Classes; i++) { logits[i] = MathF.Exp(logits[i] - max); sum += logits[i]; }
        for (var i = 0; i < Classes; i++) logits[i] /= sum;
        return logits;
    }

    /// <summary>3x3 convolution, zero padding 1, then ReLU (batch normalisation is folded into the weights).</summary>
    private static float[] Conv(ReadOnlySpan<float> input, int inC, int size, float[] w, float[] b, int outC)
    {
        var o = new float[outC * size * size];
        for (var oc = 0; oc < outC; oc++)
        {
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var s = b[oc];
                    for (var ic = 0; ic < inC; ic++)
                    {
                        var wBase = (oc * inC + ic) * 9;
                        var iBase = ic * size * size;
                        for (var ky = 0; ky < 3; ky++)
                        {
                            var yy = y + ky - 1;
                            if ((uint)yy >= (uint)size) continue;
                            for (var kx = 0; kx < 3; kx++)
                            {
                                var xx = x + kx - 1;
                                if ((uint)xx >= (uint)size) continue;
                                s += w[wBase + ky * 3 + kx] * input[iBase + yy * size + xx];
                            }
                        }
                    }
                    o[(oc * size + y) * size + x] = s > 0 ? s : 0;
                }
            }
        }
        return o;
    }

    private static float[] Pool(float[] input, int channels, int size)
    {
        var half = size / 2;
        var o = new float[channels * half * half];
        for (var c = 0; c < channels; c++)
        {
            for (var y = 0; y < half; y++)
            {
                for (var x = 0; x < half; x++)
                {
                    var i = (c * size + 2 * y) * size + 2 * x;
                    o[(c * half + y) * half + x] = MathF.Max(MathF.Max(input[i], input[i + 1]), MathF.Max(input[i + size], input[i + size + 1]));
                }
            }
        }
        return o;
    }
}
