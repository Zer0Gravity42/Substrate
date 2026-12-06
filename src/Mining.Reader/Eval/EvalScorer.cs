using System.Globalization;
using Mining.Core.Ores;
using Mining.Core.Reading;

namespace Mining.Reader.Eval;

public sealed record EvalReport(int PingsExpected, int PingsExact, int WrongOre, int PanelsExpected, int PanelRowsExpected, int PanelRowsExact,
    bool GatePassed, IReadOnlyList<string> Misses, int PanelWrongValue = 0);

public static class EvalScorer
{
    public const int GatePercent = 95;
    public const double PercentTolerance = 0.005;

    // Absorbs binary rounding so a difference of exactly 0.005 is inside the tolerance.
    private const double Epsilon = 1e-9;

    private const string InertName = "Inert Materials";

    /// <summary>
    /// Scores reader output against hand labels. Misses name the 1-based case index.
    /// <para>
    /// Pings carry no positions in the labels, so each frame is paired as a multiset: reads that
    /// exactly match an expected ping (same kind, and same number for "number") are paired first.
    /// A "salvage" ping is exact only when the read has its number and interprets as Salvage;
    /// like a ship, an expected "salvage" contributes no ores.
    /// Each expected ping left over is a miss. Each read left over that interprets as Match or
    /// Complex is a wrong ore unless its ores overlap the ores of some unpaired expected number in
    /// the frame (an expected ship contributes no ores, and with no unpaired number any ore read is
    /// wrong: a ship drawn as a rock, or a phantom extra rock).
    /// </para>
    /// <para>
    /// Panel rows are compared in order; an expected row with no read row at its index is a miss.
    /// </para>
    /// <para>
    /// Gate: at least 95 % of pings exact, at least 95 % of panel rows exact (a half with nothing
    /// expected passes), no wrong ore and no wrong panel value (<see cref="PanelWrongValue"/>).
    /// </para>
    /// </summary>
    public static EvalReport Score(IReadOnlyList<(Expected Expected, IReadOnlyList<PingReading> Pings, PanelReading? Panel)> cases, OreCatalog c)
    {
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(c);

        int pingsExpected = 0, pingsExact = 0, wrongOre = 0, panelsExpected = 0, rowsExpected = 0, rowsExact = 0, wrongValue = 0;
        var misses = new List<string>();

        for (var i = 0; i < cases.Count; i++)
        {
            var (expected, reads, panel) = cases[i];
            var label = $"case {i + 1}";

            pingsExpected += expected.Pings.Count;
            var leftover = reads.ToList();
            var unmatched = new List<ExpectedPing>();
            foreach (var e in expected.Pings)
            {
                var hit = leftover.FindIndex(r => IsExact(e, r, c));
                if (hit >= 0)
                {
                    leftover.RemoveAt(hit);
                    pingsExact++;
                }
                else
                {
                    unmatched.Add(e);
                }
            }

            var leftText = leftover.Count == 0 ? "nothing" : string.Join(", ", leftover.Select(r => Describe(r, c)));
            foreach (var e in unmatched)
                misses.Add($"{label} ping: expected {Describe(e)}, read {leftText}");

            // Only pings still unpaired can excuse a leftover read: a paired ping already has its read.
            var expectedOres = unmatched
                .Where(e => IsNumber(e) && e.Number is not null)
                .SelectMany(e => SignatureMatcher.Match(c, e.Number!.Value).Select(m => m.Ore))
                .ToHashSet();
            foreach (var r in leftover)
            {
                var result = PingInterpreter.Interpret(r, c);
                if (result.State is PingState.Match or PingState.Complex
                    && !result.Candidates.Any(m => expectedOres.Contains(m.Ore)))
                {
                    wrongOre++;
                    var want = expected.Pings.Count == 0 ? "nothing" : string.Join(", ", expected.Pings.Select(Describe));
                    misses.Add($"{label} ping: WRONG ORE read {Describe(r, c)}, expected {want}");
                }
            }

            if (expected.Panel is not { } ep)
                continue;

            panelsExpected++;
            rowsExpected += ep.Rows.Count;
            var wrongValues = PanelWrongValues(ep, panel, c);
            wrongValue += wrongValues.Count;
            foreach (var w in wrongValues)
                misses.Add($"{label} panel: WRONG VALUE {w}");
            for (var k = 0; k < ep.Rows.Count; k++)
            {
                var want = ep.Rows[k];
                var got = panel is not null && k < panel.Rows.Count ? panel.Rows[k] : null;
                if (got is not null && RowMatches(want, got, c))
                {
                    rowsExact++;
                    continue;
                }

                var read = panel is null ? "no panel" : got is null ? "no row" : $"{Pct(got.Percent)}% '{got.OreText}' q{got.Quality}";
                misses.Add($"{label} panel row {k + 1}: expected {Pct(want.Percent)}% {want.Ore} q{want.Quality}, read {read}");
            }
        }

        var gate = Passes(pingsExact, pingsExpected) && Passes(rowsExact, rowsExpected) && wrongOre == 0 && wrongValue == 0;
        return new EvalReport(pingsExpected, pingsExact, wrongOre, panelsExpected, rowsExpected, rowsExact, gate, misses, wrongValue);
    }

    /// <summary>The badge as labelled ("easy", "impossible", "medium", "unknown" or empty; anything else is Other) against the reading.</summary>
    public static bool BadgeMatches(string expected, Badge read)
    {
        ArgumentNullException.ThrowIfNull(expected);
        return expected.Trim().ToLowerInvariant() switch
        {
            "easy" => read == Badge.Easy,
            "impossible" => read == Badge.Impossible,
            "medium" => read == Badge.Medium,
            "unknown" or "" => read == Badge.Unknown,
            _ => read == Badge.Other,
        };
    }

