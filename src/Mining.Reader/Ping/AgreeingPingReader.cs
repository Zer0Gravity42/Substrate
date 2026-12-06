using System.Globalization;
using System.Text;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Ping;

/// <summary>
/// Two independent readers per ping number. Reader A is the template reader (<c>templates</c>: font-synthesised
/// templates unioned with harvested ones, all its v1 rules in force: rock icon, ship rule, glyph floor and margin,
/// thousands format). Reader B is OCR (<see cref="ITextReader"/>) on the tag's text, which does not depend on the HUD
/// font. A Number is returned only when A's reading is a Number and B's digits on <see cref="PingReading.TextBounds"/>
/// equal it exactly: commas and spaces are ignored, anything else (another digit, a missing or extra digit, a letter, a
/// full stop) is a disagreement. Otherwise the tag is Unclear with a <see cref="PingReading.Reason"/>:
/// <see cref="ReadersDisagree"/>, <see cref="OcrEmpty"/> or <see cref="OcrUnavailable"/>. Ship and Unclear readings
/// pass through unchanged, and OCR is never asked about them: OCR alone never makes a number.
/// <para>
/// Uniqueness gate (<c>keepUniquenessGate</c>): the v1 interim check
/// (<see cref="TemplatePingReader.HasValidUntrainedAlternative"/>) over <c>untrainedDigits</c>, the digits that have
/// no harvested template (whose only templates are synthetic). With the gate on, an agreed number that has a valid
/// untrained-digit alternative stays Unclear (<see cref="TemplatePingReader.PossibleUntrainedDigit"/>); with it off,
/// agreement alone decides. With no untrained digits the gate changes nothing.
/// </para>
/// <para>
/// OCR unavailable (<see cref="ITextReader.Available"/> false): with the gate off, every number is Unclear
/// (<see cref="OcrUnavailable"/>). With the gate on, a number is kept only when v1 could have read it: none of its
/// digits is an untrained one (v1 has no template for it; the synthetic templates must not read it alone) and the
/// uniqueness check passes. Residual difference from v1: a trained-digit glyph the synthetic templates read
/// differently from the harvested ones alone. For exact v1 behaviour without OCR, use a harvested-only
/// <see cref="TemplatePingReader"/> instead of this reader (OCR availability is known when the readers are built). A recogniser that is available but
/// returns nothing (a timeout breaker, a blank crop) is <see cref="OcrEmpty"/>, never an accept.
/// </para>
/// <para>
/// The two-agreeing-reads rule (<see cref="ReadConfirmer"/>), PanelValidator and the ore vocabulary act downstream as
/// before. Wrap this in <see cref="Frames.ScaleAwarePingReader"/>: it reads the 2160-reference frame.
/// </para>
/// </summary>
public sealed class AgreeingPingReader : IPingReader
{
    /// <summary>Reason: OCR read text on the tag that is not the template reader's number.</summary>
    public const string ReadersDisagree = "readers disagree";

    /// <summary>Reason: OCR read nothing on the tag (or the reading has no text region to read).</summary>
    public const string OcrEmpty = "ocr empty";

    /// <summary>Reason: OCR is not available and the uniqueness gate is off.</summary>
    public const string OcrUnavailable = "ocr unavailable";

    /// <summary>Margins of the OCR crop around the tag text, in reference pixels (the font spike's crop: 4 left, top and right, 2 below).</summary>
    public const int MarginLeft = 4, MarginTop = 4, MarginRight = 4, MarginBottom = 2;

    private readonly IPingReader _templates;
    private readonly ITextReader _ocr;
    private readonly bool _gate;
    private readonly char[] _untrained;
    private readonly OreCatalog _catalog;

    /// <param name="templates">Reader A, the template ping reader (normally a <see cref="TemplatePingReader"/>).</param>
    /// <param name="ocr">Reader B.</param>
    /// <param name="keepUniquenessGate">Keep the v1 interim uniqueness check on agreed numbers (see the class remarks).</param>
    /// <param name="untrainedDigits">Digits with no harvested template, for the uniqueness check; none by default.</param>
    /// <param name="catalog">The ore catalog for the uniqueness check; <see cref="OreCatalog.Default"/> by default.</param>
    public AgreeingPingReader(IPingReader templates, ITextReader ocr, bool keepUniquenessGate,
        IReadOnlyCollection<char> untrainedDigits, OreCatalog? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(templates);
        ArgumentNullException.ThrowIfNull(ocr);
        _templates = templates;
        _ocr = ocr;
        _gate = keepUniquenessGate;
        ArgumentNullException.ThrowIfNull(untrainedDigits);
        _untrained = untrainedDigits.Where(char.IsAsciiDigit).Distinct().ToArray();
        _catalog = catalog ?? OreCatalog.Default;
    }

    public IReadOnlyList<PingReading> Read(Frame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var reads = _templates.Read(f);
        var result = new List<PingReading>(reads.Count);
        foreach (var r in reads)
            result.Add(r.Kind == PingReadKind.Number ? Check(f, r) : r);
        return result;
    }

