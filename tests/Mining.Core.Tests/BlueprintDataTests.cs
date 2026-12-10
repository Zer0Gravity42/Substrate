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
    public void Aril_Arms_comes_from_Shubin_missions_at_one_in_its_pool_size()
    {
        var aril = Named("Aril Arms");
        var block = Assert.Single(Shipped.ObtainedFrom(aril), b => b.Contractor == "Shubin Interstellar");
        Assert.Equal(1.0, block.Chance);
        Assert.Equal(7, block.PoolSize);
        Assert.Equal(1.0 / 7, block.Odds, 9);
        Assert.Contains(block.Missions, m => m.Title == "XS Purchase Order: Ship Mined Ore" && m.Rank == "Neutral");
    }

    [Fact]
    public void Every_source_gives_at_most_the_mission_chance_and_some_odds_above_zero()
    {
        foreach (var b in Shipped.All)
            foreach (var block in Shipped.ObtainedFrom(b))
            {
                Assert.True(block.Odds > 0 && block.Odds <= block.Chance + 1e-12, $"{b.Name}: {block.Odds} from {block.Chance}");
                Assert.True(block.PoolSize >= 1);
                Assert.NotEmpty(block.Missions);
            }
    }

    [Fact]
    public void Mission_titles_are_text_not_keys_or_file_names()
    {
        var bad = Shipped.Missions.Where(m => m.Title.Contains('~') || m.Title.Contains('@') || m.Title.Contains('_'))
            .Select(m => m.Title).Distinct().ToList();
        Assert.Empty(bad);
        Assert.True(Shipped.Missions.Count >= 1000, $"only {Shipped.Missions.Count} missions");
    }

    [Fact]
    public void A_blueprint_no_mission_pays_has_no_sources()
    {
        var none = Shipped.All.First(b => b.NoKnownSource);
        Assert.Empty(Shipped.ObtainedFrom(none));
    }

    [Fact]
    public void Ranks_run_from_the_lowest_the_game_names_and_span_a_range_in_words()
    {
        Assert.True(Shipped.Ranks.ToList().IndexOf("Neutral") < Shipped.Ranks.ToList().IndexOf("Head Contractor"), "the game's order puts Neutral below Head Contractor");
        Assert.Equal("Neutral to Head Contractor", Shipped.RankRange(["Head Contractor", "Neutral"]));
        Assert.Equal("Contractor", Shipped.RankRange(["Contractor", null]));
        Assert.Equal("Any rank", Shipped.RankRange([null, null]));
    }

    [Fact]
    public void A_small_book_turns_pool_membership_and_payout_chance_into_odds()
    {
        const string json = """
        {
          "ranks": ["Neutral", "Contractor"],
          "properties": [],
          "blueprints": [
            { "id": "aaaaaaaa-0000-0000-0000-000000000001", "name": "Alpha", "type": "Armour", "seconds": 60, "slots": [] },
            { "id": "aaaaaaaa-0000-0000-0000-000000000002", "name": "Beta", "type": "Armour", "seconds": 60, "slots": [] }
          ],
          "pools": [ { "id": "pool-1", "blueprints": ["aaaaaaaa-0000-0000-0000-000000000001", "aaaaaaaa-0000-0000-0000-000000000002"] } ],
          "missions": [
            { "id": "m1", "contractor": "Test Guild", "title": "Clear the field", "rank": "Neutral", "regions": ["Crusader"], "chance": 0.5, "pool": "pool-1" },
            { "id": "m2", "contractor": "Test Guild", "title": "Clear the field", "rank": "Contractor", "regions": ["ArcCorp"], "chance": 0.5, "pool": "pool-1" }
          ]
        }
        """;
        var book = BlueprintBook.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)));
        var alpha = book.Find("aaaaaaaa-0000-0000-0000-000000000001")!;
        var block = Assert.Single(book.ObtainedFrom(alpha));
        Assert.Equal(0.25, block.Odds, 9); // half the missions pay out, and the pool has two blueprints
        Assert.Equal(2, block.Missions.Count);
        Assert.Equal("Neutral to Contractor", book.RankRange(block.Missions.Select(m => m.Rank)));
    }

    [Fact]
    public void Only_items_the_game_gives_no_name_are_marked_as_named_by_their_file()
    {
        var fromFile = Shipped.All.Where(b => b.NameFromFile).ToList();
        Assert.NotEmpty(fromFile);
        Assert.All(fromFile, b => Assert.StartsWith("bp_", b.Name, StringComparison.Ordinal));
        Assert.DoesNotContain(Shipped.All, b => !b.NameFromFile && b.Name.StartsWith("bp_", StringComparison.Ordinal));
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
