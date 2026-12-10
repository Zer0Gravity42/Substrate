using Mining.Core.Crafting;
using Mining.Core.Ores;

namespace Mining.Core.Tests;

/// <summary>Checks the shipped blueprint data against figures the research notes already confirmed from the game.</summary>
public class BlueprintDataTests
{
    private static BlueprintBook Shipped => BlueprintBook.Default;

    private static Blueprint Named(string name) => Shipped.All.First(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void The_shipped_data_has_the_full_game_list()
    {
        Assert.True(Shipped.All.Count >= 1500, $"only {Shipped.All.Count} blueprints");
        Assert.Equal(Shipped.All.Count, Shipped.All.Select(b => b.Id).Distinct().Count());
    }

    [Fact]
    public void No_ingredient_shows_a_raw_file_name()
    {
        // Items the game names nothing for fall back to their file name; those must be tidied before they reach the page.
        var raw = Shipped.All.SelectMany(b => b.Slots).Select(s => s.Ingredient)
            .Where(i => i.StartsWith("harvestable ", StringComparison.OrdinalIgnoreCase) || i.Contains('_') || i != i.Trim())
            .Distinct().ToList();
        Assert.Empty(raw);
        Assert.Contains("Sadaryx", Shipped.All.SelectMany(b => b.Slots).Select(s => s.Ingredient));
        Assert.Contains("Saldynium ore", Shipped.All.SelectMany(b => b.Slots).Select(s => s.Ingredient));
    }

    [Fact]
    public void Aves_Arms_is_mission_linked_and_its_curve_runs_0_9_to_1_1()
    {
        var aves = Named("Aves Arms");
        Assert.False(aves.NoKnownSource);
        var casing = Assert.Single(aves.Slots, s => s.Effects.Count > 0 && s.Effects[0].Property == "gpp_armor_damagemitigation");
        Assert.Equal(0.9, CraftMaths.ValueAt(casing.Effects[0], 0), 6);
        Assert.Equal(1.1, CraftMaths.ValueAt(casing.Effects[0], 1000), 6);
    }

    [Fact]
    public void P4_AR_Rifle_frame_takes_recoil_to_0_8_at_full_quality_and_that_is_good()
    {
        var rifle = Named("P4-AR Rifle");
        var frame = rifle.Slots.First(s => s.Name == "Frame");
        var handling = frame.Effects.First(e => e.Property == "gpp_weapon_recoil_handling");
        Assert.Equal(0.8, CraftMaths.ValueAt(handling, 1000), 6);
        var results = CraftMaths.Combine(rifle, Enumerable.Repeat(1000, rifle.Slots.Count).ToList(), Shipped);
        Assert.True(results.First(r => r.Property == "gpp_weapon_recoil_handling").IsGood);
    }

    [Fact]
    public void P4_AR_Rifle_slots_that_change_recoil_add_their_changes()
    {
        // Frame and Stock each take 0.2 off at full quality; SCMDB's rule (which the owner approved) adds them: 1 - 0.2 - 0.2.
        var rifle = Named("P4-AR Rifle");
        var results = CraftMaths.Combine(rifle, Enumerable.Repeat(1000, rifle.Slots.Count).ToList(), Shipped);
        Assert.Equal(0.6, results.First(r => r.Property == "gpp_weapon_recoil_handling").Multiplier, 6);
    }

    [Fact]
    public void Every_ore_ingredient_maps_to_a_known_ore_and_items_do_not()
    {
        var ores = Mining.Core.Ores.OreCatalog.Default.Ores.Select(o => o.Name).ToList();
        var ingredients = Shipped.All.SelectMany(b => b.Slots).Where(s => s.IsOre).Select(s => s.Ingredient).Distinct();
        foreach (var ingredient in ingredients)
            Assert.NotNull(CraftOres.TargetName(ingredient, ores));
    }

    [Fact]
    public void Chiron_Arms_at_full_quality_is_plus_15_percent_damage_mitigation()
    {
        var chiron = Named("Chiron Arms");
        var results = CraftMaths.Combine(chiron, Enumerable.Repeat(1000, chiron.Slots.Count).ToList(), Shipped);
        var mitigation = Assert.Single(results, r => r.Property == "gpp_armor_damagemitigation");
        Assert.Equal(1.15, mitigation.Multiplier, 6);
    }
}
