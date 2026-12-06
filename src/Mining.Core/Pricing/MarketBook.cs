using System.Globalization;
using System.Text.Json;
using Mining.Core.Ores;

namespace Mining.Core.Pricing;

/// <summary>
/// Which figure the sell value shows. InGame: the UEX terminal price only. InGamePlusMarketWhenHigher
/// (default): the in-game figure, plus a faint "market" figure when the typical player-market price is
/// at least <see cref="MarketBook.ShowAtMultiple"/>× the in-game price. MarketOnly: the market figure
/// replaces the in-game one whenever a market figure exists, else the in-game figure stays.
/// </summary>
public enum PriceMode { InGame, InGamePlusMarketWhenHigher, MarketOnly }

/// <summary>
/// Player-market listings (UEX <c>marketplace_listings</c>) of catalog ores sold per SCU. Rough by
/// nature: player asking prices, often few and far apart, so a typical price needs at least
/// <see cref="MinListings"/> sell listings and is their median, never one listing. Immutable.
/// </summary>
public sealed class MarketBook
{
    /// <summary>Fewest sell listings a typical price is taken from.</summary>
    public const int MinListings = 3;

    /// <summary>A listing counts for a row when its quality is within this many points of the row's.</summary>
    public const int QualityWindow = 100;

    /// <summary>
    /// In <see cref="PriceMode.InGamePlusMarketWhenHigher"/> the market figure shows only when the typical
    /// price is at least this many times the in-game refined price (writer's starting guess).
    /// </summary>
    public const decimal ShowAtMultiple = 2m;

    /// <summary>
    /// No market figure when the typical price is more than this many times the in-game price per SCU (when
    /// one exists): such a claim is far more likely a whole-lot price than a market (reviewer's ruling).
    /// </summary>
    public const decimal MaxInGameMultiple = 20m;

    /// <summary>
    /// No typical price when the dearest listing in range costs more than this many times the cheapest:
    /// the listings are clearly unrelated lots (some quote per SCU, some the whole lot).
    /// </summary>
    public const decimal MaxSpread = 5m;

    private readonly IReadOnlyList<MarketListing> _listings;

    private MarketBook(IReadOnlyList<MarketListing> listings, DateTimeOffset? fetchedAt)
    {
        _listings = listings;
        FetchedAt = fetchedAt;
    }

    /// <summary>When the listings were downloaded; null when built straight from JSON.</summary>
    public DateTimeOffset? FetchedAt { get; }

    /// <summary>Every usable listing: catalog ore, per SCU, positive price, not sold out (sell and buy).</summary>
    public IReadOnlyList<MarketListing> Listings => _listings;

    /// <summary>True when no listing had a catalog ore sold per SCU for sale.</summary>
    internal bool IsEmpty => !_listings.Any(l => l.IsSell);

    /// <summary>
    /// Parses a UEX response of the shape <c>{"status":"ok","data":[{"title":..,"unit":"scu","price":"2000000",
    /// "operation":"sell","quality":950,"is_sold_out":0}, ...]}</c> (the shape the live API returned on
    /// 2026-12-03: <c>price</c> is a string of whole aUEC, <c>quality</c> an integer or null).
    /// Throws <see cref="FormatException"/> when the text is not JSON or not in that shape. Listings
    /// that are sold out, not per SCU, priced at or below 0, or name no catalog ore are skipped.
    /// The title's quality wins; when it has none, a <c>quality</c> field of 1..1000 is used (UEX
    /// uses 0 for "any quality", which counts as unknown).
    /// </summary>
    public static MarketBook FromUexJson(string json, OreCatalog c) => FromUexJson(json, c, null);

    internal static MarketBook FromUexJson(string json, OreCatalog c, DateTimeOffset? fetchedAt)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(c);

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("status", out var status)
                || status.ValueKind != JsonValueKind.String
                || status.GetString() != "ok"
                || !root.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Array)
            {
                throw new FormatException("Not a UEX marketplace listings response.");
            }

            var listings = new List<MarketListing>();
            foreach (var item in data.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || Text(item, "title") is not { } title
                    || Text(item, "unit") is not { } unit
                    || Text(item, "operation") is not { } operation
                    || Price(item) is not decimal price
                    || IsSoldOut(item))
                {
                    continue;
                }

                if (ListingParser.Parse(title, unit, price, operation, c) is not { } listing)
                    continue;
                if (listing.Quality is null && QualityField(item) is int q)
                    listing = listing with { Quality = q };
                listings.Add(listing);
            }

            return new MarketBook(listings.AsReadOnly(), fetchedAt);
        }
        catch (JsonException e)
        {
            throw new FormatException("UEX response is not valid JSON.", e);
        }
    }

    /// <summary>
    /// The median asking price per SCU of sell listings of <paramref name="ore"/> within
    /// ±<see cref="QualityWindow"/> of <paramref name="quality"/> (any quality, unknown included, when
    /// the row's quality is 0 or less); null with fewer than <see cref="MinListings"/> listings or when their
    /// prices spread more than <see cref="MaxSpread"/>×.
    /// With a row quality, listings of unknown quality do not count.
    /// </summary>
    public decimal? TypicalPerScu(string ore, int quality)
    {
        var prices = ListingsFor(ore, quality).Select(l => l.PricePerScu).Order().ToList();
        if (prices.Count == 0)
            return null;
        var mid = prices.Count / 2;
        return prices.Count % 2 == 1 ? prices[mid] : (prices[mid - 1] + prices[mid]) / 2m;
    }

    /// <summary>
    /// The sell listings behind <see cref="TypicalPerScu"/>, cheapest first; empty when there are too few, or
    /// when the dearest is more than <see cref="MaxSpread"/>× the cheapest.
    /// </summary>
    public IReadOnlyList<MarketListing> ListingsFor(string ore, int quality)
    {
        if (string.IsNullOrWhiteSpace(ore))
            return [];
        var name = ore.Trim();
        var matching = _listings
            .Where(l => l.IsSell && string.Equals(l.Ore, name, StringComparison.OrdinalIgnoreCase))
            .Where(l => quality <= 0 || (l.Quality is int q && Math.Abs(q - quality) <= QualityWindow))
            .OrderBy(l => l.PricePerScu)
            .ToList();
        if (matching.Count < MinListings)
            return [];
        // Prices are positive (the parser drops the rest); sorted, so first is the cheapest.
        if (matching[^1].PricePerScu > MaxSpread * matching[0].PricePerScu)
            return [];
        return matching.AsReadOnly();
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    /// <summary>UEX sends the price as a string ("2000000"); a plain number is accepted too.</summary>
    private static decimal? Price(JsonElement item)
    {
        if (!item.TryGetProperty("price", out var el))
            return null;
        if (el.ValueKind == JsonValueKind.Number)
            return el.TryGetDecimal(out var n) ? n : null;
        if (el.ValueKind == JsonValueKind.String
            && decimal.TryParse(el.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var s))
        {
            return s;
        }
        return null;
    }

    private static bool IsSoldOut(JsonElement item) =>
        item.TryGetProperty("is_sold_out", out var el)
        && ((el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var n) && n != 0) || el.ValueKind == JsonValueKind.True);

    private static int? QualityField(JsonElement item) =>
        item.TryGetProperty("quality", out var el) && el.ValueKind == JsonValueKind.Number
        && el.TryGetInt32(out var q) && q is > 0 and <= 1000
            ? q
            : null;
}
