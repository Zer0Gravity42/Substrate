namespace Mining.Core.Crafting;

/// <summary>
/// What one blueprint's ingredients do to each property at the qualities the player types. A multiplier from each ingredient
/// adds its change to the total (1 + sum of (m - 1)), the way SCMDB and the game's own tables read it. Pips are rounded and summed.
/// </summary>
/// <param name="Property">The property key.</param>
/// <param name="Name">Its display name.</param>
/// <param name="Multiplier">1 + the sum of the multiplier changes; 1 when only pips apply.</param>
/// <param name="Pips">The sum of the rounded pip values; 0 when none.</param>
/// <param name="IsGood">True when the change helps: up for a higher-is-better property, down for a lower-is-better one.</param>
public sealed record CraftResult(string Property, string Name, double Multiplier, int Pips, bool IsGood);

public static class CraftMaths
{
    /// <summary>The quality the page starts from: the middle of 0..1000.</summary>
    public const int NeutralQuality = 500;

    /// <summary>The modifier at a quality: the band that holds it (else the last band), linear across the band, clamped to its ends.</summary>
    public static double ValueAt(QualityEffect effect, int quality)
    {
        if (effect.Bands.Count == 0) return 1.0;
        var band = effect.Bands.FirstOrDefault(b => quality >= b.Start && quality <= b.End) ?? effect.Bands[^1];
        var span = band.End - band.Start;
        var t = span <= 0 ? 1.0 : Math.Clamp((quality - band.Start) / (double)span, 0.0, 1.0);
        return band.AtStart + t * (band.AtEnd - band.AtStart);
    }

    /// <summary>
    /// The results of a blueprint at the given quality for each slot (in the order of <see cref="Blueprint.Slots"/>). A property no
    /// slot changes is left out. Qualities are clamped to 0..1000.
    /// </summary>
    public static IReadOnlyList<CraftResult> Combine(Blueprint blueprint, IReadOnlyList<int> qualities, BlueprintBook book)
    {
        var totals = new Dictionary<string, (double Multiplier, int Pips, bool Additive)>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        for (var i = 0; i < blueprint.Slots.Count; i++)
        {
            var quality = Math.Clamp(i < qualities.Count ? qualities[i] : NeutralQuality, 0, 1000);
            foreach (var effect in blueprint.Slots[i].Effects)
            {
                var value = ValueAt(effect, quality);
                if (!totals.TryGetValue(effect.Property, out var t))
                {
                    t = (1.0, 0, effect.Additive);
                    order.Add(effect.Property);
                }
                if (effect.Additive) t = (t.Multiplier, t.Pips + (int)Math.Round(value, MidpointRounding.AwayFromZero), t.Additive);
                else t = (t.Multiplier + (value - 1.0), t.Pips, t.Additive);
                totals[effect.Property] = t;
            }
        }

        var results = new List<CraftResult>();
        foreach (var key in order)
        {
            var (multiplier, pips, _) = totals[key];
            var property = book.Property(key);
            var change = multiplier != 1.0 ? multiplier - 1.0 : pips;
            var helps = property.LowerIsBetter ? change < 0 : change > 0;
            results.Add(new CraftResult(key, property.Name, multiplier, pips, change != 0 && helps));
        }
        return results;
    }
}
