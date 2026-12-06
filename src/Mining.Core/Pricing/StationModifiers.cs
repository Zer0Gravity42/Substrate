using System.Text.Json;

namespace Mining.Core.Pricing;

/// <summary>
/// Per-station, per-ore refinery yield modifiers (percentage points) parsed from a UEX
/// <c>refineries_yields</c> response. Only <c>terminal_name</c>, <c>commodity_name</c> and
/// <c>value</c> are read. Station and ore lookups are case-insensitive. Immutable.
/// </summary>
public sealed class StationModifiers
{
    // station -> ore (commodity name without " (Ore)" / " (Raw)") -> points
    private readonly Dictionary<string, Dictionary<string, double>> _byStation;

    private StationModifiers(Dictionary<string, Dictionary<string, double>> byStation, DateTimeOffset fetchedAt)
    {
        _byStation = byStation;
        FetchedAt = fetchedAt;
        Stations = byStation.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public DateTimeOffset FetchedAt { get; }

    /// <summary>Distinct terminal names, sorted.</summary>
    public IReadOnlyList<string> Stations { get; }

    /// <summary>True when no row was usable.</summary>
    internal bool IsEmpty => _byStation.Count == 0;

    /// <summary>
    /// Parses <c>{"status":"ok","data":[{"terminal_name":..,"commodity_name":..,"value":..}, ...]}</c>.
    /// Throws <see cref="InvalidDataException"/> when the text is not JSON or not in that shape.
    /// Rows without a non-blank station, a non-blank commodity name and a numeric value are skipped;
    /// for duplicate (station, ore) rows the last one wins.
    /// </summary>
    public static StationModifiers FromUexJson(string json, DateTimeOffset fetchedAt)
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
                throw new InvalidDataException("Not a UEX refineries_yields response.");
            }

            var byStation = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in data.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("terminal_name", out var stationEl)
                    || stationEl.ValueKind != JsonValueKind.String
                    || !item.TryGetProperty("commodity_name", out var nameEl)
                    || nameEl.ValueKind != JsonValueKind.String
                    || !item.TryGetProperty("value", out var valueEl)
                    || valueEl.ValueKind != JsonValueKind.Number
                    || !valueEl.TryGetDouble(out var value)
                    || !double.IsFinite(value))
                {
                    continue;
                }

                var station = stationEl.GetString()!.Trim();
                var ore = OreKey(nameEl.GetString()!);
                if (station.Length == 0 || ore.Length == 0)
                    continue;

                if (!byStation.TryGetValue(station, out var ores))
                {
                    ores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                    byStation[station] = ores;
                }
                ores[ore] = value;
            }

            return new StationModifiers(byStation, fetchedAt);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("UEX response is not valid JSON.", e);
        }
    }

    /// <summary>
    /// The modifier in percentage points for <paramref name="oreName"/> (e.g. "Savrilium", matching
    /// "Savrilium (Ore)" or "Savrilium (Raw)") at <paramref name="station"/>, or null when there is no row.
    /// </summary>
    public double? ModifierFor(string station, string oreName)
    {
        if (string.IsNullOrWhiteSpace(station) || string.IsNullOrWhiteSpace(oreName))
            return null;
        return _byStation.TryGetValue(station.Trim(), out var ores) && ores.TryGetValue(OreKey(oreName), out var value)
            ? value
            : null;
    }

    private static string OreKey(string commodityName)
    {
        var name = commodityName.Trim();
        foreach (var suffix in (ReadOnlySpan<string>)[" (Ore)", " (Raw)"])
        {
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return name[..^suffix.Length].Trim();
        }
        return name;
    }
}
