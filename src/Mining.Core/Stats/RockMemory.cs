using System.Globalization;
using System.Text;
using Mining.Core.Analysis;
using Mining.Core.Reading;

namespace Mining.Core.Stats;

/// <summary>
/// Remembers the rocks read lately, so one rock looked at for a while, or looked away from and back at, counts once. A rock
/// is its mass and composition (each ore and its percent); it is forgotten once it has not been seen for <see cref="Hold"/>.
/// Not thread-safe.
/// </summary>
public sealed class RockMemory
{
    public static readonly TimeSpan Hold = TimeSpan.FromMinutes(10);

    private readonly Dictionary<string, DateTime> _seen = new(StringComparer.Ordinal);

    /// <summary>True when this rock was seen within <see cref="Hold"/>; either way it is remembered as seen at <paramref name="now"/>.</summary>
    public bool Seen(string key, DateTime now)
    {
        List<string>? stale = null;
        foreach (var (k, at) in _seen)
            if (now - at >= Hold) (stale ??= []).Add(k);
        foreach (var k in stale ?? []) _seen.Remove(k);

        var known = _seen.ContainsKey(key);
        _seen[key] = now;
        return known;
    }

    /// <summary>The rock's identity: its mass and every ore row (name and percent), in panel order.</summary>
    public static string KeyOf(PanelReading reading, PanelSummary summary)
    {
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentNullException.ThrowIfNull(summary);
        var sb = new StringBuilder();
        sb.Append(reading.MassKg?.ToString("R", CultureInfo.InvariantCulture) ?? "-");
        foreach (var row in summary.Rows)
            sb.Append('|').Append(row.OreName.ToUpperInvariant()).Append(';').Append(row.Percent.ToString("R", CultureInfo.InvariantCulture));
        return sb.ToString();
    }
}
