using Mining.Core.Loadout;
using Mining.Core.Ores;
using Xunit;

namespace Mining.Core.Tests;

/// <summary>
/// The tables a release needs, as committed: a build from a fresh clone (no local files) must still have ships, heads,
/// gadgets, ore qualities and where each ore is found, or players get an empty ship list, no quality check and an empty
/// Ore Finder.
/// </summary>
public class ShippedDataTests
{
    [Fact]
    public void The_committed_gear_table_has_the_mining_ships_and_their_gear()
    {
        var gear = GearCatalog.Default;
        Assert.Contains(gear.Ships, s => GearCatalog.SameName(s.Name, "Argo MOLE"));
        Assert.Contains(gear.Ships, s => GearCatalog.SameName(s.Name, "MISC Prospector"));
        Assert.True(gear.Heads.Count >= 10, $"{gear.Heads.Count} heads");
        Assert.True(gear.Modules.Count >= 5, $"{gear.Modules.Count} modules");
        Assert.True(gear.Gadgets.Count >= 3, $"{gear.Gadgets.Count} gadgets");
    }

    [Fact]
    public void The_committed_quality_table_covers_the_ores()
    {
        var q = OreQualities.Default;
        Assert.NotNull(q.Source);
        Assert.True(OreCatalog.Default.Ores.Count(o => q.Knows(o.Name)) >= 20);
    }

    [Fact]
    public void The_committed_atlas_says_where_each_ore_is_found()
    {
        var atlas = OreAtlas.Default;
        Assert.NotNull(atlas.Source);
        Assert.Contains("SCMDB", atlas.Source);
        Assert.Contains("Stanton", atlas.Systems);
        Assert.True(OreCatalog.Default.Ores.Count(o => atlas.For(o.Name).Places.Count > 0) >= 20);
    }
}
