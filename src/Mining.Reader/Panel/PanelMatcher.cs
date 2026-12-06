using System.Runtime.CompilerServices;
using Mining.Reader.Templates;

namespace Mining.Reader.Panel;

/// <summary>
/// Glyph similarity for panel text. Panel glyphs are 10-13 px high, letters and digits mixed, and in
/// the bold Argo font O and D differ only at two corners. The tag matcher (<see cref="GlyphTemplate.Similarity"/>:
/// blur, two-cell shifts, Pearson correlation; made for 12 px digits) cannot tell such pairs apart, and
/// neither could an unblurred Pearson match: a bold O and D template scored 0.966 against each other,
/// inside the 0.04 ambiguity margin, so GOLD never read even with its own templates. Here a cell is
/// cropped to its ink columns (its rows stay the line's cell rows, so a '.' keeps its place at the
/// baseline), fitted into a <see cref="Size"/> square keeping its aspect, with no blur, and compared by
/// soft Jaccard (Ruzicka) similarity, sum of min over sum of max coverage, over vertical shifts of one
/// cell. No two harvested Argo templates of different characters score 0.95 against each other this way.
/// It is stricter than the tag matcher: the same glyph drawn twice scores lower than under Pearson,
/// so held-out glyphs often fall under the same floor (<see cref="TemplatePanelReader.ConfidenceFloor"/>)
/// and read '?', never the other way round.
/// </summary>
public sealed class PanelMatcher
{
    public const int Size = 32;
    private const int MaxShiftY = 1;   // rows: a line's cap band can sit a pixel off from another line's (columns are fixed by cropping to the ink)

    private readonly TemplateSet _set;
    private readonly ConditionalWeakTable<GlyphTemplate, float[]> _normalized = [];

    public PanelMatcher(TemplateSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        _set = set;
    }

    public TemplateSet Set => _set;

    /// <summary>The best-matching template, its score and the best score of any other character (-1 when none); null when the set is empty.</summary>
    /// <remarks>
    /// Exact, but fast: soft Jaccard can be no higher than the ratio of the two total coverages (the
    /// template's less the heavier of its edge rows, which a one-cell shift can drop), so templates are
    /// tried from the highest such bound down, stopping once the bound falls under the current
    /// runner-up: no remaining template could change the best or the runner-up.
    /// </remarks>
    public GlyphTemplate? Best(bool[,] cell, out double score, out double runnerUp) => Best(cell, out score, out runnerUp, out _);

    /// <summary>As <see cref="Best(bool[,], out double, out double)"/>, also naming the runner-up character (null when none).</summary>
    public GlyphTemplate? Best(bool[,] cell, out double score, out double runnerUp, out string? runnerUpName) =>
        Best(cell, -1, out score, out runnerUp, out runnerUpName);

    /// <summary>
    /// <see cref="Best(bool[,], out double, out double, out string?)"/>, except that templates that cannot score
    /// <paramref name="useful"/> are not tried: the best and runner-up are exact when they score at least that, and
    /// otherwise may be missed (null, score 0, when nothing reaches it).
    /// </summary>
    private GlyphTemplate? Best(bool[,] cell, double useful, out double score, out double runnerUp, out string? runnerUpName)
    {
        ArgumentNullException.ThrowIfNull(cell);
        score = 0;
        runnerUp = -1;
        runnerUpName = null;
        var prepared = Prepared();
        if (prepared.Count == 0) return null;
        var probe = Normalize(cell);
        var a = probe.Sum(v => (double)v);
        var probeProfile = Profile.Of(probe);
        var byName = new Dictionary<string, (GlyphTemplate T, double S)>(StringComparer.Ordinal);
        string? top = null;
        string? secondName = null;
        double topScore = double.NegativeInfinity, second = -1;
        foreach (var (t, bound) in prepared.Select(p => (p, Bound(a, p))).OrderByDescending(x => x.Item2))
        {
            var cut = Math.Max(second, useful);
            if (bound < cut) break;
            // A second, tighter bound from the row and column ink profiles (about a sixteenth of the cost of the
            // similarity): a template that cannot reach the cut changes neither the best nor the runner-up.
            if (cut >= 0 && Profile.Bound(probeProfile, t.Profile) + ProfileSlack < cut) continue;
            var s = Similarity(probe, t.Normalized);
            if (byName.TryGetValue(t.Glyph.Name, out var seen) && s <= seen.S) continue;
            byName[t.Glyph.Name] = (t.Glyph, s);
            // Recompute the best and the best of the other characters.
            topScore = double.NegativeInfinity;
            second = -1;
            top = null;
            secondName = null;
            foreach (var (name, v) in byName)
            {
                if (v.S > topScore)
                {
                    if (top is not null && topScore > second)
                    {
                        second = topScore;
                        secondName = top;
                    }
                    top = name;
                    topScore = v.S;
                }
                else if (v.S > second)
                {
                    second = v.S;
                    secondName = name;
                }
            }
        }
        if (top is null) return null;
        score = topScore;
        runnerUp = second;
        runnerUpName = secondName;
        return byName[top].T;
    }

