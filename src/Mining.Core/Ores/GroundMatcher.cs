namespace Mining.Core.Ores;

/// <summary>
/// A kind of ground deposit that signs a radar number of its own: the number for one is <see cref="PerUnit"/>, a field of
/// <c>n</c> signs <c>n</c> times that, up to <see cref="MaxCount"/>. The numbers are data (ores.json), not code.
/// </summary>
public sealed record GroundKind(string Name, int PerUnit, int MaxCount)
{
    /// <summary>Salvage (wrecks and debris) is not mined; ROC and hand deposits are, but not by a ship laser.</summary>
    public bool IsSalvage => string.Equals(Name, "Salvage", StringComparison.OrdinalIgnoreCase);
}

/// <summary>One ground kind a number can be, and how many units of it.</summary>
public sealed record GroundCandidate(GroundKind Kind, int Count);

public static class GroundMatcher
{
    /// <summary>
    /// Every ground kind the number fits: an exact multiple of the kind's number, from one unit up to its largest field. The number
    /// alone cannot tell them apart (12,000 is ROC x3, hand x4 and salvage x6), so all of them are returned, in catalog order.
    /// </summary>
    public static IReadOnlyList<GroundCandidate> Match(OreCatalog catalog, int number)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var result = new List<GroundCandidate>();
        if (number <= 0)
            return result;
        foreach (var kind in catalog.Ground)
        {
            if (number % kind.PerUnit != 0)
                continue;
            var count = number / kind.PerUnit;
            if (count >= 1 && count <= kind.MaxCount)
                result.Add(new GroundCandidate(kind, count));
        }
        return result;
    }

    /// <summary>Every kind with its count, "ROC ×3 / Hand ×4 / Salvage ×6": for the status line and the Scan page.</summary>
    public static string Describe(IEnumerable<GroundCandidate> candidates) =>
        string.Join(" / ", candidates.Select(c => $"{c.Kind.Name} ×{c.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)}"));

    /// <summary>
    /// The tag's text: one kind that fits shows its count ("ROC ×3"); several show just their names ("ROC / Hand / Salvage"),
    /// since the number cannot tell them apart.
    /// </summary>
    public static string TagText(IReadOnlyList<GroundCandidate> candidates) =>
        candidates.Count == 1 ? Describe(candidates) : string.Join(" / ", candidates.Select(c => c.Kind.Name));
}
