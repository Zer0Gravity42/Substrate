using System.Text;
using Mining.Reader.Templates;

namespace Mining.Reader.Panel;

/// <summary>
/// One character read from panel text: the character ('?' when doubtful), its score, its ink, whether
/// a word gap precedes it, the gap to the previous character in pixels, and the runner-up character
/// with the lead over it (null and 1 when not known).
/// </summary>
public sealed record PanelChar(char Char, double Score, IReadOnlyList<(int X, int Y)> Pixels, bool SpaceBefore, int GapBefore = 0,
    string? RunnerUp = null, double Lead = 1.0)
{
    public bool IsDoubtful => Char == '?';
}

/// <summary>A panel line as read: its characters left to right.</summary>
public sealed record PanelLineRead(PanelLine Line, IReadOnlyList<PanelChar> Chars)
{
    /// <summary>The characters with no spaces ('?' for a doubtful one).</summary>
    public string Compact => string.Concat(Chars.Select(c => c.Char));

    /// <summary>The characters with a space wherever a word gap was seen.</summary>
    public string Spaced => string.Concat(Chars.Select(c => (c.SpaceBefore ? " " : "") + c.Char));

    public bool AllConfident => Chars.Count > 0 && Chars.All(c => !c.IsDoubtful);

    /// <summary>The lowest score of the characters (0 for a line with none).</summary>
    public double MinScore => Chars.Count == 0 ? 0 : Chars.Min(c => c.Score);

    /// <summary>
    /// The line split into fields at gaps wider than <paramref name="gapHeights"/> cap heights (a label
    /// and its value sit far apart; letters and digits of one field are close).
    /// </summary>
    public IReadOnlyList<IReadOnlyList<PanelChar>> Fields(double gapHeights)
    {
        var fields = new List<IReadOnlyList<PanelChar>>();
        var current = new List<PanelChar>();
        foreach (var c in Chars)
        {
            if (current.Count > 0 && c.GapBefore > gapHeights * Line.Height)
            {
                fields.Add(current);
                current = [];
            }
            current.Add(c);
        }
        if (current.Count > 0) fields.Add(current);
        return fields;
    }
}

/// <summary>
/// Reads a panel line by template matching (<see cref="PanelMatcher"/>). Kerned letters can touch (one
/// piece holding two or three characters) and a bold % can come apart, so pieces are grouped and split
/// by the templates themselves: the line is read as the sequence of units (a piece, two or three
/// neighbouring pieces joined, or a piece cut in two or three at its thinnest columns) in which as few
/// units as possible are doubtful, every other unit matching one character at or above the floor and
/// clear of every other character by the margin, and then the weakest unit is strongest. A piece is
/// joined or cut only when it does not read whole. A doubtful unit reads '?': a character is never
/// guessed.
/// </summary>
public sealed class PanelText
{
    /// <summary>Most pieces joined into one character (a % in up to three parts).</summary>
    public const int MaxJoin = 3;

    /// <summary>Most characters one piece is cut into.</summary>
    public const int MaxCut = 3;

    // Relative to the line's cap height H.
    private const double MaxUnitWidth = 1.7;   // the widest character (%) is about 1.3 H
    private const double MinCutWidth = 0.7;    // narrower pieces are never cut
    private const double MinCutMedians = 1.25; // nor pieces under 1.25 times the line's median piece width (one letter)
    private const double MaxCutWidth = 2.6;    // nor pieces over 2.6 H: wider than three characters fit (measured Hyun merges: two digits 1.5 H, four letters 3.3 H); cutting them is the bulk of the read time
    private const int CutCandidates = 4;       // the thinnest interior columns tried as cuts
    private const int MinCutSide = 2;          // each side of a cut keeps at least this many columns
    private const double FieldGap = 0.8;       // harvesting: a gap this wide separates fields (label, value)
    private const double TrailingGap = FieldGap; // harvesting: pieces past such a gap after the label's last character are scenery

