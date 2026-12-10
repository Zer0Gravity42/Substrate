namespace Mining.Core.Crafting;

/// <summary>Maps a blueprint's ingredient to the ore it is, for the page's "target these ores" action.</summary>
public static class CraftOres
{
    /// <summary>The game's name for an ore where it differs from ours.</summary>
    private static readonly Dictionary<string, string> GameNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Pressurized Ice"] = "Ice",
        ["Quantanium"] = "Quantainium", // the game spells it this way in its item data
    };

    /// <summary>
    /// The ore's name in <paramref name="oreNames"/> (the app's own list, with its own spelling and case) for an ingredient, or null when the
    /// ingredient is not one of those ores (an item, or a gem).
    /// </summary>
    public static string? TargetName(string ingredient, IEnumerable<string> oreNames)
    {
        if (string.IsNullOrWhiteSpace(ingredient)) return null;
        var name = GameNames.TryGetValue(ingredient.Trim(), out var mapped) ? mapped : ingredient.Trim();
        return oreNames.FirstOrDefault(o => string.Equals(o, name, StringComparison.OrdinalIgnoreCase));
    }
}
