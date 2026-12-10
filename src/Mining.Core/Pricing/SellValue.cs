using System.Globalization;

namespace Mining.Core.Pricing;

/// <summary>Estimated refined sell value of a rock and its short display form.</summary>
public static class SellValue
{
    /// <summary>
    /// <paramref name="oreScu"/> × yield/100 × price, rounded to whole aUEC. The yield is clamped
    /// into 0..100 (NaN counts as 0); a negative, NaN or infinite SCU or a negative price gives 0.
    /// </summary>
    public static decimal Estimate(double oreScu, decimal refinedPricePerScu, double yieldPercent = 100)
    {
        if (!double.IsFinite(oreScu) || oreScu <= 0 || refinedPricePerScu <= 0)
            return 0m;

        var yield = double.IsNaN(yieldPercent) ? 0 : Math.Clamp(yieldPercent, 0, 100);
        try
        {
            var value = (decimal)oreScu * (decimal)yield / 100m * refinedPricePerScu;
            return decimal.Round(value, 0, MidpointRounding.AwayFromZero);
        }
        catch (OverflowException)
        {
            return decimal.MaxValue;
        }
    }

    /// <summary>The whole figure with thousands separators ("1,873"), for places where "2k" would hide the detail.</summary>
    public static string FormatExact(decimal aUec) =>
        decimal.Round(aUec, 0, MidpointRounding.AwayFromZero).ToString("#,0", CultureInfo.InvariantCulture);

    /// <summary>
    /// Below 1,000: the whole number ("950"). Below a million: nearest thousand ("163k").
    /// Otherwise millions with one decimal ("1.3M"). Midpoints round away from zero.
    /// </summary>
    public static string Format(decimal aUec)
    {
        var whole = decimal.Round(aUec, 0, MidpointRounding.AwayFromZero);
        if (Math.Abs(whole) < 1_000m)
            return whole.ToString("0", CultureInfo.InvariantCulture);

        var thousands = decimal.Round(aUec / 1_000m, 0, MidpointRounding.AwayFromZero);
        if (Math.Abs(thousands) < 1_000m)
            return thousands.ToString("0", CultureInfo.InvariantCulture) + "k";

        var millions = decimal.Round(aUec / 1_000_000m, 1, MidpointRounding.AwayFromZero);
        return millions.ToString("0.0", CultureInfo.InvariantCulture) + "M";
    }
}
