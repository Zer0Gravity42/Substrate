using System.Globalization;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Ping;

/// <summary>
/// The second reader: reads ping tag rows with the line model (models\textline), so pings read on any ship and HUD colour
/// with no harvested templates and no fonts. Tags are found by both finders (the fixed light-text rule, then the learned
/// colour-agnostic mask) at every step of the scale ladder; a row is cut out with room scaled to its digit height (less on
/// the left, where the pin is) and read as one line.
/// <para>
/// The rules are the reference scan's:
/// <list type="bullet">
/// <item>The number is the first grouped figure in the line ("68,000" or "68.000", with O read as 0 and l, I or | as 1); a bare
/// run of digits is a distance or a clock, never a signature.</item>
/// <item>Only a number a rock, wreck or deposit can have is taken, and only when the row the finder cut has at most one figure
/// more than the number (more means a digit was lost: 4,000 read off 44,000).</item>
/// <item>No certainty floor: a value from this reader alone is marked <see cref="Alone"/> and must repeat before it is shown
/// (its confidence stays under <see cref="ReadConfirmer.SingleFrameConfidence"/>).</item>
/// <item>A line costs tens of milliseconds, so at most <see cref="RowsPerLook"/> rows are read a look. After
/// <see cref="IdleAfterSeconds"/> with no find, one row a look, and a row read and found empty rests for
/// <see cref="LookAgainSeconds"/> (a row not seen before is read at once: a marker just come into view). Rows are tried
/// nearest the last find first, then nearest the middle of the screen.</item>
/// </list>
/// Rows that read nothing give no reading. Two or more tags side by side are a ship, as in the template reader.
/// </para>
/// </summary>
public sealed class LinePingReader : IPingReader, IPingJudge
{
    /// <summary>
    /// How sure of its line (mean certainty) the line model must be to overrule a number the first reader read with all its
    /// figures (the reference's OVERRULE_MEAN: on moving footage it was right at 92 to 98 %, wrong at 87 to 92 %).
    /// </summary>
    public const double OverruleMean = 0.93;

    /// <summary>Reads one line of text in a region of the frame: the text and the mean certainty of its characters (0 to 1).</summary>
    public delegate (string Text, double Mean) LineRead(Frame f, PixelRect region);

    /// <summary>Rows read a look once something has been found (the reference's FALLBACK_CANDIDATES).</summary>
    public const int RowsPerLook = 2;

    /// <summary>Rows read a look while idle.</summary>
    public const int IdleRowsPerLook = 1;

    /// <summary>Seconds without a find before the reader goes idle.</summary>
    public const double IdleAfterSeconds = 5.0;

    /// <summary>Seconds a row read and found empty is left alone while idle.</summary>
    public const double LookAgainSeconds = 5.0;

    /// <summary>How many rested rows are remembered.</summary>
    public const int RestingRowsKept = 12;

    /// <summary>The most figures the cut row may have beyond the number read (the pin's tip or a comma blob).</summary>
    public const int MaxRowSurplus = 1;

    /// <summary>Room around the digits, in digit heights.</summary>
    public const double RoomLeft = 0.3, RoomRight = 0.6, RoomAboveBelow = 0.3;

    /// <summary>Reason on every Number this reader gives: read by the line model alone, so it must repeat before it is shown.</summary>
    public const string Alone = PingReasons.LineModelAlone;

    private readonly LineRead _read;
    private readonly OreCatalog _catalog;
    private readonly Func<DateTime> _now;
    private readonly List<(PixelRect Row, DateTime At)> _resting = [];
    private DateTime _lastFind = DateTime.MinValue;
    private PixelRect? _lastFound;
    private int _looksSinceLearned = TemplatePingReader.LearnedEvery - 1; // the first look tries it
    private int _learnedStays;

    public LinePingReader(LineRead read, OreCatalog? catalog = null, Func<DateTime>? now = null)
    {
        ArgumentNullException.ThrowIfNull(read);
        _read = read;
        _catalog = catalog ?? OreCatalog.Default;
        _now = now ?? (() => DateTime.UtcNow);
    }

