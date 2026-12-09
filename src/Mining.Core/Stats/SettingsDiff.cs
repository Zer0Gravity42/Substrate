using System.Text.Json;
using System.Text.Json.Nodes;
using Mining.Core.Config;

namespace Mining.Core.Stats;

/// <summary>
/// Which settings a change touched, by name only. The values are never read out: a snapshot is two JSON trees, and what
/// comes back is the list of property names whose value differs. The random install ID is left out.
/// </summary>
public static class SettingsDiff
{
    /// <summary>The settings as a JSON tree, to compare with a later one.</summary>
    public static JsonObject Take(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return JsonSerializer.SerializeToNode(settings) as JsonObject ?? [];
    }

    /// <summary>The names of the properties whose value differs between the two snapshots.</summary>
    public static IReadOnlyList<string> Changed(JsonObject before, JsonObject after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var names = new List<string>();
        foreach (var (name, value) in after)
        {
            if (name.Contains("InstallId", StringComparison.OrdinalIgnoreCase)) continue;
            before.TryGetPropertyValue(name, out var old);
            if (!JsonNode.DeepEquals(old, value)) names.Add(name);
        }
        return names;
    }
}