    /// <summary>Two templates of different characters scoring above this against each other make the characters look-alikes: the reading floor less the margin.</summary>
    public const double LookalikeScore = TemplatePanelReader.ConfidenceFloor - TemplatePanelReader.AmbiguityMargin;

    /// <summary>A digit whose runner-up character is a look-alike must win by this much (<see cref="NeedsLookalikeMargin"/>).</summary>
    public const double LookalikeMargin = 0.10;

    private HashSet<(string, string)>? _lookalikes;
    private int _lookalikesFor = -1;

    /// <summary>
    /// The pairs of characters (both orders) with templates scoring above <see cref="LookalikeScore"/>
    /// against each other, derived from the set itself; rebuilt when the set grows.
    /// </summary>
    public IReadOnlySet<(string, string)> Lookalikes()
    {
        if (_lookalikes is null || _lookalikesFor != _set.Templates.Count)
        {
            var t = _set.Templates;
            _lookalikes = [];
            foreach (var (a, b, _) in Clashes(LookalikeScore))
            {
                _lookalikes.Add((t[a].Name, t[b].Name));
                _lookalikes.Add((t[b].Name, t[a].Name));
            }
            _lookalikesFor = t.Count;
        }
        return _lookalikes;
    }

    /// <summary>
    /// Whether a read of <paramref name="best"/> over the runner-up <paramref name="runnerUp"/> must win
    /// by <see cref="LookalikeMargin"/>: the two are look-alikes in this set (<see cref="Lookalikes"/>)
    /// and either both are digits, or one is a digit and the glyph is in a numeric field (mass, SCU,
    /// percent, quality: nothing checks a number against a vocabulary). Letters keep the normal margin:
    /// names are confined to the closed vocabulary and checked by the validator.
    /// </summary>
    public bool NeedsLookalikeMargin(string best, string? runnerUp, bool numericField)
    {
        ArgumentNullException.ThrowIfNull(best);
        if (runnerUp is null || best.Length != 1 || runnerUp.Length != 1 || !Lookalikes().Contains((best, runnerUp))) return false;
        var digits = (char.IsAsciiDigit(best[0]) ? 1 : 0) + (char.IsAsciiDigit(runnerUp[0]) ? 1 : 0);
        return digits == 2 || (digits == 1 && numericField);
    }

    /// <summary>
    /// The character a cell reads as, or null ('?'): the best character must score at least
    /// <paramref name="floor"/> and beat the runner-up character by <paramref name="margin"/>, or by
    /// <see cref="LookalikeMargin"/> when both are digits and look-alikes. Also gives the runner-up
    /// character and the lead, for the numeric-field check (<see cref="NeedsLookalikeMargin"/>).
    /// </summary>
    /// <remarks>
    /// Templates that cannot score <paramref name="floor"/> less the larger margin are not tried: a read needs its best
    /// at the floor, and a runner-up below that cannot stop it. So the decision is exact, while the score, runner-up and
    /// lead of a glyph that does not read may be inexact (the panel reader scores doubtful glyphs separately).
    /// </remarks>
    public string? Read(bool[,] cell, double floor, double margin, out double score, out string? runnerUpName, out double lead)
    {
        var best = Best(cell, floor - Math.Max(margin, LookalikeMargin), out score, out var runnerUp, out runnerUpName);
        lead = score - runnerUp;
        if (best is null || score < floor) return null;
        var needed = NeedsLookalikeMargin(best.Name, runnerUpName, numericField: false) ? Math.Max(margin, LookalikeMargin) : margin;
        return lead < needed ? null : best.Name;
    }