    private PingReading Check(Frame f, PingReading r)
    {
        if (r.Number is not int n || n <= 0) return Refuse(r, ReadersDisagree);

        if (!_ocr.Available)
            return !_gate || HasUntrainedDigit(n) ? Refuse(r, OcrUnavailable) : GatePasses(n) ? r : Refuse(r, TemplatePingReader.PossibleUntrainedDigit);

        if (r.TextBounds is not { } text) return Refuse(r, OcrEmpty);
        var digits = ReadDigits(_ocr, f, text, r.Bounds);
        if (digits == "") return Refuse(r, OcrEmpty);
        if (digits != n.ToString(CultureInfo.InvariantCulture)) return Refuse(r, ReadersDisagree);
        if (_gate && !GatePasses(n)) return Refuse(r, TemplatePingReader.PossibleUntrainedDigit);
        return r;
    }

    private bool GatePasses(int n) => !TemplatePingReader.HasValidUntrainedAlternative(n, _untrained, _catalog);

    private static PingReading Refuse(PingReading r, string reason) =>
        r with { Kind = PingReadKind.Unclear, Number = null, Reason = reason };

    /// <summary>
    /// The digits OCR read, in reading order (top to bottom, then left to right), with commas and white space removed:
    /// "" when it read nothing, null when it read anything else (a letter, a full stop, a sign).
    /// </summary>
    public static string? OcrDigits(IReadOnlyList<OcrLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var sb = new StringBuilder();
        foreach (var line in lines.OrderBy(l => l.Bounds.Y).ThenBy(l => l.Bounds.X))
        {
            foreach (var c in line.Text)
            {
                if (c == ',' || char.IsWhiteSpace(c)) continue;
                if (!char.IsAsciiDigit(c)) return null;
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    /// <summary>The OCR crop for a tag's text: the text with <see cref="MarginLeft"/> etc. around it (less than the icon gap on the left).</summary>
    public static PixelRect OcrRegion(PixelRect text) =>
        new(text.X - MarginLeft, text.Y - MarginTop, text.Width + MarginLeft + MarginRight, text.Height + MarginTop + MarginBottom);

    /// <summary>
    /// What OCR reads for a tag: <see cref="OcrRegion(PixelRect)"/> around the text, cut from the frame, with every pixel
    /// outside the tag's own box (<see cref="PingReading.Bounds"/>) painted the tag's background colour (the per-channel
    /// median of the box's outer ring). Content beside the tag can never reach OCR, whatever the ladder step that found
    /// it, while the text keeps its margin (cutting the crop at the box edge, which ends at the last digit, left OCR
    /// reading nothing on two Argo tags). Null when the region misses the frame.
    /// </summary>
    public static Frame? OcrCrop(Frame f, PixelRect text, PixelRect tag)
    {
        ArgumentNullException.ThrowIfNull(f);
        var r = OcrRegion(text);
        var x0 = Math.Max(0, r.X);
        var y0 = Math.Max(0, r.Y);
        var x1 = Math.Min(f.Width, r.X + r.Width);
        var y1 = Math.Min(f.Height, r.Y + r.Height);
        if (x1 <= x0 || y1 <= y0) return null;

        var fill = RingMedian(f, tag);
        int w = x1 - x0, h = y1 - y0;
        var bgra = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                int fx = x0 + x, fy = y0 + y, o = (y * w + x) * 4;
                var inside = fx >= tag.X && fx < tag.X + tag.Width && fy >= tag.Y && fy < tag.Y + tag.Height;
                if (inside)
                    Array.Copy(f.Bgra, (fy * f.Width + fx) * 4, bgra, o, 4);
                else
                    (bgra[o], bgra[o + 1], bgra[o + 2], bgra[o + 3]) = (fill[0], fill[1], fill[2], 255);
            }
        }
        return new Frame(w, h, bgra);
    }

    /// <summary>Per-channel median (B, G, R) of the pixels on the rectangle's outline, clipped to the frame; black if none.</summary>
    private static byte[] RingMedian(Frame f, PixelRect rect)
    {
        var x0 = Math.Max(0, rect.X);
        var y0 = Math.Max(0, rect.Y);
        var x1 = Math.Min(f.Width, rect.X + rect.Width) - 1;
        var y1 = Math.Min(f.Height, rect.Y + rect.Height) - 1;
        var ring = new List<int>();
        for (var x = x0; x <= x1; x++) { ring.Add(y0 * f.Width + x); if (y1 != y0) ring.Add(y1 * f.Width + x); }
        for (var y = y0 + 1; y < y1; y++) { ring.Add(y * f.Width + x0); if (x1 != x0) ring.Add(y * f.Width + x1); }
        var result = new byte[3];
        if (x1 < x0 || y1 < y0 || ring.Count == 0) return result;
        var channel = new byte[ring.Count];
        for (var c = 0; c < 3; c++)
        {
            for (var i = 0; i < ring.Count; i++) channel[i] = f.Bgra[ring[i] * 4 + c];
            Array.Sort(channel);
            result[c] = channel[channel.Length / 2];
        }
        return result;
    }

    /// <summary>OCR's digits for a tag reading (see <see cref="OcrCrop"/>); "" when there is nothing to read.</summary>
    public static string? ReadDigits(ITextReader ocr, Frame f, PixelRect text, PixelRect tag)
    {
        ArgumentNullException.ThrowIfNull(ocr);
        if (OcrCrop(f, text, tag) is not { } crop) return "";
        return OcrDigits(ocr.ReadLines(crop, new PixelRect(0, 0, crop.Width, crop.Height), OcrPrep.Tag));
    }

    /// <summary>Whether <paramref name="n"/> holds a digit that has no harvested template (v1 could never have read it).</summary>
    private bool HasUntrainedDigit(int n) => n.ToString(CultureInfo.InvariantCulture).Any(c => _untrained.Contains(c));
}
