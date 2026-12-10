using System.Text.RegularExpressions;

namespace Mining.Core.Crafting;

/// <summary>How a blueprint is named on the page: its kind and size, for example "Shield S4" or "Armour".</summary>
public static partial class BlueprintKinds
{
    /// <summary>
    /// The type with its size when it has one ("Shield" + "size4" gives "Shield S4"; "Armour" alone gives "Armour"). A blueprint with no
    /// type is a mission item.
    /// </summary>
    public static string Label(string? type, string? subtype)
    {
        if (string.IsNullOrWhiteSpace(type)) return "Mission item";
        var kind = type.Trim();
        if (string.IsNullOrWhiteSpace(subtype)) return kind;
        var size = SizeOf().Match(subtype.Trim());
        return size.Success ? $"{kind} S{size.Groups[1].Value}" : kind;
    }

    [GeneratedRegex(@"^(?:size|s)?\s*(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex SizeOf();
}
