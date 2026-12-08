using System.Globalization;
using Mining.Core.Reading;

namespace Mining.Core.Pipeline;

/// <summary>
/// Settles the scan panel over several looks (the reference method). A look whose figures carry numeral likeness is
/// summed per numeral, the older sums fading by <see cref="Fade"/>, and the figures stand once every numeral's best
/// digit leads the next by <see cref="Settled"/> (twice that for the short-label seats L, M, K with no pinned look) and
/// two looks were seen (one, when a look's size was pinned). A new rock starts the sums again: a figure's shape changes
/// ("DDDD" to "DDDDD"), or one look is sure (lead <see cref="Changed"/>) of a digit the sums are sure (0.045) is another.
/// A look at another size is ignored unless pinned or five come in a row; more than 25 % off is a new size at once.
/// Looks without likeness (the line model's) stand at once, each figure the middle of the rock's last five. Rows of other ores
/// start a new rock. The volume is the median of the last five, the rows the latest look's.
/// </summary>
public sealed class PanelSteadier
{
    public const double Changed = 0.06, Fade = 0.75, Settled = 0.01, SumsSure = 0.045;
    public const int SizeLooks = 5, Window = 5;

    private char _seat;
    private List<string> _shapes = [];
    private List<List<double[]>> _sums = [];
    private int _looks;
    private bool _pinnedSeen;
    private int _offSize;
    private readonly List<double> _scu = [];
    private readonly List<PanelReading> _lines = [];
    private IReadOnlyList<CompositionRow> _rows = [];

    /// <summary>The size the sums belong to (pixels per unit), 0 before any look.</summary>
    public double Scale { get; private set; }

    public void Reset()
    {
        _seat = '\0';
        Scale = 0;
        _offSize = 0;
        _lines.Clear();
        StartRock();
    }

    private void StartRock()
    {
        _shapes = [];
        _sums = [];
        _looks = 0;
        _pinnedSeen = false;
        _scu.Clear();
        _rows = [];
    }

    /// <summary>The settled panel after this look, or null while it settles (or for no look).</summary>
    public PanelReading? Add(PanelReading? look)
    {
        if (look is null) return null;
        if (look.Seat != _seat)
        {
            Reset();
            _seat = look.Seat;
        }
        return look.Figures is { Count: 3 } figures ? AddShapes(look, figures) : AddLine(look);
    }

    private PanelReading? AddShapes(PanelReading look, IReadOnlyList<PanelFigureLook> figures)
    {
        // A figure not placed in this look (no numeral shape fits it) is left out: the others still settle.
        bool Seen(int i) => figures[i].Placed && figures[i].Likeness.Count > 0;
        if (!Enumerable.Range(0, 3).Any(Seen)) return null;

        // Size.
        if (Scale <= 0 || look.LabelScale <= 0) Scale = look.LabelScale;
        else
        {
            var off = Math.Abs(look.LabelScale / Scale - 1);
            var same = look.Seat is 'P' or 'Q' ? 0.08 : 0.04;
            if (off <= same) _offSize = 0;
            else if (off > 0.25 || look.Pinned || ++_offSize >= SizeLooks)
            {
                Scale = look.LabelScale;
                _offSize = 0;
                StartRock();
            }
            else return null;
        }

        // A new rock? A placed figure of another shape, a sure numeral of another digit, or rows of other ores.
        if (_sums.Count > 0)
        {
            var changed = Enumerable.Range(0, 3).Any(i => Seen(i) && _shapes[i] != "?" && Shape(figures[i]) != _shapes[i])
                || SureOfAnother(figures) || OtherOres(look.Rows, _rows);
            if (changed) StartRock();
        }
        if (_sums.Count == 0)
        {
            _shapes = ["?", "?", "?"];
            _sums = [[], [], []];
        }

        for (var i = 0; i < 3; i++)
        {
            if (!Seen(i)) continue;
            if (_shapes[i] == "?")
            {
                _shapes[i] = Shape(figures[i]);
                _sums[i] = figures[i].Likeness.Select(_ => new double[10]).ToList();
            }
            for (var n = 0; n < Math.Min(_sums[i].Count, figures[i].Likeness.Count); n++)
                for (var d = 0; d < 10; d++)
                    _sums[i][n][d] = _sums[i][n][d] * Fade + figures[i].Likeness[n][d];
        }
        _looks++;
        _pinnedSeen |= look.Pinned;
        if (look.TotalScu is { } scu) Push(_scu, scu);
        if (look.Rows.Count > 0) _rows = look.Rows;

        var need = look.Seat is 'L' or 'M' or 'K' && !_pinnedSeen ? 2 * Settled : Settled;
        if (_sums.Any(f => f.Any(n => Lead(n).Lead < need))) return null;
        if (_looks < 2 && !_pinnedSeen) return null;

        double? Value(int i) => _shapes[i] == "?" ? null : Parse(string.Concat(Digits(_shapes[i], _sums[i])).TrimEnd('%'));
        return look with
        {
            MassKg = Value(0),
            ResistancePct = Value(1),
            Instability = Value(2),
            TotalScu = _scu.Count > 0 ? Median(_scu) : look.TotalScu,
            Rows = look.Rows.Count > 0 ? look.Rows : _rows,
        };
    }

