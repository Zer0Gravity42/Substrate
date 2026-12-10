using System.Text;
using Mining.Core.Ores;

namespace Mining.Core.Tests;

public class OreAtlasTests
{
    private static OreAtlas Load(string json) => OreAtlas.Load(new MemoryStream(Encoding.UTF8.GetBytes(json)));

    private const string Sample = """
        {
          "source": "test table",
          "ores": {
            "Stileron": {
              "places": [
                { "system": "Pyro", "place": "Pyro I", "kind": "planet", "share": 0.04 },
                { "system": "Stanton", "place": "Aaron Halo", "kind": "belt", "share": 0.11 },
                { "system": "Nyx", "place": "Glaciem Ring", "kind": "belt", "share": 7 },
                { "system": "", "place": "nowhere" }
              ],
              "blueprints": [
                { "name": "Holdstrong", "slots": 1, "category": "shield" },
                { "name": "FR-76", "slots": 2, "category": "shield" },
                { "name": "" }
              ]
            },
            "Gold": { "places": [ { "system": "Stanton", "place": "Aaron Halo", "kind": "belt", "share": 0.3 } ] }
          }
        }
        """;

    [Fact]
    public void Places_come_most_common_first_and_bad_entries_are_dropped_or_blanked()
    {
        var atlas = Load(Sample);
        var facts = atlas.For("stileron");
        Assert.Equal(["Aaron Halo", "Pyro I", "Glaciem Ring"], facts.Places.Select(p => p.Place));
        Assert.Null(facts.Places[2].Share); // 7 is no share
        Assert.Equal("test table", atlas.Source);
    }

    [Fact]
    public void Blueprints_come_most_slots_first()
    {
        var facts = Load(Sample).For("Stileron");
        Assert.Equal(["FR-76", "Holdstrong"], facts.Blueprints.Select(b => b.Name));
    }

    [Fact]
    public void A_blueprint_no_mission_rewards_is_marked_and_others_are_not()
    {
        var facts = Load("""{ "ores": { "Gold": { "blueprints": [ { "name": "Ghost", "noKnownSource": true }, { "name": "Real" } ] } } }""").For("Gold");
        Assert.True(facts.Blueprints.Single(b => b.Name == "Ghost").NoKnownSource);
        Assert.False(facts.Blueprints.Single(b => b.Name == "Real").NoKnownSource);
    }

    [Fact]
    public void The_built_in_table_marks_blueprints_with_no_known_source_but_keeps_mission_rewards_and_event_ones()
    {
        var all = OreCatalog.Default.Ores.SelectMany(o => OreAtlas.Default.For(o.Name).Blueprints).ToList();
        if (all.Count == 0)
            return; // this build has only the empty table in the repository
        Assert.Contains(all, b => b.NoKnownSource);
        Assert.DoesNotContain(all, b => b.Name == "FR-76" && b.NoKnownSource); // only in an event pool: may still drop
        Assert.DoesNotContain(all, b => b.Name.Contains("Raider Camo") && b.NoKnownSource); // event missions do pay out
    }

    [Fact]
    public void Systems_are_in_a_fixed_order_and_a_place_lists_its_ores()
    {
        var atlas = Load(Sample);
        Assert.Equal(["Stanton", "Pyro", "Nyx"], atlas.Systems);
        Assert.Equal(["Gold", "Stileron"], atlas.AtPlace("Stanton", "aaron halo").Select(x => x.Ore));
    }

    [Fact]
    public void An_ore_the_table_does_not_cover_has_no_facts() =>
        Assert.Same(OreFacts.None, Load(Sample).For("Quartz"));

    [Fact]
    public void The_local_game_data_table_when_built_in_gives_stileron_its_shields()
    {
        var stileron = OreAtlas.Default.For("Stileron");
        if (stileron.Places.Count == 0)
            return; // this build has only the empty table in the repository
        Assert.Contains(stileron.Blueprints, b => b.Name == "FR-76" && b.Slots == 2);
        Assert.Contains(stileron.Places, p => p.System == "Pyro" && p.Share > 0);
    }

    [Fact]
    public void The_default_atlas_loads()
    {
        var atlas = OreAtlas.Default;
        Assert.NotNull(atlas);
        foreach (var ore in OreCatalog.Default.Ores)
            Assert.NotNull(atlas.For(ore.Name));
    }
}