    private readonly PanelMatcher _matcher;
    private readonly double _floor;
    private readonly double _margin;

    public PanelText(TemplateSet set, double floor, double margin)
        : this(new PanelMatcher(set ?? throw new ArgumentNullException(nameof(set))), floor, margin)
    {
    }

    /// <summary>Shares a matcher (and its prepared templates) between readers.</summary>
    public PanelText(PanelMatcher matcher, double floor, double margin)
    {
        ArgumentNullException.ThrowIfNull(matcher);
        _matcher = matcher;
        _floor = floor;
        _margin = margin;
    }

    private sealed record Unit(char Char, double Score, List<(int X, int Y)> Pixels, string? RunnerUp = null, double Lead = 1.0);

    /// <summary>A reading of a prefix of the pieces: doubtful units, weakest confident score, unit count.</summary>
    private sealed record Path(int Doubtful, double Min, int Units, List<Unit> Items);

    public PanelLineRead Read(PanelLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var pieces = line.Glyphs;
        var n = pieces.Count;
        var h = line.Height;
        var best = new Path?[n + 1];
        best[0] = new Path(0, 1.0, 0, []);

        for (var i = 0; i < n; i++)
        {
            if (best[i] is not { } from) continue;

            // A piece that reads whole is one character; only a piece that does not is joined or cut.
            var alone = pieces[i].Pixels.ToList();
            if (Match(line, alone) is { } single)
            {
                Relax(best, i + 1, from, [single]);
                continue;
            }
            Relax(best, i + 1, from, [new Unit('?', Score(line, alone), alone)]);
            for (var j = i + 2; j <= Math.Min(n, i + MaxJoin); j++)
            {
                var pixels = pieces.Skip(i).Take(j - i).SelectMany(p => p.Pixels).ToList();
                if (Width(pixels) > MaxUnitWidth * h) break;
                if (Match(line, pixels) is { } unit) Relax(best, j, from, [unit]);
            }
            if (Cuttable(line, pieces[i]) && Cut(line, alone, MaxCut) is { } parts)
                Relax(best, i + 1, from, parts);
        }

        var chars = new List<PanelChar>();
        var previousRight = int.MinValue;
        foreach (var u in best[n]!.Items)
        {
            var left = u.Pixels.Min(q => q.X);
            var space = pieces.Any(p => p.SpaceBefore && p.Bounds.X == left);
            var gap = previousRight == int.MinValue ? 0 : left - previousRight - 1;
            chars.Add(new PanelChar(u.Char, u.Score, u.Pixels, space, gap, u.RunnerUp, u.Lead));
            previousRight = u.Pixels.Max(q => q.X);
        }
        return new PanelLineRead(line, chars);
    }

    private static void Relax(Path?[] best, int to, Path from, List<Unit> units)
    {
        var doubtful = from.Doubtful + units.Count(u => u.Char == '?');
        var min = Math.Min(from.Min, units.Where(u => u.Char != '?').Select(u => u.Score).DefaultIfEmpty(1.0).Min());
        var count = from.Units + units.Count;
        if (best[to] is { } cur
            && (cur.Doubtful < doubtful
                || (cur.Doubtful == doubtful && (cur.Min > min || (cur.Min == min && cur.Units <= count)))))
            return;
        best[to] = new Path(doubtful, min, count, [.. from.Items, .. units]);
    }

    /// <summary>Whether a piece is wide enough to be two or more letters touching (at least 0.7 H and 1.25 times the line's median piece) and narrow enough to be at most three (2.6 H).</summary>
    private static bool Cuttable(PanelLine line, PanelGlyph piece)
    {
        var widths = line.Glyphs.Where(g => g.Bounds.Height > 0.6 * line.Height).Select(g => g.Bounds.Width).Order().ToList();
        var median = widths.Count > 0 ? widths[widths.Count / 2] : line.Height;
        return piece.Bounds.Width >= MinCutWidth * line.Height && piece.Bounds.Width >= MinCutMedians * median
            && piece.Bounds.Width <= MaxCutWidth * line.Height;
    }

