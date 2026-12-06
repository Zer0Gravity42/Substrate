using System.Text.RegularExpressions;
using Mining.Core.Ores;

namespace Mining.Core.Pricing;

/// <summary>
/// One player-market listing reduced to what the price needs. Quality is 0..1000 or null when the
/// listing does not say. <see cref="Title"/> is the listing's own title (trimmed, at most
/// <see cref="ListingParser.MaxTitleLength"/> characters), kept only to show the listings behind a figure.
/// </summary>
public sealed record MarketListing(string Ore, int? Quality, decimal PricePerScu, bool IsSell)
{
    public string? Title { get; init; }
}

/// <summary>
/// Reads the ore and quality out of a UEX marketplace listing title. Writer's rules: the ore is the
/// catalog ore named first in the title (whole words, case-insensitive, so "Golden" is not Gold);
/// quality comes from <c>Q710</c>, <c>710Q</c>, <c>1000Q</c> or <c>quality 710</c> (0..1000), and
/// "high quality" without a number is null; only <c>unit == "scu"</c> listings count; operation
/// "sell" is a sell listing, anything else (buy requests, rent, trade) is not.
/// </summary>
public static partial class ListingParser
{
    public const int MaxTitleLength = 80;

    private static readonly Dictionary<OreCatalog, Regex> OrePatterns = new();

    /// <summary>Null when the title names no known ore, the unit is not per SCU, or the price is not above 0.</summary>
    public static MarketListing? Parse(string title, string unit, decimal price, string operation) =>
        Parse(title, unit, price, operation, OreCatalog.Default);

    /// <inheritdoc cref="Parse(string, string, decimal, string)"/>
    public static MarketListing? Parse(string title, string unit, decimal price, string operation, OreCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (string.IsNullOrWhiteSpace(title) || price <= 0
            || !string.Equals(unit?.Trim(), "scu", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var match = OrePattern(catalog).Match(title);
        if (!match.Success || catalog.Find(match.Value) is not { } ore)
            return null;

        var isSell = string.Equals(operation?.Trim(), "sell", StringComparison.OrdinalIgnoreCase);
        var trimmed = title.Trim();
        if (trimmed.Length > MaxTitleLength)
            trimmed = trimmed[..MaxTitleLength];
        return new MarketListing(ore.Name, QualityIn(title), price, isSell) { Title = trimmed };
    }

    /// <summary>The first quality figure in the title (0..1000), or null.</summary>
    public static int? QualityIn(string title)
    {
        foreach (Match m in QualityPattern().Matches(title))
        {
            var digits = m.Groups["a"].Success ? m.Groups["a"].Value
                : m.Groups["b"].Success ? m.Groups["b"].Value
                : m.Groups["c"].Value;
            if (int.TryParse(digits, out var q) && q is >= 0 and <= 1000)
                return q;
        }
        return null;
    }

    private static Regex OrePattern(OreCatalog catalog)
    {
        lock (OrePatterns)
        {
            if (!OrePatterns.TryGetValue(catalog, out var regex))
            {
                // Longest names first so a longer ore is never shadowed by a shorter one at the same place.
                var names = catalog.Ores.Select(o => o.Name).OrderByDescending(n => n.Length).Select(Regex.Escape);
                regex = new Regex($@"(?<![\p{{L}}\p{{N}}])(?:{string.Join("|", names)})(?![\p{{L}}\p{{N}}])",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                OrePatterns[catalog] = regex;
            }
            return regex;
        }
    }

    // Q710 / Q 710, 710Q / 1000Q, "quality 710" / "quality: 710". Digits must not run into other digits or letters.
    [GeneratedRegex(@"(?<![\p{L}\p{N}])Q\s?(?<a>\d{1,4})(?!\p{N})|(?<![\p{L}\p{N}.,])(?<b>\d{1,4})\s?Q(?![\p{L}\p{N}])|\bquality\s*[:=]?\s*(?<c>\d{1,4})(?!\p{N})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QualityPattern();
}
