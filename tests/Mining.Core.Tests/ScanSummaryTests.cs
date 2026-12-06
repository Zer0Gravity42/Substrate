using Mining.Core.Analysis;
using Mining.Core.Ores;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

public class ScanSummaryTests
{
    private static readonly OreCatalog Catalog = OreCatalog.Default;
    private static readonly HashSet<string> NoTargets = new(StringComparer.OrdinalIgnoreCase);

    private static PingResult Ping(int number) =>
        new(PingState.Match, new PixelRect(10, 10, 40, 12), number, SignatureMatcher.Match(Catalog, number), number.ToString());

    [Fact]
    public void Every_ore_has_its_tier_from_its_signature_band()
    {
        Assert.Equal(Rarity.Legendary, Catalog.Find("Quantainium")!.Rarity);
        Assert.Equal(Rarity.Legendary, Catalog.Find("Stileron")!.Rarity);
        Assert.Equal(Rarity.Epic, Catalog.Find("Lindinium")!.Rarity);
        Assert.Equal(Rarity.Rare, Catalog.Find("Gold")!.Rarity);
        Assert.Equal(Rarity.Uncommon, Catalog.Find("Torite")!.Rarity);
        Assert.Equal(Rarity.Common, Catalog.Find("Ice")!.Rarity);
        Assert.All(Catalog.Ores, o => Assert.Equal(Ore.RarityOf(o.Signature), o.Rarity));
    }

    [Fact]
    public void A_signature_gives_its_matches_with_rarity_and_the_cluster_chart_of_the_first()
    {
        // 11,700 is Torite x3 (3,900 x 3), the owner's screenshot
        var s = ScanSummary.From(Ping(11700), Catalog, NoTargets)!;
        Assert.Equal(11700, s.Signature);
        var m = Assert.Single(s.Matches);
        Assert.Equal("Torite", m.Ore.Name);
        Assert.Equal(3, m.Count);
        Assert.Equal(Rarity.Uncommon, m.Ore.Rarity);
        // Uncommon clusters hold up to five rocks, so the chart has five steps.
        Assert.Equal([3900, 7800, 11700, 15600, 19500], s.Cluster.Select(c => c.Signature));
        Assert.Equal([3], s.Cluster.Where(c => c.Matched).Select(c => c.Count));
        Assert.Equal("Torite", s.ChartOre!.Name);
    }

    [Fact]
    public void The_cluster_chart_has_one_step_per_rock_the_rarity_can_hold()
    {
        Assert.Equal(2, ScanSummary.From(Ping(3200), Catalog, NoTargets)!.Cluster.Count);   // Legendary
        Assert.Equal(6, ScanSummary.From(Ping(4300), Catalog, NoTargets)!.Cluster.Count);   // Common
    }

    [Fact]
    public void Matches_are_ordered_rarest_and_fewest_rocks_first_and_targets_are_marked()
    {
        // Made-up ores that share a number: 200 is common Alpha x2 and epic Beta x1 (the real catalog has no overlap under the cluster limits).
        var overlap = OreCatalog.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            """{ "maxRocks": 12, "ores": [ { "name": "Alpha", "signature": 100, "rarity": "common" }, { "name": "Beta", "signature": 200, "rarity": "epic" } ] }""")));
        var ping = new PingResult(PingState.Complex, new PixelRect(10, 10, 40, 12), 200, SignatureMatcher.Match(overlap, 200), "200");
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Alpha" };

        var s = ScanSummary.From(ping, overlap, targets)!;

        Assert.Equal(["Beta", "Alpha"], s.Matches.Select(x => x.Ore.Name));
        Assert.Equal([false, true], s.Matches.Select(x => x.IsTarget));
    }

    [Fact]
    public void A_ping_with_no_number_or_no_match_has_no_chart()
    {
        Assert.Null(ScanSummary.From(new PingResult(PingState.Unclear, default, null, [], null), Catalog, NoTargets));
        var none = ScanSummary.From(new PingResult(PingState.NoMatch, default, 1234, [], "1234"), Catalog, NoTargets)!;
        Assert.Empty(none.Matches);
        Assert.Null(none.ChartOre);
        Assert.Empty(none.Cluster);
    }
}
