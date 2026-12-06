using System.Globalization;
using Mining.Core.Analysis;
using Mining.Core.Ores;

namespace Mining.App.ViewModels;

/// <summary>One probable match on the Scan page: "Torite ×3", its rarity tag, and whether it is a target ore.</summary>
public sealed record ScanMatchRow(string Name, string CountText, Rarity Rarity, bool IsTarget)
{
    public string RarityText => Rarity.ToString().ToUpperInvariant();

    public static ScanMatchRow From(ScanMatch m) =>
        new(m.Ore.Name, "×" + m.Count.ToString(CultureInfo.InvariantCulture), m.Ore.Rarity, m.IsTarget);
}

/// <summary>One step of the cluster chart: "×3" over "11,700"; the read one is marked.</summary>
public sealed record ClusterStepRow(string CountText, string SignatureText, bool Matched)
{
    public static ClusterStepRow From(ClusterStep s) =>
        new("×" + s.Count.ToString(CultureInfo.InvariantCulture), s.Signature.ToString("N0", CultureInfo.InvariantCulture), s.Matched);
}

/// <summary>A target ore chip: its name in its rarity's colour.</summary>
public sealed record TargetChip(string Name, Rarity Rarity);
