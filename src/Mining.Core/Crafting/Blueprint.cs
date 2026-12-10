namespace Mining.Core.Crafting;

/// <summary>One band of a quality curve: from <paramref name="Start"/> to <paramref name="End"/> quality, the modifier goes from <paramref name="AtStart"/> to <paramref name="AtEnd"/>.</summary>
public sealed record QualityBand(int Start, int End, double AtStart, double AtEnd);

/// <summary>
/// What an ingredient's quality does to one property: the bands of its curve. <paramref name="Additive"/> is a power pip count (-2..+2)
/// rather than a multiplier.
/// </summary>
public sealed record QualityEffect(string Property, IReadOnlyList<QualityBand> Bands, bool Additive);

/// <summary>
/// One ingredient the blueprint takes. <paramref name="Quantity"/> is in SCU for an ore (<paramref name="IsOre"/>) and a count for an item.
/// <paramref name="MinQuality"/> is the least quality the game accepts.
/// </summary>
public sealed record BlueprintSlot(string Name, string Ingredient, bool IsOre, double Quantity, int MinQuality, IReadOnlyList<QualityEffect> Effects);

/// <summary>
/// A crafting blueprint: what it makes, its maker, how long it takes, its ingredients. <paramref name="NoKnownSource"/> is set when no mission
/// reward pool in the game data gives it (and it is not a default one).
/// </summary>
public sealed record Blueprint(
    string Id, string Name, string Type, string? Subtype, string? Maker, int Seconds, bool NoKnownSource, bool IsDefault,
    IReadOnlyList<BlueprintSlot> Slots, IReadOnlyList<string>? Sources = null, bool NameFromFile = false)
{
    /// <summary>Who gives it as a mission reward, by name (for example "Mercenary guild"); empty when none is named.</summary>
    public IReadOnlyList<string> GivenBy => Sources ?? [];

    /// <summary><paramref name="NameFromFile"/>: the game gives this item no name, so the page shows its file's name, last and greyed.</summary>
}

/// <summary>A property a quality can change, with its display name. <paramref name="LowerIsBetter"/> for recoil, handling and fuel burn.</summary>
public sealed record BlueprintProperty(string Key, string Name, bool LowerIsBetter);
