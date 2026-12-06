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

    /// <summary>Base yield in percent per method. Community estimate for 4.10.1, unverified in game.</summary>
    public static IReadOnlyDictionary<string, double> DefaultBaseYields { get; } =
        new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            [Dinyx] = 93,
            [Ferron] = 90,
            [Pyrometric] = 88,
        };
}

/// <summary>Expected refinery yield of an ore: best method base yield plus the station's modifier, capped at 100.</summary>
public static class RefineryYield
{
    /// <summary>
    /// clamp(max over <see cref="RefineryMethods.TopYield"/> of base yield + modifier, 0, 100). A method's base
    /// yield is the user's value when it is finite and within 0..100, else the default. The modifier is the
    /// user's override for (station, ore) when finite, else the UEX value, else 0. The station is
    /// <see cref="Settings.RefineryStation"/>, or <see cref="RefineryMethods.DefaultStation"/> when blank.
    /// All keys are matched case-insensitively (and trimmed), whatever the dictionaries' comparers.
    /// </summary>
    public static double PercentFor(string oreName, Settings settings, StationModifiers? uex)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var best = double.MinValue;
        foreach (var method in RefineryMethods.TopYield)
            best = Math.Max(best, BaseYield(method, settings.MethodBaseYields));

        var station = string.IsNullOrWhiteSpace(settings.RefineryStation)
            ? RefineryMethods.DefaultStation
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

        return Math.Clamp(best + modifier, 0, 100);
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