    private static int Width(List<(int X, int Y)> pixels) => pixels.Max(q => q.X) - pixels.Min(q => q.X) + 1;

    /// <summary>The character the ink reads as (<see cref="PanelMatcher.Read"/>), or null when it is under the floor, too close to another character (by the margin, or by <see cref="PanelMatcher.LookalikeMargin"/> for a look-alike), or not one character.</summary>
    private Unit? Match(PanelLine line, List<(int X, int Y)> pixels)
    {
        if (pixels.Count == 0) return null;
        var name = _matcher.Read(PanelLocator.CellOf(line, pixels), _floor, _margin, out var score, out var runnerUp, out var lead);
        if (name is null || name.Length != 1) return null;
        return new Unit(name[0], score, pixels, runnerUp, lead);
    }

    private double Score(PanelLine line, List<(int X, int Y)> pixels)
    {
        if (pixels.Count == 0) return 0;
        _matcher.Best(PanelLocator.CellOf(line, pixels), out var score, out _);
        return Math.Max(0, score);
    }

    /// <summary>
    /// The piece read as two (or up to <paramref name="maxParts"/>) characters, cut at one of its thinnest
    /// interior columns (the column dropped, or given to either side), every part confident; the cut
    /// whose weakest part is strongest wins. Null when no cut reads.
    /// </summary>
    private List<Unit>? Cut(PanelLine line, List<(int X, int Y)> pixels, int maxParts)
    {
        if (maxParts < 2) return null;
        var l = pixels.Min(q => q.X);
        var r = pixels.Max(q => q.X);
        var ink = new int[r - l + 1];
        foreach (var (x, _) in pixels) ink[x - l]++;
        var cuts = Enumerable.Range(l + MinCutSide, Math.Max(0, r - l + 1 - 2 * MinCutSide))
            .OrderBy(c => ink[c - l]).ThenBy(c => Math.Abs(c - (l + r) / 2.0))
            .Take(CutCandidates)
            .ToList();

        List<Unit>? best = null;
        var bestMin = double.NegativeInfinity;
        foreach (var c in cuts)
            foreach (var (leftMax, rightMin) in new[] { (c - 1, c + 1), (c, c + 1), (c - 1, c) })
            {
                var left = pixels.Where(q => q.X <= leftMax).ToList();
                var right = pixels.Where(q => q.X >= rightMin).ToList();
                if (left.Count == 0 || right.Count == 0) continue;
                if (Match(line, left) is not { } a) continue;
                var rest = Match(line, right) is { } b ? [b] : Cut(line, right, maxParts - 1);
                if (rest is null) continue;
                var min = Math.Min(a.Score, rest.Min(u => u.Score));
                if (min > bestMin)
                {
                    bestMin = min;
                    best = [a, .. rest];
                }
            }
        return best;
    }

    /// <summary>Characters drawn narrow (a stroke or a dot).</summary>
    public const string NarrowCharacters = "I1.:()";

    /// <summary>Characters drawn wider than the rest.</summary>
    public const string WideCharacters = "%MW";

