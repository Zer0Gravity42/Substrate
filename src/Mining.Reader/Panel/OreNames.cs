namespace Mining.Reader.Panel;

/// <summary>
/// An ore name as the line reader read it, snapped to the name the panel prints (the reference method): a name cut at
/// the panel's edge loses its "(ORE)" / "(RAW)" tail, an exact name stands, else the nearest name within a third of the
/// read's length (one best only), else the one ore whose name starts with the read's first four letters.
/// </summary>
public static class OreNames
{
    public static string? Snap(string read, IReadOnlyDictionary<string, string> vocabulary)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(vocabulary);
        var compact = PanelNames.Compact(read);
        var open = compact.IndexOf('(', StringComparison.Ordinal);
        if (open > 0 && !compact.EndsWith(')')) compact = compact[..open];
        if (compact.Length == 0) return null;
        if (vocabulary.TryGetValue(compact, out var exact)) return exact;

        // The nearest names; a tie between forms of one ore ("QUANTAINIUM" and "QUANTAINIUM (RAW)") is that ore, bare.
        var distances = vocabulary.Keys.Select(k => (Key: k, D: PanelNames.Distance(compact, k))).ToList();
        var best = distances.Min(x => x.D);
        if (best <= compact.Length / 3)
        {
            var nearest = distances.Where(x => x.D == best).Select(x => x.Key).ToList();
            if (nearest.Count == 1) return vocabulary[nearest[0]];
            var nearestBases = nearest.Select(Base).Distinct().ToList();
            if (nearestBases.Count == 1 && vocabulary.TryGetValue(nearestBases[0], out var bare)) return bare;
        }

        if (compact.Length < 4) return null;
        var prefix = compact[..4];
        var bases = vocabulary.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal))
            .Select(Base).Distinct().ToList();
        return bases.Count == 1 && vocabulary.TryGetValue(bases[0], out var only) ? only : null;
    }
    private static string Base(string key) => key.IndexOf('(', StringComparison.Ordinal) is var i and > 0 ? key[..i] : key;
}
