using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mining.Core.Account;

/// <summary>
/// Joins this PC's career files with the cloud save, so signing in on a second PC never loses what either side has. It
/// works on the JSON itself, so members it does not know are kept, and it never drops a key present on either side:
/// <list type="bullet">
/// <item>Ledger entries are joined by their id; on the same id this PC's entry wins. Entries with no id are all kept.</item>
/// <item>Numbers take the larger value, field by field and day by day, so a day counted on two PCs is not doubled.</item>
/// <item>Lists are joined without repeats; true wins over false; other text keeps this PC's value.</item>
/// <item>Achievements (career "unlocked") are joined, each with the earlier day.</item>
/// <item>The sharing buffer in stats.json ("Share") is this PC's own and is never taken from the cloud.</item>
/// <item>A file's own version number stays this PC's when it has one.</item>
/// </list>
/// </summary>
public static class SaveMerge
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static MergedState Merge(LocalState local, CloudState cloud)
    {
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(cloud);
        var ledger = MergeLedger(CloudSave.ParseArray(local.Ledger), CloudSave.ParseArray(cloud.Ledger));
        var stats = MergeTop(CloudSave.ParseObject(local.Stats), CloudSave.ParseObject(cloud.Stats), localOnly: "Share");
        var career = MergeTop(CloudSave.ParseObject(local.Career), CloudSave.ParseObject(cloud.Career), localOnly: null);
        if (career is not null) RecountClusters(career);
        return new MergedState(ledger?.ToJsonString(Indented), stats?.ToJsonString(), career?.ToJsonString(Indented));
    }

    private static JsonArray? MergeLedger(JsonArray? local, JsonArray? cloud)
    {
        if (local is null && cloud is null) return null;
        var merged = new JsonArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in local ?? [])
        {
            if (IdOf(entry) is { } id) ids.Add(id);
            merged.Add(entry?.DeepClone());
        }
        foreach (var entry in cloud ?? [])
        {
            if (IdOf(entry) is { } id)
            {
                if (!ids.Add(id)) continue;
            }
            else if (merged.Any(m => JsonNode.DeepEquals(m, entry)))
            {
                continue;
            }
            merged.Add(entry?.DeepClone());
        }
        return merged;
    }

    private static string? IdOf(JsonNode? entry)
    {
        if (entry is not JsonObject o) return null;
        foreach (var (key, value) in o)
            if (string.Equals(key, "id", StringComparison.OrdinalIgnoreCase) && value is JsonValue v && v.TryGetValue<string>(out var id))
                return id;
        return null;
    }

    private static JsonObject? MergeTop(JsonObject? local, JsonObject? cloud, string? localOnly)
    {
        if (local is null && cloud is null) return null;
        if (localOnly is not null && cloud is not null)
        {
            cloud = (JsonObject)cloud.DeepClone();
            foreach (var key in cloud.Select(p => p.Key).Where(k => string.Equals(k, localOnly, StringComparison.OrdinalIgnoreCase)).ToList())
                cloud.Remove(key);
        }
        var merged = (JsonObject)MergeNode(local, cloud, earliest: false)!;
        // A file of another version may be read as empty (stats.json is), so the file version stays this PC's.
        if (local is not null)
            foreach (var key in merged.Select(p => p.Key).Where(k => string.Equals(k, "version", StringComparison.OrdinalIgnoreCase)).ToList())
                if (Find(local, key) is { } version) merged[key] = version.DeepClone();
        return merged;
    }

    private static JsonNode? MergeNode(JsonNode? local, JsonNode? cloud, bool earliest)
    {
        if (cloud is null) return local?.DeepClone();
        if (local is null) return cloud.DeepClone();
        return (local, cloud) switch
        {
            (JsonObject l, JsonObject c) => MergeObject(l, c, earliest),
            (JsonArray l, JsonArray c) => MergeList(l, c),
            (JsonValue l, JsonValue c) => MergeValue(l, c, earliest),
            _ => local.DeepClone(),
        };
    }

    private static JsonObject MergeObject(JsonObject local, JsonObject cloud, bool earliest)
    {
        var merged = new JsonObject();
        foreach (var (key, value) in local)
            merged[key] = MergeNode(value, Find(cloud, key), earliest || IsUnlocked(key));
        foreach (var (key, value) in cloud)
            if (Find(local, key) is null && !Has(local, key))
                merged[key] = value?.DeepClone();
        return merged;
    }

    // Clusters are also counted per day, and a day keeps the larger side's count, so two PCs that mined on different days add up:
    // the total is at least the sum of the days. Other totals (rocks, survey XP) have no per-day record and keep the larger side.
    private static void RecountClusters(JsonObject career)
    {
        if (Find(career, "counts") is not JsonObject counts || Find(counts, "clustersByDay") is not JsonObject days) return;
        decimal sum = 0;
        foreach (var (_, value) in days)
            if (value is JsonValue v && v.GetValueKind() == JsonValueKind.Number) sum += Number(v);
        var key = counts.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, "distinctClusters", StringComparison.OrdinalIgnoreCase)) ?? "distinctClusters";
        var total = counts[key] is JsonValue t && t.GetValueKind() == JsonValueKind.Number ? Number(t) : 0;
        if (sum > total) counts[key] = JsonValue.Create((long)sum);
    }

    // Members are matched without regard to case, as the files are read (career.json is read case-insensitively).
    private static JsonNode? Find(JsonObject o, string key)
    {
        if (o.TryGetPropertyValue(key, out var exact)) return exact;
        foreach (var (k, v) in o)
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) return v;
        return null;
    }

    private static bool Has(JsonObject o, string key) => o.Any(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    private static bool IsUnlocked(string key) => string.Equals(key, "unlocked", StringComparison.OrdinalIgnoreCase);

    private static JsonArray MergeList(JsonArray local, JsonArray cloud)
    {
        var merged = new JsonArray();
        foreach (var item in local) merged.Add(item?.DeepClone());
        foreach (var item in cloud)
            if (!merged.Any(m => JsonNode.DeepEquals(m, item))) merged.Add(item?.DeepClone());
        return merged;
    }

    private static JsonNode MergeValue(JsonValue local, JsonValue cloud, bool earliest)
    {
        var (lk, ck) = (local.GetValueKind(), cloud.GetValueKind());
        if (lk == JsonValueKind.Number && ck == JsonValueKind.Number)
            return (Number(cloud) > Number(local) ? cloud : local).DeepClone();
        if (lk is JsonValueKind.True or JsonValueKind.False && ck is JsonValueKind.True or JsonValueKind.False)
            return JsonValue.Create(lk == JsonValueKind.True || ck == JsonValueKind.True);
        if (lk == JsonValueKind.String && ck == JsonValueKind.String && earliest
            && string.CompareOrdinal(cloud.GetValue<string>(), local.GetValue<string>()) < 0)
            return cloud.DeepClone();
        if (lk == JsonValueKind.Null) return cloud.DeepClone();
        return local.DeepClone();
    }

    private static decimal Number(JsonValue v)
    {
        var text = v.ToJsonString();
        if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            ? (decimal)Math.Clamp(x, (double)decimal.MinValue, (double)decimal.MaxValue)
            : 0;
    }
}