    /// <summary>
    /// Panel rows read as an ore (or inert) other than the labelled one at the same index, or read
    /// beyond the labelled rows: the miss the reader must never make. A row with an unknown name is
    /// not counted here (the validator rejects it).
    /// </summary>
    public static int PanelWrongOre(ExpectedPanel want, PanelReading? got, OreCatalog c)
    {
        ArgumentNullException.ThrowIfNull(want);
        ArgumentNullException.ThrowIfNull(c);
        if (got is null) return 0;
        var wrong = 0;
        for (var k = 0; k < got.Rows.Count; k++)
        {
            var read = c.ResolvePanelName(got.Rows[k].OreText);
            if (read.Ore is null && !read.IsInert) continue;
            if (k >= want.Rows.Count)
            {
                wrong++;
                continue;
            }
            var label = want.Rows[k].Ore.Trim();
            var same = string.Equals(label, InertName, StringComparison.OrdinalIgnoreCase)
                ? read.IsInert
                : read.Ore is not null && read.Ore == c.Find(label);
            if (!same) wrong++;
        }
        return wrong;
    }

    /// <summary>
    /// Values read cleanly but wrong, the other miss the reader must never make: on a reading that is
    /// not Unclear (it has a total SCU), a mass or SCU total other than the labelled one, and each row
    /// whose ore is the labelled one but whose percent or quality is not. Unclear readings and missing
    /// panels count nothing (they show nothing).
    /// </summary>
    public static int PanelWrongValue(ExpectedPanel want, PanelReading? got, OreCatalog c) => PanelWrongValues(want, got, c).Count;

    private static List<string> PanelWrongValues(ExpectedPanel want, PanelReading? got, OreCatalog c)
    {
        ArgumentNullException.ThrowIfNull(want);
        ArgumentNullException.ThrowIfNull(c);
        var wrong = new List<string>();
        if (got?.TotalScu is not { } scu) return wrong;
        if (got.MassKg is not { } mass || Math.Abs(mass - want.MassKg) > Epsilon)
            wrong.Add($"mass {got.MassKg?.ToString(CultureInfo.InvariantCulture) ?? "none"}, expected {want.MassKg.ToString(CultureInfo.InvariantCulture)}");
        if (Math.Abs(scu - want.TotalScu) > PercentTolerance + Epsilon)
            wrong.Add($"SCU {Pct(scu)}, expected {Pct(want.TotalScu)}");
        for (var k = 0; k < Math.Min(want.Rows.Count, got.Rows.Count); k++)
        {
            var w = want.Rows[k];
            var r = got.Rows[k];
            if (!SameOre(w, c.ResolvePanelName(r.OreText), c)) continue;
            if (r.Quality != w.Quality || Math.Abs(r.Percent - w.Percent) > PercentTolerance + Epsilon)
                wrong.Add($"row {k + 1} {w.Ore} {Pct(r.Percent)}% q{r.Quality}, expected {Pct(w.Percent)}% q{w.Quality}");
        }
        return wrong;
    }

    private static bool SameOre(ExpectedRow want, ResolvedName read, OreCatalog c)
    {
        if (string.Equals(want.Ore.Trim(), InertName, StringComparison.OrdinalIgnoreCase))
            return read.IsInert;
        var ore = c.Find(want.Ore.Trim());
        return ore is not null && read.Ore == ore;
    }

    private static bool Passes(int exact, int expected) => expected == 0 || exact * 100L >= GatePercent * (long)expected;

    private static bool IsNumber(ExpectedPing e) => string.Equals(e.Kind, "number", StringComparison.OrdinalIgnoreCase);

    private static bool IsShip(ExpectedPing e) => string.Equals(e.Kind, "ship", StringComparison.OrdinalIgnoreCase);

    private static bool IsSalvage(ExpectedPing e) => string.Equals(e.Kind, "salvage", StringComparison.OrdinalIgnoreCase);

    private static bool IsExact(ExpectedPing e, PingReading r, OreCatalog c)
    {
        if (IsShip(e))
            return r.Kind == PingReadKind.Ship;
        var sameNumber = r.Kind == PingReadKind.Number && r.Number is not null && r.Number == e.Number;
        if (IsSalvage(e))
            return sameNumber && PingInterpreter.Interpret(r, c).State is PingState.Salvage or PingState.Ground;
        return IsNumber(e) && sameNumber;
    }

    private static bool RowMatches(ExpectedRow want, CompositionRow got, OreCatalog c)
    {
        if (got.Quality != want.Quality || Math.Abs(got.Percent - want.Percent) > PercentTolerance + Epsilon)
            return false;

        return SameOre(want, c.ResolvePanelName(got.OreText), c);
    }

    private static string Describe(ExpectedPing e) =>
        IsNumber(e) ? e.Number?.ToString(CultureInfo.InvariantCulture) ?? "number ?"
        : IsSalvage(e) ? $"salvage {e.Number?.ToString(CultureInfo.InvariantCulture) ?? "?"}"
        : e.Kind;

    private static string Describe(PingReading r, OreCatalog c)
    {
        var result = PingInterpreter.Interpret(r, c);
        var text = r.Kind switch
        {
            PingReadKind.Ship => "ship",
            PingReadKind.Number when r.Number is int n => n.ToString(CultureInfo.InvariantCulture),
            _ => $"unclear '{r.Raw}'",
        };
        if (result.Candidates.Count == 0)
            return r.Kind == PingReadKind.Number ? $"{text} ({result.State})" : text;
        var ores = string.Join(" / ", result.Candidates.Select(m => $"{m.Ore.Name} x{m.Count}"));
        return $"{text} ({result.State} {ores})";
    }

    private static string Pct(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}