    /// <summary>The scale ladder: the factor that last read a tag is tried first.</summary>
    public ScaleTracker Scales { get; } = new();

    /// <summary>Looks without a tag between tries of the learned finder (1: every look).</summary>
    public int LearnedFinderEvery { get; set; } = TemplatePingReader.LearnedEvery;

    public IReadOnlyList<PingReading> Read(Frame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        Scales.Observe(f.Height);
        var ladder = Scales.Ladder();
        var now = _now();

        // The fixed finder first (light digits: the Argo and Hyun HUDs). When it finds no tag row, the learned finder looks
        // for small bright shapes in any colour: at once while it has been the one finding tags lately, otherwise every few
        // looks, so a view with no tag costs little.
        if (_learnedStays > 0)
        {
            // The learned finder found the last tag (a HUD the fixed rule does not see): it goes first, and the fixed finder
            // only looks when it finds no tag row.
            _learnedStays--;
            var first = Gather(PingTagFinder.AnalyseLearned(f), ladder);
            if (!first.Any(t => TemplatePingReader.IsTagShaped(t.Tag)))
                first.AddRange(Gather(PingTagFinder.Analyse(f), ladder).Where(t => !first.Any(m => Overlaps(m.Tag.Bounds, t.Tag.Bounds))));
            return Finish(first, f, now, learned: true);
        }
        var tags = Gather(PingTagFinder.Analyse(f), ladder);
        var learned = false;
        if (tags.Any(t => TemplatePingReader.IsTagShaped(t.Tag))) _looksSinceLearned = 0;
        else if (_learnedStays > 0 || ++_looksSinceLearned >= LearnedFinderEvery)
        {
            // No row shaped like a tag number: stray HUD rows only. The learned finder's tags come first.
            _looksSinceLearned = 0;
            var more = Gather(PingTagFinder.AnalyseLearned(f), ladder);
            more.AddRange(tags.Where(t => !more.Any(m => Overlaps(m.Tag.Bounds, t.Tag.Bounds))));
            tags = more;
            learned = true;
        }
        return Finish(tags, f, now, learned);
    }

    private IReadOnlyList<PingReading> Finish(List<(TagCandidate Tag, double Factor)> tags, Frame f, DateTime now, bool learned)
    {
        if (tags.Count == 0) return [];
        var reads = Interpret(tags, f, now);
        if (reads.Any(r => r.Kind == PingReadKind.Number))
        {
            _lastFind = now;
            if (learned) _learnedStays = TemplatePingReader.LearnedStays;
        }
        return reads;
    }

    /// <summary>
    /// The tags down the ladder, the remembered step first, until a step finds a row shaped like a tag number (later steps
    /// would mostly find the same tags at another size); a tag an earlier step already found is dropped.
    /// </summary>
    private static List<(TagCandidate Tag, double Factor)> Gather(PingTagFinder.Analysis analysis, IReadOnlyList<double> ladder)
    {
        var all = new List<(TagCandidate Tag, double Factor)>();
        foreach (var factor in ladder)
        {
            foreach (var tag in TemplatePingReader.Candidates(analysis, factor))
                if (!all.Any(a => Overlaps(a.Tag.Bounds, tag.Bounds)))
                    all.Add((tag, factor));
            if (all.Any(a => TemplatePingReader.IsTagShaped(a.Tag))) break;
        }
        return all;
    }