    /// <inheritdoc cref="Read(bool[,], double, double, out double, out string?, out double)"/>
    public string? Read(bool[,] cell, double floor, double margin, out double score) => Read(cell, floor, margin, out score, out _, out _);

    private sealed record Template(GlyphTemplate Glyph, float[] Normalized, double Mass, double Edge, Profile Profile);

    /// <summary>Single-precision rounding allowance between the profile bound and the similarity.</summary>
    private const double ProfileSlack = 1e-5;

    /// <summary>
    /// Ink sums of a normalised cell: per row, and for every vertical shift dy of <see cref="Shifted"/> (-<see cref="MaxShiftY"/>
    /// to +<see cref="MaxShiftY"/>) per column over the rows it pairs, both as the probe (rows from max(0, -dy)) and as
    /// the template (rows from max(0, dy)), Size - |dy| rows each. Derived from <see cref="MaxShiftY"/>, so the bound holds
    /// for any shift range.
    /// </summary>
    internal sealed class Profile
    {
        public readonly float[] Rows = new float[Size];

        /// <summary>[dy + MaxShiftY][x]: column sums over the rows the probe pairs under shift dy.</summary>
        public readonly float[][] ColsAsProbe = NewCols();

        /// <summary>[dy + MaxShiftY][x]: column sums over the rows the template pairs under shift dy.</summary>
        public readonly float[][] ColsAsTemplate = NewCols();

        private static float[][] NewCols() => Enumerable.Range(0, 2 * MaxShiftY + 1).Select(_ => new float[Size]).ToArray();

        public static Profile Of(float[] n)
        {
            var p = new Profile();
            for (var y = 0; y < Size; y++)
                for (var x = 0; x < Size; x++)
                    p.Rows[y] += n[y * Size + x];
            for (var dy = -MaxShiftY; dy <= MaxShiftY; dy++)
            {
                var rows = Size - Math.Abs(dy);
                Sum(n, Math.Max(0, -dy), rows, p.ColsAsProbe[dy + MaxShiftY]);
                Sum(n, Math.Max(0, dy), rows, p.ColsAsTemplate[dy + MaxShiftY]);
            }
            return p;
        }

        private static void Sum(float[] n, int from, int rows, float[] cols)
        {
            for (var y = from; y < from + rows; y++)
                for (var x = 0; x < Size; x++)
                    cols[x] += n[y * Size + x];
        }

        /// <summary>
        /// An upper bound of <see cref="Similarity"/>: for each shift, the soft Jaccard of the paired rows' sums and of the
        /// paired columns' sums (the sum of minima of sums is at least the sum of minima, the sum of maxima of sums at
        /// most the sum of maxima), the unpaired rows of <paramref name="a"/> added to the union as in <see cref="Shifted"/>.
        /// </summary>
        public static double Bound(Profile a, Profile b)
        {
            var best = 0.0;
            for (var dy = -MaxShiftY; dy <= MaxShiftY; dy++)
            {
                double rMin = 0, rMax = 0, unpaired = 0;
                for (var y = 0; y < Size; y++)
                {
                    var yb = y + dy;
                    if (yb < 0 || yb >= Size)
                    {
                        unpaired += a.Rows[y];
                        continue;
                    }
                    rMin += Math.Min(a.Rows[y], b.Rows[yb]);
                    rMax += Math.Max(a.Rows[y], b.Rows[yb]);
                }
                var (ca, cb) = (a.ColsAsProbe[dy + MaxShiftY], b.ColsAsTemplate[dy + MaxShiftY]);
                double cMin = 0, cMax = 0;
                for (var x = 0; x < Size; x++)
                {
                    cMin += Math.Min(ca[x], cb[x]);
                    cMax += Math.Max(ca[x], cb[x]);
                }
                var row = rMax + unpaired <= 1e-12 ? 0 : rMin / (rMax + unpaired);
                var col = cMax + unpaired <= 1e-12 ? 0 : cMin / (cMax + unpaired);
                best = Math.Max(best, Math.Min(row, col));
            }
            return best;
        }
    }

