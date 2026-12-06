using System.Text.Json;

namespace Mining.Core.Pricing;

/// <summary>
/// Refined sell prices (aUEC per SCU) parsed from a UEX <c>commodities</c> response. Only the
/// <c>name</c> and <c>price_sell</c> fields are read. Immutable.
/// </summary>
public sealed class PriceBook
{
    private readonly Dictionary<string, decimal> _prices;

    private PriceBook(Dictionary<string, decimal> prices, DateTimeOffset fetchedAt)
    {
        _prices = prices;
        FetchedAt = fetchedAt;
    }

    public DateTimeOffset FetchedAt { get; }

    /// <summary>True when no entry had a usable refined price.</summary>
    internal bool IsEmpty => _prices.Count == 0;

    /// <summary>
    /// Parses a UEX response of the shape <c>{"status":"ok","data":[{"name":..,"price_sell":..}, ...]}</c>.
    /// Throws <see cref="FormatException"/> when the text is not JSON or not in that shape.
    /// Entries without a positive numeric <c>price_sell</c> are skipped.
    /// </summary>
    public static PriceBook FromUexJson(string json, DateTimeOffset fetchedAt)
    {
        ArgumentNullException.ThrowIfNull(json);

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
                throw new FormatException("Not a UEX commodities response.");
            }

            var prices = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in data.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("name", out var nameEl)
                    || nameEl.ValueKind != JsonValueKind.String
                    || !item.TryGetProperty("price_sell", out var priceEl)
                    || priceEl.ValueKind != JsonValueKind.Number
                    || !priceEl.TryGetDecimal(out var price)
                    || price <= 0)
                {
                    continue;
                }

                var name = nameEl.GetString()!.Trim();
                if (name.Length == 0 || IsUnrefined(name))
                    continue;

                prices.TryAdd(name, price);
            }

            return new PriceBook(prices, fetchedAt);
        }
        catch (JsonException e)
        {
            throw new FormatException("UEX response is not valid JSON.", e);
        }
    }

    /// <summary>The sell price of the refined commodity named <paramref name="oreName"/>, or null when unknown.</summary>
    public decimal? RefinedPricePerScu(string oreName)
    {
        if (string.IsNullOrWhiteSpace(oreName))
            return null;
        return _prices.TryGetValue(oreName.Trim(), out var price) ? price : null;
    }

    private static bool IsUnrefined(string name) =>
        name.EndsWith("(Raw)", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("(Ore)", StringComparison.OrdinalIgnoreCase);
}