    private List<PingReading> Interpret(List<(TagCandidate Tag, double Factor)> found, Frame f, DateTime now)
    {
        var ordered = found.OrderBy(t => t.Tag.Bounds.X).ToList();
        var paired = new bool[ordered.Count];
        var reads = new List<PingReading>();

        // Two or more tags chained on one line are one ship; strip boxes chain only with each other. At least one member
        // must be shaped like a tag number (four or more digits grouped by commas), or all be strip boxes, so stray HUD
        // shapes side by side never make a ship.
        for (var i = 0; i < ordered.Count; i++)
        {
            if (paired[i]) continue;
            var chain = new List<int> { i };
            for (var j = i + 1; j < ordered.Count; j++)
            {
                if (paired[j] || ordered[j].Tag.ShipStrip != ordered[i].Tag.ShipStrip) continue;
                if (!TemplatePingReader.IsShipPair(ordered[chain[^1]].Tag.Bounds, ordered[j].Tag.Bounds)) continue;
                chain.Add(j);
            }
            if (chain.Count < 2 || !(ordered[i].Tag.ShipStrip || chain.Any(k => TemplatePingReader.IsTagShaped(ordered[k].Tag)))) continue;
            foreach (var k in chain) paired[k] = true;
            var x0 = chain.Min(k => ordered[k].Tag.Bounds.X);
            var y0 = chain.Min(k => ordered[k].Tag.Bounds.Y);
            var x1 = chain.Max(k => ordered[k].Tag.Bounds.X + ordered[k].Tag.Bounds.Width);
            var y1 = chain.Max(k => ordered[k].Tag.Bounds.Y + ordered[k].Tag.Bounds.Height);
            reads.Add(new PingReading(PingReadKind.Ship, new PixelRect(x0, y0, x1 - x0, y1 - y0)));
        }

        var idle = (now - _lastFind).TotalSeconds > IdleAfterSeconds;
        _resting.RemoveAll(r => (now - r.At).TotalSeconds > LookAgainSeconds);
        var rows = ordered.Where((t, i) => !paired[i] && !t.Tag.ShipStrip)
            .Where(t => !idle || !_resting.Any(r => ReadConfirmer.Near(r.Row, t.Tag.Text.Bounds)))
            .OrderBy(t => _lastFound is { } last && ReadConfirmer.Near(last, t.Tag.Bounds) ? 0 : 1)
            .ThenBy(t => !TemplatePingReader.IsTagShaped(t.Tag))
            .ThenBy(t => CentreDistance(t.Tag.Bounds, f))
            .Take(idle ? IdleRowsPerLook : RowsPerLook);
        foreach (var (tag, factor) in rows)
        {
            var text = tag.Text.Bounds;
            if (LineAround(text, f) is not { } crop) continue;
            var (line, mean) = _read(f, crop);
            if (Accept(line, mean, tag) is { } reading)
            {
                reads.Add(reading);
                _lastFound = tag.Bounds;
                if (factor != Scales.Factor) Scales.Remember(factor);
            }
            else
            {
                _resting.Add((text, now));
                if (_resting.Count > RestingRowsKept) _resting.RemoveAt(0);
            }
        }
        return reads;
    }

    private PingReading? Accept(string line, double mean, TagCandidate tag)
    {
        if (SignatureIn(line) is not { } number || !Known(number.Value)) return null;
        var figures = tag.Text.Glyphs.Count(g => !g.IsComma);
        if (figures - number.Digits > MaxRowSurplus) return null;
        return new PingReading(PingReadKind.Number, tag.Bounds, number.Value, line.Trim(),
            Math.Clamp(Math.Min(mean, ReadConfirmer.SingleFrameConfidence - 0.01), 0, 1), Reason: Alone, TextBounds: tag.Text.Bounds);
    }

    /// <summary>Whether a rock, wreck or deposit can carry this number.</summary>
    private bool Known(int value) =>
        PingInterpreter.Interpret(new PingReading(PingReadKind.Number, default, value), _catalog).State is not (PingState.Unclear or PingState.NoMatch);