    private List<Template>? _prepared;

    /// <summary>Each template normalised, with its total coverage and its heavier edge row; rebuilt when the set grows.</summary>
    private List<Template> Prepared()
    {
        if (_prepared is null || _prepared.Count != _set.Templates.Count)
            _prepared = _set.Templates.Select(t =>
            {
                var n = _normalized.GetValue(t, x => Normalize(x.Pixels));
                double top = 0, bottom = 0;
                for (var x = 0; x < Size; x++)
                {
                    top += n[x];
                    bottom += n[(Size - 1) * Size + x];
                }
                return new Template(t, n, n.Sum(v => (double)v), Math.Max(top, bottom), Profile.Of(n));
            }).ToList();
        return _prepared;
    }

    private static double Bound(double a, Template t)
    {
        if (a <= 0 || t.Mass <= 0) return 0;
        return t.Mass <= a ? t.Mass / a : a / Math.Max(a, t.Mass - t.Edge);
    }

    /// <summary>The best score of the templates of one character (-1 when it has none).</summary>
    public double ScoreFor(bool[,] cell, string name)
    {
        ArgumentNullException.ThrowIfNull(cell);
        var probe = Normalize(cell);
        var best = -1.0;
        foreach (var t in _set.Templates)
            if (t.Name == name)
                best = Math.Max(best, Similarity(probe, _normalized.GetValue(t, x => Normalize(x.Pixels))));
        return best;
    }

    /// <summary>
    /// Harvest check: pairs of templates of different characters that score at least <paramref name="min"/>
    /// against each other (a mislabelled sample, or two characters this font draws alike).
    /// </summary>
    public IReadOnlyList<(int A, int B, double Score)> Clashes(double min)
    {
        var t = _set.Templates;
        var norm = t.Select(x => _normalized.GetValue(x, y => Normalize(y.Pixels))).ToList();
        var clashes = new List<(int, int, double)>();
        for (var i = 0; i < t.Count; i++)
            for (var j = i + 1; j < t.Count; j++)
            {
                if (t[i].Name == t[j].Name) continue;
                var s = Similarity(norm[i], norm[j]);
                if (s >= min) clashes.Add((i, j, s));
            }
        return clashes;
    }

    /// <summary>
    /// The highest score between two templates of different characters: the pair's indices and score,
    /// or null when the set has fewer than two characters.
    /// </summary>
    public (int A, int B, double Score)? MaxClash()
    {
        var t = _set.Templates;
        var norm = t.Select(x => _normalized.GetValue(x, y => Normalize(y.Pixels))).ToList();
        (int, int, double)? max = null;
        for (var i = 0; i < t.Count; i++)
            for (var j = i + 1; j < t.Count; j++)
            {
                if (t[i].Name == t[j].Name) continue;
                var s = Similarity(norm[i], norm[j]);
                if (max is null || s > max.Value.Item3) max = (i, j, s);
            }
        return max;
    }

    /// <summary>
    /// Templates closer to some template of another character than to any other template of their own
    /// (a lone sample counts as -1 to its own), where that cross score exceeds <paramref name="min"/>:
    /// the index, its nearest other-character template, that score and the best same-character score.
    /// </summary>
    public IReadOnlyList<(int Index, int Other, double Cross, double Own)> Outliers(double min)
    {
        var t = _set.Templates;
        var norm = t.Select(x => _normalized.GetValue(x, y => Normalize(y.Pixels))).ToList();
        var result = new List<(int, int, double, double)>();
        for (var i = 0; i < t.Count; i++)
        {
            double own = -1, cross = -1;
            var other = -1;
            for (var j = 0; j < t.Count; j++)
            {
                if (j == i) continue;
                var s = Similarity(norm[i], norm[j]);
                if (t[j].Name == t[i].Name) own = Math.Max(own, s);
                else if (s > cross)
                {
                    cross = s;
                    other = j;
                }
            }
            if (cross > min && cross > own) result.Add((i, other, cross, own));
        }
        return result;
    }

