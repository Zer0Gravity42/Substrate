using Mining.Core.Ores;
using Mining.Core.Reading;

namespace Mining.Core.Pipeline;

/// <summary>
/// The rock's physical checks (the reference method). A mass gives a volume only between <see cref="MinKgPerScu"/> and
/// <see cref="MaxKgPerScu"/> kg an SCU (a figure under one SCU, "m SCU", is already in SCU when it gets here). A rock is impossible above
/// <see cref="LargestScu"/> SCU or lighter than <see cref="LightestKgPerScu"/> kg an SCU (the ore catalog holds no
/// densities, so the "heavier than its densest part" bound is not checked). A panel whose mass equals its volume with
/// resistance and instability both 0 has not been scanned yet, unless the rock is ice.
/// </summary>
public static class RockChecks
{
    public const double MinKgPerScu = 50, MaxKgPerScu = 5000;
    public const double LargestScu = 59.22 + 0.08;
    public const double LightestKgPerScu = 142.857 * 0.99;

    public static double? VolumeOfMass(double kg, double shownScu)
    {
        if (!(kg > 0) || !(shownScu > 0)) return null;
        return kg / shownScu is >= MinKgPerScu and <= MaxKgPerScu ? shownScu : null;
    }

    public static bool Impossible(PanelReading r)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (r.TotalScu is not { } scu) return false;
        if (scu > LargestScu + 1e-9) return true;
        return r.MassKg is { } kg && scu > 0 && kg / scu < LightestKgPerScu - 1e-9;
    }

    /// <summary>
    /// Whether a composition row's quality is none of the values its ore comes in (a misread, or a patch that changed
    /// them). Inert rows (quality 0) and ores the table does not know are not checked.
    /// </summary>
    public static bool QualityOffBand(PanelReading r, OreCatalog catalog, OreQualities qualities)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(qualities);
        foreach (var row in r.Rows ?? [])
        {
            if (row.Quality <= 0) continue;
            if (catalog.ResolvePanelName(row.OreText).Ore is { } ore && !qualities.Fits(ore.Name, row.Quality))
                return true;
        }
        return false;
    }

    public static bool NotScannedYet(PanelReading r, OreCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(catalog);
        if (r.MassKg is not { } kg || r.TotalScu is not { } scu || Math.Abs(kg - scu) > 1) return false;
        if (r.ResistancePct is not 0 || r.Instability is not 0) return false;
        var ore = r.Rows.Select(x => catalog.ResolvePanelName(x.OreText).Ore).FirstOrDefault(o => o is not null);
        return ore is null || !string.Equals(ore.Name, "Ice", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// An impossible reading is believed only after <see cref="Looks"/> identical looks in a row. So is a quality that is none of
/// its ore's values, when a catalog and a quality table are given: a misread does not hold that long, and a patch may have
/// changed the values.
/// </summary>
public sealed class LookCheck(OreCatalog? catalog = null, OreQualities? qualities = null)
{
    public const int Looks = 8;
    private string? _key;
    private int _count;

    public bool Accept(PanelReading r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var key = PanelKeys.Content(r);
        _count = key == _key ? _count + 1 : 1;
        _key = key;
        var doubtful = RockChecks.Impossible(r) || (catalog is not null && qualities is not null && RockChecks.QualityOffBand(r, catalog, qualities));
        return !doubtful || _count >= Looks;
    }
}

/// <summary>A mass one numeral off the last one shown is held back until a second identical look.</summary>
public sealed class MassCheck
{
    private double? _shown;
    private double? _held;

    /// <summary>True when this mass is held back (not shown this look).</summary>
    public bool Hold(double mass)
    {
        if (_shown is { } last && mass != last && OneNumeralOff(last, mass) && _held != mass)
        {
            _held = mass;
            return true;
        }
        _held = null;
        _shown = mass;
        return false;
    }

    private static bool OneNumeralOff(double a, double b)
    {
        var x = a.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        var y = b.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        return x.Length == y.Length && x.Zip(y).Count(p => p.First != p.Second) == 1;
    }
}

/// <summary>The hold rules for a settled panel: impossible figures wait for <see cref="LookCheck.Looks"/> identical looks, a one-numeral mass change for a second look.</summary>
public sealed class RockHold(OreCatalog? catalog = null, OreQualities? qualities = null)
{
    private readonly LookCheck _looks = new(catalog, qualities);
    private readonly MassCheck _mass = new();

    public PanelReading? Check(PanelReading? r)
    {
        if (r is null) return null;
        if (!_looks.Accept(r)) return null;
        return r.MassKg is { } m && _mass.Hold(m) ? null : r;
    }
}