    /// <summary>
    /// Reads the row of a number another reader read (the reference's judge): <see cref="LineVerdict.Agrees"/> when the line
    /// holds the same number; <see cref="LineVerdict.Differs"/> (the line's number takes its place) when it holds another
    /// known number and either the figure counts differ (a digit lost) or the line is read at <see cref="OverruleMean"/> or
    /// better; else <see cref="LineVerdict.Doubts"/>. <see cref="LineVerdict.None"/> when there is no row, no known number,
    /// or the first reading has more than <see cref="MaxRowSurplus"/> figures beyond the line's.
    /// </summary>
    public (LineVerdict Verdict, int Value) Judge(Frame f, PingReading first)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(first);
        if (first.Number is not int accepted || first.TextBounds is not { } text || LineAround(text, f) is not { } crop)
            return (LineVerdict.None, 0);
        var (line, mean) = _read(f, crop);
        if (SignatureIn(line) is not { } number || !Known(number.Value)) return (LineVerdict.None, 0);
        var figures = (first.Raw ?? accepted.ToString(CultureInfo.InvariantCulture)).Count(char.IsAsciiDigit);
        if (figures - number.Digits > MaxRowSurplus) return (LineVerdict.None, 0);
        if (number.Value == accepted) return (LineVerdict.Agrees, accepted);
        var digitLost = accepted.ToString(CultureInfo.InvariantCulture).Length != number.Value.ToString(CultureInfo.InvariantCulture).Length;
        return (digitLost || mean >= OverruleMean ? LineVerdict.Differs : LineVerdict.Doubts, number.Value);
    }

    /// <summary>
    /// Reads the row of a tag another reader found but could not read (its text box): a Number by the line model alone, so it
    /// must repeat before it is shown. Null when the tag has no text box or row, the row holds no known number, or the other
    /// reader saw more than <see cref="MaxRowSurplus"/> figures beyond the line's.
    /// </summary>
    public PingReading? ReadFound(Frame f, PingReading found)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(found);
        if (found.TextBounds is not { } text || LineAround(text, f) is not { } crop) return null;
        var (line, mean) = _read(f, crop);
        if (SignatureIn(line) is not { } number || !Known(number.Value)) return null;
        if ((found.Raw ?? "").Count(char.IsAsciiDigit) - number.Digits > MaxRowSurplus) return null;
        return new PingReading(PingReadKind.Number, found.Bounds, number.Value, line.Trim(),
            Math.Clamp(Math.Min(mean, ReadConfirmer.SingleFrameConfidence - 0.01), 0, 1), Reason: Alone, TextBounds: text);
    }

    /// <summary>
    /// The first grouped number in a line: one to three figures, a comma or full stop, three figures, and no figure after.
    /// O and o are read as 0, l, I and | as 1, the full-width comma and full stop as their plain forms.
    /// </summary>
    public static (int Value, int Digits)? SignatureIn(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var t = text.Replace('，', ',').Replace('．', '.').ToCharArray();
        for (var i = 0; i < t.Length; i++)
            t[i] = t[i] switch { 'o' or 'O' => '0', 'l' or 'I' or '|' => '1', _ => t[i] };
        bool Digit(int i) => i < t.Length && char.IsAsciiDigit(t[i]);
        for (var i = 0; i < t.Length; i++)
        {
            if (!Digit(i) || (i > 0 && Digit(i - 1))) continue;
            var j = i;
            while (Digit(j)) j++;
            var lead = j - i;
            if (lead is >= 1 and <= 3 && j < t.Length && t[j] is ',' or '.' && Digit(j + 1) && Digit(j + 2) && Digit(j + 3) && !Digit(j + 4))
            {
                var s = new string(t, i, lead) + new string(t, j + 1, 3);
                return (int.Parse(s, NumberStyles.None, CultureInfo.InvariantCulture), lead + 3);
            }
        }
        return null;
    }

    /// <summary>The row with room scaled by its digit height (<see cref="RoomLeft"/> etc.), clipped to the frame.</summary>
    public static PixelRect? LineAround(PixelRect digits, Frame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var h = digits.Height;
        var left = (int)Math.Round(h * RoomLeft);
        var right = (int)Math.Round(h * RoomRight);
        var vertical = (int)Math.Round(h * RoomAboveBelow);
        var x0 = Math.Max(0, digits.X - left);
        var y0 = Math.Max(0, digits.Y - vertical);
        var x1 = Math.Min(f.Width, digits.X + digits.Width + right);
        var y1 = Math.Min(f.Height, digits.Y + digits.Height + vertical);
        return x1 - x0 >= 8 && y1 - y0 >= 6 ? new PixelRect(x0, y0, x1 - x0, y1 - y0) : null;
    }

    private static double CentreDistance(PixelRect r, Frame f)
    {
        var dx = r.X + r.Width / 2.0 - f.Width / 2.0;
        var dy = r.Y + r.Height / 2.0 - f.Height / 2.0;
        return dx * dx + dy * dy;
    }

    private static bool Overlaps(PixelRect a, PixelRect b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
}

