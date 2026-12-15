using Mining.Core.Config;

namespace Mining.Core.Pricing;

/// <summary>The refinery methods the yield estimate considers, with their default base yields.</summary>
public static class RefineryMethods
{
    public const string Dinyx = "Dinyx Solventation", Pyrometric = "Pyrometric Chromalysis", Ferron = "Ferron Exchange";

    /// <summary>The refinery shown first in the app: the user's home station.</summary>
    public const string DefaultStation = "Refinement Center - Levski";

    /// <summary>The three highest-yield methods.</summary>
    public static IReadOnlyList<string> TopYield { get; } = [Dinyx, Pyrometric, Ferron];

    /// <summary>
    /// Base yield in percent of the ore SCU per method since patch 4.5 (high-tier methods 45 %; the moderate and low
    /// tiers would be 38.25 and 31.5). A station bonus multiplies it. Checked against one Levski Ferron Exchange order.
    /// </summary>
    public static IReadOnlyDictionary<string, double> DefaultBaseYields { get; } =
        new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            [Dinyx] = 45,
            [Ferron] = 45,
            [Pyrometric] = 45,
        };
}

/// <summary>Expected refinery yield of an ore: best method base yield times (1 + the station bonus / 100), kept within 0..100.</summary>
public static class RefineryYield
{
    /// <summary>
    /// clamp(max over <see cref="RefineryMethods.TopYield"/> of base yield x (1 + modifier / 100), 0, 100). A method's base
    /// yield is the user's value when it is finite and within 0..100, else the default. The modifier is the
    /// user's override for (station, ore) when finite, else the UEX value, else 0. The station is
    /// <see cref="Settings.RefineryStation"/>, or <see cref="RefineryMethods.DefaultStation"/> when blank.
    /// All keys are matched case-insensitively (and trimmed), whatever the dictionaries' comparers.
    /// </summary>
    public static double PercentFor(string oreName, Settings settings, StationModifiers? uex) =>
        PercentFor(oreName, settings, uex, null, null);

    /// <summary>
    /// The same estimate for a named station and method, as a finished order recorded them: a method among
    /// <see cref="RefineryMethods.TopYield"/> uses only its own base yield, any other (or null) the best one; a non-blank
    /// <paramref name="station"/> replaces <see cref="Settings.RefineryStation"/>.
    /// </summary>
    public static double PercentFor(string oreName, Settings settings, StationModifiers? uex, string? station, string? method)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var best = double.MinValue;
        var named = RefineryMethods.TopYield.FirstOrDefault(m => string.Equals(m, method?.Trim(), StringComparison.OrdinalIgnoreCase));
        foreach (var m in named is null ? RefineryMethods.TopYield : [named])
            best = Math.Max(best, BaseYield(m, settings.MethodBaseYields));

        station = !string.IsNullOrWhiteSpace(station) ? station.Trim()
            : string.IsNullOrWhiteSpace(settings.RefineryStation) ? RefineryMethods.DefaultStation
            : settings.RefineryStation.Trim();
        var ore = oreName?.Trim() ?? "";

        var modifier = 0.0;
        if (TryLookup(settings.StationModifierOverrides, station, out var ores)
            && TryLookup(ores, ore, out var user) && double.IsFinite(user))
        {
            modifier = user;
        }
        else if (uex?.ModifierFor(station, ore) is double fromUex)
        {
            modifier = fromUex;
        }

        return Math.Clamp(best * (1 + modifier / 100), 0, 100);
    }

    private static double BaseYield(string method, Dictionary<string, double>? user) =>
        TryLookup(user, method, out var v) && double.IsFinite(v) && v is >= 0 and <= 100
            ? v
            : RefineryMethods.DefaultBaseYields[method];

    /// <summary>
    /// Exact key first, then the first key equal ignoring case and surrounding spaces (comparers are lost in
    /// JSON round trips). A null dictionary or a null value counts as not found.
    /// </summary>
    private static bool TryLookup<TValue>(Dictionary<string, TValue>? dict, string key, out TValue value)
    {
        value = default!;
        if (dict is null || key.Length == 0)
            return false;
        if (dict.TryGetValue(key, out var exact) && exact is not null)
        {
            value = exact;
            return true;
        }
        foreach (var (k, v) in dict)
        {
            if (v is not null && k is not null && string.Equals(k.Trim(), key, StringComparison.OrdinalIgnoreCase))
            {
                value = v;
                return true;
            }
        }
        return false;
    }
}
