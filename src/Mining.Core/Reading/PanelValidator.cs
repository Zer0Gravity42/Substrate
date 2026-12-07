using System.Globalization;
using Mining.Core.Ores;

namespace Mining.Core.Reading;

/// <summary>Sanity checks a panel reading before any SCU maths is shown.</summary>
public static class PanelValidator
{
    public const int MinQuality = 0;
    public const int MaxQuality = 1000;

    /// <summary>Percentages must sum to 100 within this many points, boundary included.</summary>
    public const double SumTolerance = 1.0;

    /// <summary>
    /// The plausible mass per SCU of a rock, kg. The ore catalog holds no densities, so this is a generous bound that
    /// catches gross misreads only: a mass or SCU off by a factor of about 100 or more (two digits lost or added, a
    /// lost decimal point in the SCU), and a single-digit error (a factor of 10) only when it carries the ratio out
    /// of the band (50-5000, the reference method's). Measured on the labelled panels: 143 kg/SCU (Hyun ice rocks, three panels) to 1639 kg/SCU
    /// (Argo Savrilium rock); Bexalite rocks 653-816. So a single dropped mass digit is caught on the ice rocks
    /// (143 -> 14) but NOT on the others (653 -> 65, 816 -> 82, 1481 -> 148, 1639 -> 164 all pass), and a single added
    /// digit is caught on the Savrilium rocks (1639 -> 16390) but NOT on the others (143 -> 1430 passes). Exact numbers
    /// come from the two readers agreeing; this check is only a backstop against grossly wrong pairs.
    /// </summary>
    public const double MinKgPerScu = Pipeline.RockChecks.MinKgPerScu;

    /// <inheritdoc cref="MinKgPerScu"/>
    public const double MaxKgPerScu = Pipeline.RockChecks.MaxKgPerScu;

    // Absorbs binary rounding so a sum printed as exactly 99.00 or 101.00 is accepted.
    private const double Epsilon = 1e-9;

    private static readonly PanelValidation Valid = new(true, null);

    /// <summary>Whether a mass (kg) is consistent with a total SCU: between <see cref="MinKgPerScu"/> and <see cref="MaxKgPerScu"/> kg per SCU.</summary>
    public static bool MassFitsScu(double massKg, double totalScu)
    {
        if (!double.IsFinite(massKg) || !double.IsFinite(totalScu) || massKg <= 0 || totalScu <= 0) return false;
        var perScu = massKg / totalScu;
        return perScu >= MinKgPerScu && perScu <= MaxKgPerScu;
    }

    public static PanelValidation Validate(PanelReading p, OreCatalog c)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(c);

        if (p.TotalScu is not { } total || !double.IsFinite(total) || total <= 0)
            return Invalid("Total SCU is missing or not positive.");

        if (p.MassKg is { } mass && !MassFitsScu(mass, total))
            return Invalid($"Mass {Format(mass)} kg does not fit {Format(total)} SCU (a misread).");

        if (Pipeline.RockChecks.NotScannedYet(p, c))
            return Invalid("The rock is not scanned yet (mass as volume, no resistance or instability).");

        if (p.Rows is null || p.Rows.Count == 0)
            return Invalid("No composition rows.");

        double sum = 0;
        foreach (var row in p.Rows)
        {
            if (!double.IsFinite(row.Percent) || row.Percent < 0 || row.Percent > 100)
                return Invalid($"Percentage {Format(row.Percent)} for '{row.OreText}' is out of range.");

            if (row.Quality < MinQuality || row.Quality > MaxQuality)
                return Invalid($"Quality {row.Quality} for '{row.OreText}' is outside {MinQuality}-{MaxQuality}.");

            var name = c.ResolvePanelName(row.OreText);
            if (name.Ore is null && !name.IsInert)
                return Invalid($"Unknown ore name '{row.OreText}'.");

            sum += row.Percent;
        }

        if (Math.Abs(sum - 100.0) > SumTolerance + Epsilon)
            return Invalid($"Percentages sum to {Format(sum)}, not 100.");

        return Valid;
    }

    private static PanelValidation Invalid(string reason) => new(false, reason);

    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