/// <summary>
/// The <paramref name="first"/> reader's answer, with the tags it could not read filled in by the <paramref name="second"/>:
/// a Number or Ship from the first stands; where the first gave nothing or an Unclear, a Number from the second on the
/// same tag (<see cref="ReadConfirmer.Near"/>) takes its place, and the second's readings away from every tag of the
/// first are added. An Unclear the second did not read is read on its own row by the judge (a tag the first found in a HUD
/// the second's finder does not see). The second is not asked when the first read every tag it found. A second reading that is the first's
/// figures with one more in front is the pin read as a figure (26,800 for 6,800) and is dropped.
/// </summary>
public sealed class SecondLookPingReader(IPingReader first, IPingReader second, IPingJudge? judge = null) : IPingReader
{
    private int _agreedValue;
    private PixelRect _agreedAt;

    public IReadOnlyList<PingReading> Read(Frame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        IReadOnlyList<PingReading> a = first.Read(f);
        if (judge is not null) a = a.Select(r => r.Kind == PingReadKind.Number ? Judged(f, r) : r).ToList();
        if (a.Count > 0 && a.All(r => r.Kind is PingReadKind.Number or PingReadKind.Ship)) return a;
        var b = second.Read(f);
        if (b.Count == 0 && judge is null) return a;

        var result = new List<PingReading>(a.Count + b.Count);
        foreach (var r in a)
        {
            if (r.Kind != PingReadKind.Unclear) { result.Add(r); continue; }
            var better = b.FirstOrDefault(s => s.Kind == PingReadKind.Number && ReadConfirmer.Near(s.Bounds, r.Bounds) && !PinAsFigure(s, r))
                ?? (judge?.ReadFound(f, r) is { } row && !PinAsFigure(row, r) ? row : null);
            result.Add(better ?? r);
        }
        foreach (var s in b)
            if (!a.Any(r => ReadConfirmer.Near(s.Bounds, r.Bounds))) result.Add(s);
        return result;
    }

    /// <summary>
    /// The first reader's number as the judge has it: agreed (one read shows it), overruled (the judge's number, which then
    /// needs three reads) or as it was. A number agreed to is not asked about again while it stands where it stood.
    /// </summary>
    private PingReading Judged(Frame f, PingReading r)
    {
        if (r.Number == _agreedValue && Overlaps(r.Bounds, _agreedAt))
        {
            _agreedAt = r.Bounds;
            return r with { Reason = PingReasons.BothReaders };
        }
        var (verdict, value) = judge!.Judge(f, r);
        switch (verdict)
        {
            case LineVerdict.Agrees:
                (_agreedValue, _agreedAt) = (value, r.Bounds);
                return r with { Reason = PingReasons.BothReaders };
            case LineVerdict.Differs:
                _agreedValue = 0;
                return r with { Number = value, Reason = PingReasons.LineModelAlone };
            case LineVerdict.Doubts:
                _agreedValue = 0;
                return r;
            default:
                return r;
        }
    }

    private static bool Overlaps(PixelRect a, PixelRect b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    private static bool PinAsFigure(PingReading second, PingReading first)
    {
        var theirs = new string((first.Raw ?? "").Where(char.IsAsciiDigit).ToArray());
        var mine = second.Number?.ToString(CultureInfo.InvariantCulture) ?? "";
        return theirs.Length > 0 && mine.Length == theirs.Length + 1 && mine.EndsWith(theirs, StringComparison.Ordinal);
    }
}

/// <summary>What the line model makes of a number another reader read off a row (see <see cref="LinePingReader.Judge"/>).</summary>
public enum LineVerdict { None, Agrees, Differs, Doubts }

/// <summary>Reads the row of a number another reader read and says whether it agrees, or the row of a tag it could not read.</summary>
public interface IPingJudge
{
    (LineVerdict Verdict, int Value) Judge(Frame f, PingReading first);

    /// <summary>The number on the row of a tag another reader found but could not read, or null.</summary>
    PingReading? ReadFound(Frame f, PingReading found);
}
