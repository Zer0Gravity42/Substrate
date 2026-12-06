using System.Text.Json;
using Mining.Core.Ores;

namespace Mining.Core.Pricing;

/// <summary>One terminal that buys an ore, with what it pays per SCU and when that was last reported.</summary>
public sealed record SellPoint(string Terminal, decimal PricePerScu, DateTimeOffset? Reported);

/// <summary>
/// Where each catalog ore sells, from UEX <c>commodities_prices_all</c>: every terminal that pays a refined price,
/// best price first. Only the commodity name, terminal name, <c>price_sell</c> and <c>date_modified</c> (Unix seconds)
/// are read. Immutable.
/// </summary>
public sealed class SellBook
{
    private readonly Dictionary<string, IReadOnlyList<SellPoint>> _byOre;

    private SellBook(Dictionary<string, IReadOnlyList<SellPoint>> byOre, DateTimeOffset fetchedAt)
    {
        _byOre = byOre;
        FetchedAt = fetchedAt;
    }

    public DateTimeOffset FetchedAt { get; }

    /// <summary>True when no terminal paid for any catalog ore.</summary>
    public bool IsEmpty => _byOre.Count == 0;

    /// <summary>The terminals paying for the ore, best price first; empty when none is known.</summary>
    public IReadOnlyList<SellPoint> For(string oreName) =>
        oreName is not null && _byOre.TryGetValue(oreName, out var points) ? points : [];

    /// <summary>Throws <see cref="FormatException"/> when the text is not a UEX response of the expected shape.</summary>
    public static SellBook FromUexJson(string json, OreCatalog catalog, DateTimeOffset fetchedAt)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(catalog);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.String || status.GetString() != "ok"
                || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                throw new FormatException("Not a UEX prices response.");

            var lists = new Dictionary<string, List<SellPoint>>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in data.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("commodity_name", out var nameEl) || nameEl.ValueKind != JsonValueKind.String
                    || !item.TryGetProperty("terminal_name", out var termEl) || termEl.ValueKind != JsonValueKind.String
                    || !item.TryGetProperty("price_sell", out var priceEl) || priceEl.ValueKind != JsonValueKind.Number
                    || !priceEl.TryGetDecimal(out var price) || price <= 0)
                    continue;
                if (catalog.Find(nameEl.GetString()!) is not { } ore)
                    continue;
                DateTimeOffset? reported = item.TryGetProperty("date_modified", out var dateEl) && dateEl.ValueKind == JsonValueKind.Number
                    && dateEl.TryGetInt64(out var secs) && secs > 0 ? DateTimeOffset.FromUnixTimeSeconds(secs) : null;
                if (!lists.TryGetValue(ore.Name, out var list))
                    lists[ore.Name] = list = [];
                list.Add(new SellPoint(termEl.GetString()!.Trim(), price, reported));
            }
            return new SellBook(
                lists.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<SellPoint>)kv.Value.OrderByDescending(p => p.PricePerScu).ThenBy(p => p.Terminal, StringComparer.OrdinalIgnoreCase).ToList(),
                    StringComparer.OrdinalIgnoreCase),
                fetchedAt);
        }
        catch (JsonException e)
        {
            throw new FormatException("Not JSON.", e);
        }
    }
}
