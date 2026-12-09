using System.Globalization;

namespace Mining.Reader.Panel.Shape;

/// <summary>
/// The rock list's shares are a whole: the game prints them to two places and they add to 100 (to within the rounding of
/// a few rows). At a small size a 6 or an 8 reads as a 0 with only a hair between them, so when the shares do not add up
/// this tries the numerals that were nearly as likely: up to two changes, kept only when the sum then comes right and one
/// fix is clearly the likeliest. Nothing is changed when the shares already add up or no single fix stands out.
/// </summary>
public static class ShareRepair
{
    /// <summary>How far from 100 the sum of the printed shares may be, per share: each is cut or rounded to a hundredth (measured: four shares summing to 99.97).</summary>
    public const double ToleranceEach = 0.012;

    /// <summary>A numeral is a candidate when its likeness is within this of the one read.</summary>
    public const float Reach = 0.12f;

    /// <summary>The cheapest fix must lead the next different one by this much (summed likeness given up).</summary>
    public const float Lead = 0.03f;

    /// <param name="texts">Each share as read, e.g. "11.00%".</param>
    /// <param name="likeness">For each share, the likeness of each of its numerals (in order) to 0-9.</param>
    /// <returns>The corrected shares, or null when no change is called for or none is clear.</returns>
    public static IReadOnlyList<double>? Repair(IReadOnlyList<string> texts, IReadOnlyList<IReadOnlyList<float[]>> likeness)
    {
        if (texts.Count < 2 || texts.Count != likeness.Count) return null;
        var figures = texts.Select(t => t.TrimEnd('%').ToCharArray()).ToList();
        var original = figures.Select(f => Value(f)).ToList();
        if (original.Any(v => v is null)) return null;
        var sum = original.Sum(v => v!.Value);
        var tolerance = ToleranceEach * texts.Count;
        if (Math.Abs(sum - 100) <= tolerance) return null;

        // every numeral that has a close rival: (share, position in the text, rival, cost)
        var swaps = new List<(int Share, int At, char Digit, float Cost)>();
        for (var i = 0; i < figures.Count; i++)
        {
            var d = 0;
            for (var at = 0; at < figures[i].Length; at++)
            {
                if (!char.IsAsciiDigit(figures[i][at])) continue;
                if (d >= likeness[i].Count) break;
                var look = likeness[i][d++];
                var read = figures[i][at] - '0';
                for (var rival = 0; rival < 10; rival++)
                    if (rival != read && look[rival] >= look[read] - Reach)
                        swaps.Add((i, at, (char)('0' + rival), look[read] - look[rival]));
            }
        }
        if (swaps.Count == 0) return null;

        var fixes = new List<(float Cost, double[] Values)>();
        void Try(params int[] chosen)
        {
            var copy = figures.Select(f => (char[])f.Clone()).ToList();
            float cost = 0;
            foreach (var k in chosen)
            {
                copy[swaps[k].Share][swaps[k].At] = swaps[k].Digit;
                cost += swaps[k].Cost;
            }
            var values = copy.Select(Value).ToList();
            if (values.Any(v => v is null)) return;
            if (Math.Abs(values.Sum(v => v!.Value) - 100) > tolerance) return;
            fixes.Add((cost, values.Select(v => v!.Value).ToArray()));
        }
        for (var a = 0; a < swaps.Count; a++)
        {
            Try(a);
            for (var b = a + 1; b < swaps.Count; b++)
                if (swaps[b].Share != swaps[a].Share || swaps[b].At != swaps[a].At) Try(a, b);
        }
        if (fixes.Count == 0) return null;
        fixes.Sort((x, y) => x.Cost.CompareTo(y.Cost));
        var best = fixes[0];
        foreach (var other in fixes.Skip(1))
            if (!other.Values.SequenceEqual(best.Values) && other.Cost - best.Cost < Lead) return null;
        return best.Values;
    }

    // A share's value, or null when it is not a figure of two places ("dd.dd", a leading zero only for "0.dd").
    private static double? Value(char[] figure)
    {
        var t = new string(figure);
        var dot = t.IndexOf('.');
        if (dot is < 1 or > 3 || t.Length != dot + 3) return null;
        if (dot > 1 && t[0] == '0') return null;
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}
