using System.Globalization;

namespace Mining.Core.Career;

/// <summary>
/// Tells a new cluster from one seen lately. A cluster is its ping number at a place Game.log named; it is forgotten once it
/// has not been seen there for <see cref="Window"/>. With no place known the number alone is used, for the shorter
/// <see cref="NoPlaceWindow"/>. Two identical clusters side by side count once, which errs low. In memory only; not thread-safe.
/// </summary>
public sealed class ClusterMemory
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan NoPlaceWindow = TimeSpan.FromMinutes(10);

    private readonly Dictionary<string, (DateTime Seen, TimeSpan Hold)> _seen = new(StringComparer.Ordinal);

    /// <summary>True when the cluster is new; either way it is remembered as seen at <paramref name="nowUtc"/>.</summary>
    public bool Add(int number, string? place, DateTime nowUtc)
    {
        List<string>? stale = null;
        foreach (var (k, v) in _seen)
            if (nowUtc - v.Seen >= v.Hold) (stale ??= []).Add(k);
        foreach (var k in stale ?? []) _seen.Remove(k);

        var noPlace = string.IsNullOrWhiteSpace(place);
        var key = number.ToString(CultureInfo.InvariantCulture) + "@" + (noPlace ? "" : place!.Trim().ToUpperInvariant());
        var isNew = !_seen.ContainsKey(key);
        _seen[key] = (nowUtc, noPlace ? NoPlaceWindow : Window);
        return isNew;
    }
}