    /// <summary>
    /// For harvesting: the pieces of a line paired with <paramref name="text"/> (spaces ignored), or null
    /// when they cannot be paired one to one. Equal counts are not enough: a merged pair and a split %
    /// in one line cancel out. So every piece must also be about as wide as its character: no piece wider
    /// than 1.3 times the median piece of its field (fields split at gaps over 0.8 H: a label and its
    /// value can differ in weight) unless its character is wide (% M W), and no piece narrower
    /// than 0.6 times the median unless its character is narrow (I 1 . : parentheses).
    /// </summary>
    public static IReadOnlyList<(char Char, PanelGlyph Piece)>? PairOneToOne(PanelLine line, string text, bool lenient = false)
    {
        ArgumentNullException.ThrowIfNull(line);
        var chars = text.Where(ch => ch != ' ').ToList();
        if (chars.Count != line.Glyphs.Count || chars.Count == 0) return null;
        if (lenient) return chars.Select((ch, i) => (ch, line.Glyphs[i])).ToList();   // a font whose capitals are wide (the Gatac's O and M): the count is the proof
        // Medians per field (label and value can be drawn in different weights), fields split at wide gaps.
        var fieldOf = new int[line.Glyphs.Count];
        for (var i = 1; i < line.Glyphs.Count; i++)
        {
            var gap = line.Glyphs[i].Bounds.X - (line.Glyphs[i - 1].Bounds.X + line.Glyphs[i - 1].Bounds.Width);
            fieldOf[i] = fieldOf[i - 1] + (gap > FieldGap * line.Height ? 1 : 0);
        }
        for (var i = 0; i < chars.Count; i++)
        {
            var widths = line.Glyphs.Where((_, j) => fieldOf[j] == fieldOf[i]).Select(g => g.Bounds.Width).Order().ToList();
            var median = widths[widths.Count / 2];
            var w = line.Glyphs[i].Bounds.Width;
            if (w > 1.3 * median && !WideCharacters.Contains(chars[i], StringComparison.Ordinal)) return null;
            if (w < 0.6 * median && !NarrowCharacters.Contains(chars[i], StringComparison.Ordinal)) return null;
        }
        return chars.Select((ch, i) => (ch, line.Glyphs[i])).ToList();
    }

    /// <summary>
    /// For harvesting only, where the text is known: pairs the line's ink with <paramref name="label"/>
    /// (spaces ignored), each character taking one piece, two or three joined pieces, or a part of a
    /// piece cut at its thinnest columns, scoring each unit against the templates of its own character
    /// only. A unit that the free best match reads confidently (at or above the floor) and unambiguously
    /// (clear by the margin) as a different character is refused. The pairing whose weakest unit is strongest wins; null when no pairing has every unit at
    /// <paramref name="minScore"/> or above, or some character has no template yet.
    /// </summary>
    public IReadOnlyList<(char Char, List<(int X, int Y)> Pixels, double Score)>? Align(PanelLine line, string label, double minScore)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(label);
        var chars = label.Where(ch => ch != ' ').ToArray();
        var trained = _matcher.Set.TrainedNames;
        if (chars.Length == 0 || chars.Any(ch => !trained.Contains(ch.ToString()))) return null;

        var pieces = line.Glyphs;
        var n = pieces.Count;
        var k = chars.Length;
        var h = line.Height;
        var best = new (double Min, List<(char, List<(int X, int Y)>, double)> Items)?[n + 1, k + 1];
        best[0, 0] = (1.0, []);

        // A unit the reader would read, confidently and unambiguously, as a different character than its
        // label is refused (-1): it is mislabelled. A look-alike scoring higher without being a clear
        // read (another weight or colour of the same character) is kept.
        double Score(List<(int X, int Y)> px, char ch)
        {
            if (px.Count == 0) return -1;
            var cell = PanelLocator.CellOf(line, px);
            var free = _matcher.Best(cell, out var freeScore, out var freeRunnerUp);
            if (free is not null && free.Name != ch.ToString() && freeScore >= _floor && freeScore - freeRunnerUp >= _margin) return -1;
            return _matcher.ScoreFor(cell, ch.ToString());
        }

        void Relax(int i, int c, (double Min, List<(char, List<(int X, int Y)>, double)> Items) from, List<(char, List<(int X, int Y)>, double)> units)
        {
            var min = Math.Min(from.Min, units.Min(u => u.Item3));
            if (min < minScore) return;
            if (best[i, c] is { } cur && cur.Min >= min) return;
            best[i, c] = (min, [.. from.Items, .. units]);
        }

