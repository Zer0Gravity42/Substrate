namespace Mining.Core.Pricing;

/// <summary>
/// Who pays the price used for a refined ore: a named terminal, or (Terminal empty, IsAverage true) UEX's general price
/// when no terminal has a recent report.
/// </summary>
public sealed record Buyer(string Terminal, decimal PricePerScu, bool IsAverage);

/// <summary>The highest price any terminal pays for a refined ore, ignoring reports too old to trust.</summary>
public static class BuyerPrice
{
    /// <summary>A terminal's report older than this is not used: prices move, and old reports are often a one-off spike.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    /// <summary>
    /// The best terminal whose price was reported within <see cref="MaxAge"/> of <paramref name="now"/> (a report with no date
    /// counts as too old), else UEX's general price from <paramref name="book"/>, else null.
    /// </summary>
    public static Buyer? Best(string oreName, SellBook? sell, PriceBook? book, DateTimeOffset now)
    {
        if (!string.IsNullOrWhiteSpace(oreName))
        {
            if (sell?.For(oreName.Trim()) is { Count: > 0 } points)
            {
                // Points come best price first, so the first fresh one is the best fresh one.
                foreach (var point in points)
                    if (point.Reported is { } at && now - at <= MaxAge)
                        return new Buyer(point.Terminal, point.PricePerScu, false);
            }
            if (book?.RefinedPricePerScu(oreName) is decimal average)
                return new Buyer("", average, true);
        }
        return null;
    }
}
