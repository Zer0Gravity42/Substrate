using System.Globalization;

namespace Mining.Core.Loadout;

/// <summary>
/// One head seat as saved: the head, its module slots (blank = empty), and the crafted laser-power bonus in percent (0 = none).
/// Saved as "head|module|module" with an optional last part such as "+21.72%" for the bonus.
/// </summary>
public sealed record RigEntry(string Head, IReadOnlyList<string> Modules, double BonusPct)
{
    /// <summary>Reads a saved seat. A missing or blank entry is an empty seat with no bonus.</summary>
    public static RigEntry Parse(string? text)
    {
        var parts = (text ?? "").Split('|').ToList();
        var bonus = 0.0;
        if (parts.Count > 1 && parts[^1].EndsWith('%')
            && double.TryParse(parts[^1][..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && double.IsFinite(b))
        {
            bonus = b;
            parts.RemoveAt(parts.Count - 1);
        }
        return new RigEntry(parts[0], parts.Skip(1).ToList(), bonus);
    }

    /// <summary>The saved text for this seat. The bonus part is written only when it is not zero.</summary>
    public string Format()
    {
        var parts = new List<string> { Head };
        parts.AddRange(Modules);
        if (BonusPct != 0)
            parts.Add(BonusPct.ToString("+0.##;-0.##", CultureInfo.InvariantCulture) + "%");
        return string.Join("|", parts);
    }
}
