using Mining.Core.Ores;
using Mining.Core.Reading;

namespace Mining.Core.Analysis;

/// <summary>One composition row converted to SCU. Scu is rounded to 2 dp.</summary>
public sealed record ScuRow(string OreName, bool IsInert, double Percent, int Quality, double Scu, PixelRect Bounds);

/// <summary>Rows in panel order; Top is the largest-SCU non-inert row (null if none); the pipeline swaps it for the most profitable row when prices are known.</summary>
public sealed record PanelSummary(IReadOnlyList<ScuRow> Rows, ScuRow? Top);

public static class ScuCalculator
{
    public const string InertName = "Inert";

    /// <summary>
    /// Converts each row's percentage of TotalScu into SCU. Rows of the same ore stay separate
    /// (they differ in quality). Callers must check <see cref="PanelValidator"/> first.
    /// </summary>
    public static PanelSummary Summarise(PanelReading p, OreCatalog c)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(c);

        var total = p.TotalScu ?? throw new ArgumentException("Panel has no total SCU; validate it first.", nameof(p));

        var rows = new List<ScuRow>(p.Rows.Count);
        ScuRow? top = null;
        foreach (var row in p.Rows)
        {
            var name = c.ResolvePanelName(row.OreText);
            var oreName = name.IsInert ? InertName : name.Ore?.Name ?? row.OreText.Trim();
            var scu = Math.Round(row.Percent / 100.0 * total, 2, MidpointRounding.AwayFromZero);

            var scuRow = new ScuRow(oreName, name.IsInert, row.Percent, row.Quality, scu, row.Bounds);
            rows.Add(scuRow);

            if (!scuRow.IsInert && (top is null || scuRow.Scu > top.Scu))
                top = scuRow;
        }

        return new PanelSummary(rows.AsReadOnly(), top);
    }
}
