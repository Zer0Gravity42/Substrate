using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mining.Core.Account;

/// <summary>This PC's career files as they are on disk: refinery-ledger.json, stats.json, career.json. Null for a file that is missing.</summary>
public sealed record LocalState(string? Ledger, string? Stats, string? Career);

/// <summary>A save read back from the Worker: the UTC day it was made, and each file's JSON (null when the save had none).</summary>
public sealed record CloudState(string Day, string? Ledger, string? Stats, string? Career);

/// <summary>What to write after a restore, one text per file in that file's own format. Null means leave that file alone.</summary>
public sealed record MergedState(string? Ledger, string? Stats, string? Career);

/// <summary>
/// The save kept online for a linked account: one JSON object {version, day, ledger, stats, career} where each part is the
/// file's own JSON, as it is on disk, so members this build does not know are carried along. No captures, no settings, no
/// Game.log text.
/// </summary>
public static class CloudSave
{
    public const int Version = 1;

    /// <summary>The largest save the Worker takes.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>The save for the three files. A file that is missing or not valid JSON of its kind is left out.</summary>
    public static string Build(string? ledgerJson, string? statsJson, string? careerJson, string day)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(day);
        var save = new JsonObject { ["version"] = Version, ["day"] = day };
        if (ParseArray(ledgerJson) is { } ledger) save["ledger"] = ledger;
        if (ParseObject(statsJson) is { } stats)
        {
            // The sharing buffer (routes, rock records waiting for the anonymous summary) is this PC's own and is never saved online.
            foreach (var key in stats.Select(p => p.Key).Where(k => string.Equals(k, "share", StringComparison.OrdinalIgnoreCase)).ToList())
                stats.Remove(key);
            save["stats"] = stats;
        }
        if (ParseObject(careerJson) is { } career) save["career"] = career;
        return save.ToJsonString();
    }

    /// <summary>A save from the Worker, or null when it is not one this build can use (not JSON, another version, no day).</summary>
    public static CloudState? Parse(string json)
    {
        try { return ParseSave(json); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or FormatException) { return null; } // a repeated key, a wrong type
    }

    private static CloudState? ParseSave(string json)
    {
        if (ParseObject(json) is not { } save) return null;
        if (save["version"] is not JsonValue v || !v.TryGetValue<int>(out var version) || version != Version) return null;
        if (save["day"] is not JsonValue d || !d.TryGetValue<string>(out var day) || string.IsNullOrWhiteSpace(day)) return null;
        return new CloudState(day,
            save["ledger"] is JsonArray ledger ? ledger.ToJsonString() : null,
            save["stats"] is JsonObject stats ? stats.ToJsonString() : null,
            save["career"] is JsonObject career ? career.ToJsonString() : null);
    }

    internal static JsonArray? ParseArray(string? json) => ParseNode(json) as JsonArray;

    internal static JsonObject? ParseObject(string? json) => ParseNode(json) as JsonObject;

    private static JsonNode? ParseNode(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