    /// <summary>The scores of every character, best first (debugging).</summary>
    public IReadOnlyList<(string Name, double Score)> Ranked(bool[,] cell)
    {
        var probe = Normalize(cell);
        return _set.Templates.GroupBy(t => t.Name)
            .Select(g => (g.Key, g.Max(t => Similarity(probe, _normalized.GetValue(t, x => Normalize(x.Pixels))))))
            .OrderByDescending(v => v.Item2)
            .ToList();
    }

    /// <summary>Crops to the ink columns, then fits the cell into the square by area averaging, aspect kept, centred.</summary>
    internal static float[] Normalize(bool[,] cell)
    {
        var rows = cell.GetLength(0);
        var cols = cell.GetLength(1);
        int c0 = cols, c1 = -1;
        for (var c = 0; c < cols; c++)
            for (var r = 0; r < rows; r++)
                if (cell[r, c])
                {
                    c0 = Math.Min(c0, c);
                    c1 = Math.Max(c1, c);
                    break;
                }
        var output = new float[Size * Size];
        if (c1 < 0) return output;
        var w = c1 - c0 + 1;

        var scale = Math.Min((double)Size / rows, (double)Size / w);
        var ox = (Size - scale * w) / 2;
        var oy = (Size - scale * rows) / 2;
        for (var y = 0; y < Size; y++)
        {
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
                    for (var c = Math.Max(0, (int)Math.Floor(sx0)); c < Math.Min(w, Math.Ceiling(sx1)); c++)
                    {
                        if (!cell[r, c0 + c]) continue;
                        var oxc = Math.Min(sx1, c + 1) - Math.Max(sx0, c);
                        if (oxc > 0) ink += oyr * oxc;
                    }
                }
                output[y * Size + x] = (float)(ink * scale * scale);
            }
        }
        return output;
    }

    /// <summary>The best soft Jaccard (Ruzicka) similarity over vertical shifts of up to one cell (0 when both are empty).</summary>
    internal static double Similarity(float[] a, float[] b)
    {
        var best = 0.0;
        for (var dy = -MaxShiftY; dy <= MaxShiftY; dy++)
            best = Math.Max(best, Shifted(a, b, dy));
        return best;
    }

    /// <summary>Sum of the smaller coverages over sum of the larger ones, <paramref name="b"/> shifted down by <paramref name="dy"/> cells.</summary>
    /// <remarks>
    /// Vectorised (SIMD over contiguous rows): a row of <paramref name="a"/> whose partner row of <paramref name="b"/>
    /// falls outside the cell adds only to the union, as in the scalar definition. Sums are taken in single precision.
    /// </remarks>
    private static double Shifted(float[] a, float[] b, int dy)
    {
        var aFrom = Math.Max(0, -dy) * Size;
        var bFrom = Math.Max(0, dy) * Size;
        var len = (Size - Math.Abs(dy)) * Size;
        var n = System.Numerics.Vector<float>.Count;
        var both = System.Numerics.Vector<float>.Zero;
        var either = System.Numerics.Vector<float>.Zero;
        var i = 0;
        var sa = new ReadOnlySpan<float>(a, aFrom, len);
        var sb = new ReadOnlySpan<float>(b, bFrom, len);
        for (; i <= len - n; i += n)
        {
            var va = new System.Numerics.Vector<float>(sa[i..]);
            var vb = new System.Numerics.Vector<float>(sb[i..]);
            both += System.Numerics.Vector.Min(va, vb);
            either += System.Numerics.Vector.Max(va, vb);
        }
        double sBoth = System.Numerics.Vector.Sum(both), sEither = System.Numerics.Vector.Sum(either);
        for (; i < len; i++)
        {
            sBoth += Math.Min(sa[i], sb[i]);
            sEither += Math.Max(sa[i], sb[i]);
        }
        // Rows of a with no partner row in b (shifted out of the cell).
        var unpaired = dy > 0 ? new ReadOnlySpan<float>(a, len, a.Length - len) : new ReadOnlySpan<float>(a, 0, aFrom);
        foreach (var v in unpaired) sEither += v;
        return sEither <= 1e-12 ? 0 : sBoth / sEither;
    }
}