    /// <summary>Both lists name ores, and not the same ones (inert matter aside).</summary>
    private static bool OtherOres(IReadOnlyList<CompositionRow> a, IReadOnlyList<CompositionRow> b)
    {
        static HashSet<string> Ores(IReadOnlyList<CompositionRow> rows) =>
            rows.Select(r => new string(r.OreText.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant())
                .Where(n => !n.Contains("INERT", StringComparison.Ordinal)).ToHashSet();
        if (a.Count == 0 || b.Count == 0) return false;
        return !Ores(a).SetEquals(Ores(b));
    }

    private bool SureOfAnother(IReadOnlyList<PanelFigureLook> figures)
    {
        for (var i = 0; i < 3; i++)
        {
            if (!figures[i].Placed) continue;
            for (var n = 0; n < Math.Min(_sums[i].Count, figures[i].Likeness.Count); n++)
            {
                var (seen, seenLead) = Lead(figures[i].Likeness[n].Select(x => (double)x).ToArray());
                var (summed, summedLead) = Lead(_sums[i][n]);
                if (seenLead >= Changed && summedLead >= SumsSure && seen != summed) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// A line-model look (no likeness) stands at once, each figure the middle of this rock's last five looks (the reference
    /// method: a look that read is shown, and a misread among the five is outvoted). Another rock starts the five again
    /// rather than blend two rocks: rows of other ores, or a mass more than one numeral off with another figure off as well
    /// (<see cref="AnotherRock"/>). A mass one numeral off the one shown waits for a second look (<see cref="MassCheck"/>).
    /// </summary>
    private PanelReading? AddLine(PanelReading look)
    {
        if (_lines.Count > 0 && (OtherOres(look.Rows, _lines[^1].Rows) || AnotherRock(Middle(_lines, _lines[^1]), look))) _lines.Clear();
        _lines.Add(look);
        if (_lines.Count > Window) _lines.RemoveAt(0);
        return Middle(_lines, look);
    }

    /// <summary>The look with each figure the middle of the window's (the rows the look's own, else the latest that has rows).</summary>
    private static PanelReading Middle(List<PanelReading> window, PanelReading look)
    {
        double? Mid(Func<PanelReading, double?> field)
        {
            var seen = window.Select(field).OfType<double>().ToList();
            seen.Sort();
            return seen.Count == 0 ? null : seen[seen.Count / 2]; // the reference's middle: the upper one of two
        }
        var rows = look.Rows.Count > 0 ? look.Rows : window.LastOrDefault(l => l.Rows.Count > 0)?.Rows ?? look.Rows;
        return look with
        {
            MassKg = Mid(l => l.MassKg),
            ResistancePct = Mid(l => l.ResistancePct),
            Instability = Mid(l => l.Instability),
            TotalScu = Mid(l => l.TotalScu),
            Rows = rows,
        };
    }

    /// <summary>
    /// Whether a look is of another rock than the one held (the reference's test): its mass off by more than a kilogram and more
    /// than one numeral, and another figure off as well (volume, instability or resistance, each beyond one numeral); with
    /// none of those to compare, a mass more than a quarter off.
    /// </summary>
    public static bool AnotherRock(PanelReading held, PanelReading look)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(look);
        if (held.MassKg is not > 0 || look.MassKg is not > 0) return false;
        var (hm, lm) = (held.MassKg.Value, look.MassKg.Value);
        if (Math.Abs(hm - lm) <= 1 || OneNumeralApart(hm, lm, 0)) return false;
        var scus = held.TotalScu is > 0 && look.TotalScu is > 0;
        var instabilities = held.Instability is > 0 && look.Instability is > 0;
        var resistances = held.ResistancePct is >= 0 && look.ResistancePct is >= 0;
        if (scus && Math.Abs(held.TotalScu!.Value - look.TotalScu!.Value) > 0.011 && !OneNumeralApart(held.TotalScu.Value, look.TotalScu.Value, 2)) return true;
        if (instabilities && Math.Abs(held.Instability!.Value - look.Instability!.Value) > 0.011
            && !OneNumeralApart(held.Instability.Value, look.Instability.Value, 2)) return true;
        // (a resistance of 0 is a reading: one numeral off it is 1 to 9)
        if (resistances && Math.Abs(held.ResistancePct!.Value - look.ResistancePct!.Value) > 0.5
            && !OneNumeralApart(held.ResistancePct.Value + 1000, look.ResistancePct.Value + 1000, 0)) return true;
        if (scus || instabilities || resistances) return false;
        return Math.Abs(lm - hm) > hm * 0.25;
    }

    /// <summary>Written to <paramref name="places"/> places, the two are the same length and differ in at most one character.</summary>
    public static bool OneNumeralApart(double a, double b, int places)
    {
        if (a <= 0 || b <= 0) return false;
        var x = a.ToString("F" + places, CultureInfo.InvariantCulture);
        var y = b.ToString("F" + places, CultureInfo.InvariantCulture);
        return x.Length == y.Length && x.Zip(y).Count(p => p.First != p.Second) <= 1;
    }
    private static string Shape(PanelFigureLook f) => string.Concat(f.Text.Select(c => char.IsDigit(c) ? 'D' : c));

    private static IEnumerable<char> Digits(string shape, List<double[]> sums)
    {
        var n = 0;
        foreach (var c in shape)
            yield return c == 'D' && n < sums.Count ? (char)('0' + Lead(sums[n++]).Digit) : c;
    }

    private static (int Digit, double Lead) Lead(double[] likeness)
    {
        int best = 0;
        for (var d = 1; d < 10; d++) if (likeness[d] > likeness[best]) best = d;
        var second = double.MinValue;
        for (var d = 0; d < 10; d++) if (d != best && likeness[d] > second) second = likeness[d];
        return (best, likeness[best] - second);
    }

    private static double? Parse(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static void Push(List<double> window, double v)
    {
        window.Add(v);
        if (window.Count > Window) window.RemoveAt(0);
    }

    private static double Median(List<double> values)
    {
        if (values.Count == 0) return 0;
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[(sorted.Count - 1) / 2];
    }
}
