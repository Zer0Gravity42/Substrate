namespace Mining.Core.Ores;

public sealed record SignatureCandidate(Ore Ore, int Count);

public static class SignatureMatcher
{
    /// <summary>
    /// Every (ore, count) with ore.Signature * count == number and 1 &lt;= count &lt;= the most rocks a cluster of that ore's
    /// rarity holds (<see cref="OreCatalog.MaxRocksFor"/>), ordered by count ascending (catalog order within the same count).
    /// </summary>
    public static IReadOnlyList<SignatureCandidate> Match(OreCatalog catalog, int number)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var result = new List<SignatureCandidate>();
        if (number <= 0)
            return result;

        for (var count = 1; count <= catalog.MaxRocks; count++)
        {
            foreach (var ore in catalog.Ores)
            {
                if (count <= catalog.MaxRocksFor(ore.Rarity) && (long)ore.Signature * count == number)
                    result.Add(new SignatureCandidate(ore, count));
            }
        }
        return result;
    }
}