        for (var i = 0; i < n; i++)
            for (var c = 0; c < k; c++)
            {
                if (best[i, c] is not { } from) continue;
                for (var j = 1; j <= MaxJoin && i + j <= n; j++)
                {
                    var px = pieces.Skip(i).Take(j).SelectMany(p => p.Pixels).ToList();
                    if (j > 1 && Width(px) > MaxUnitWidth * h) break;
                    Relax(i + j, c + 1, from, [(chars[c], px, Score(px, chars[c]))]);
                }
                for (var m = 2; m <= MaxCut && c + m <= k && Cuttable(line, pieces[i]); m++)
                    if (CutAs(line, pieces[i].Pixels.ToList(), chars[c..(c + m)], Score) is { } parts)
                        Relax(i + 1, c + m, from, parts);
            }

        // Pieces after the last character are allowed only past a field gap (scenery beyond a value).
        for (var t = n; t > 0; t--)
        {
            var tailOk = t == n || pieces[t].Bounds.X - (pieces[t - 1].Bounds.X + pieces[t - 1].Bounds.Width) > TrailingGap * h;
            if (tailOk && best[t, k] is { } done) return done.Items;
        }
        return null;
    }

    /// <summary>A piece cut into exactly <paramref name="chars"/>.Length parts, each scored as its character; the cut whose weakest part is strongest.</summary>
    private static List<(char, List<(int X, int Y)>, double)>? CutAs(PanelLine line, List<(int X, int Y)> pixels, char[] chars,
        Func<List<(int X, int Y)>, char, double> score)
    {
        if (chars.Length == 1) return [(chars[0], pixels, score(pixels, chars[0]))];
        var l = pixels.Min(q => q.X);
        var r = pixels.Max(q => q.X);
        if (r - l + 1 < 2 * MinCutSide + 1) return null;
        var ink = new int[r - l + 1];
        foreach (var (x, _) in pixels) ink[x - l]++;
        var cuts = Enumerable.Range(l + MinCutSide, Math.Max(0, r - l + 1 - 2 * MinCutSide))
            .OrderBy(c => ink[c - l]).ThenBy(c => Math.Abs(c - (l + (r - l) / (double)chars.Length)))
            .Take(CutCandidates)
            .ToList();
        List<(char, List<(int X, int Y)>, double)>? best = null;
        var bestMin = double.NegativeInfinity;
        foreach (var c in cuts)
            foreach (var (leftMax, rightMin) in new[] { (c - 1, c + 1), (c, c + 1), (c - 1, c) })
            {
                var left = pixels.Where(q => q.X <= leftMax).ToList();
                var right = pixels.Where(q => q.X >= rightMin).ToList();
                if (left.Count == 0 || right.Count == 0) continue;
                var first = score(left, chars[0]);
                if (CutAs(line, right, chars[1..], score) is not { } rest) continue;
                var min = Math.Min(first, rest.Min(u => u.Item3));
                if (min <= bestMin) continue;
                bestMin = min;
                best = [(chars[0], left, first), .. rest];
            }
        return best;
    }

    /// <summary>Debug: each piece's two best characters and scores, e.g. "S .93 5 .90".</summary>
    public string Explain(PanelLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var parts = new List<string>();
        foreach (var p in line.Glyphs)
        {
            var ranked = _matcher.Ranked(PanelLocator.CellOf(line, p.Pixels)).Take(2).ToList();
            parts.Add($"[w{p.Bounds.Width} " + string.Join(" ", ranked.Select(v => $"{v.Name} {v.Score:.00}")) + "]");
        }
        return string.Join(" ", parts);
    }

    /// <summary>Debug text of a line read.</summary>
    public static string Describe(PanelLineRead r)
    {
        var sb = new StringBuilder();
        foreach (var c in r.Chars) sb.Append(c.SpaceBefore ? " " : "").Append(c.Char);
        return $"{sb} (min {r.MinScore:0.000})";
    }
}
