using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Pricing;

namespace Mining.App.Tests;

public class OreFinderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_chosen_ores_card_lists_the_terminals_that_buy_it_with_report_ages()
    {
        var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default) { Clock = () => Now };
        var recent = Now.AddHours(-3).ToUnixTimeSeconds();
        var old = Now.AddDays(-90).ToUnixTimeSeconds();
        vm.Sell = SellBook.FromUexJson($$"""
            { "status": "ok", "data": [
              { "commodity_name": "Gold", "terminal_name": "Area 18", "price_sell": 6000, "date_modified": {{recent}} },
              { "commodity_name": "Gold", "terminal_name": "Far Away", "price_sell": 5000, "date_modified": {{old}} } ] }
            """, OreCatalog.Default, Now);
        vm.ChosenOre = "Gold";

        var sells = vm.OreCard!.SellPoints;
        Assert.Equal(["Area 18", "Far Away"], sells.Select(s => s.Terminal));
        Assert.Equal("6,000 aUEC", sells[0].PriceText);
        Assert.Equal("3 h 0 min ago", sells[0].AgeText);
        Assert.False(sells[0].IsOld);
        Assert.True(sells[1].IsOld);
        Assert.True(vm.OreCard.HasSellPoints);
    }

    [Fact]
    public void Blueprints_the_player_has_received_are_marked_and_listed_first()
    {
        var dir = Path.Combine(Path.GetTempPath(), "owned-vm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "Game.log"),
                "<2026-11-21T01:03:49.017Z> [Notice] <SHUDEvent_OnNotification> Added notification \"Received Blueprint: Holdstrong: \" [1] to queue.\n");
            var json = """{ "ores": { "Stileron": { "blueprints": [ { "name": "FR-76", "slots": 2 }, { "name": "Holdstrong", "slots": 2 } ] } } }""";
            var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default)
            {
                Atlas = OreAtlas.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))),
                ChosenOre = "Stileron",
            };
            Assert.Equal("No blueprints read from the game log yet.", vm.OwnedText);
            Assert.All(vm.OreCard!.Blueprints, b => Assert.False(b.IsOwned));

            vm.ScanOwned = () => vm.OwnedBlueprints.Scan(dir);
            vm.RescanOwned();

            Assert.Equal(["Holdstrong", "FR-76"], vm.OreCard!.Blueprints.Select(b => b.Name));
            Assert.True(vm.OreCard.Blueprints[0].IsOwned);
            Assert.False(vm.OreCard.Blueprints[1].IsOwned);
            Assert.Equal("1 new from the log; 1 in all.", vm.OwnedText);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_blueprint_with_no_known_source_is_greyed_listed_last_and_says_why_unless_owned()
    {
        var json = """{ "ores": { "Stileron": { "blueprints": [ { "name": "Ghost", "slots": 3, "noKnownSource": true }, { "name": "FR-76", "slots": 2 }, { "name": "Shade", "slots": 1, "noKnownSource": true } ] } } }""";
        var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default)
        {
            Atlas = OreAtlas.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))),
            ChosenOre = "Stileron",
        };

        var rows = vm.OreCard!.Blueprints;
        Assert.Equal(["FR-76", "Ghost", "Shade"], rows.Select(b => b.Name));
        Assert.False(rows[0].IsUnobtainable);
        Assert.Null(rows[0].UnobtainableText);
        Assert.True(rows[1].IsUnobtainable);
        Assert.Equal("Exists in game but recipe not obtainable: no mission rewards it.", rows[1].UnobtainableText);

        // A player who has it got it somehow: it is not greyed.
        var owned = new OreBlueprintRow("Ghost", "", "", IsOwned: true, NoKnownSource: true);
        Assert.False(owned.IsUnobtainable);
        Assert.Null(owned.UnobtainableText);
    }

    [Fact]
    public void Reading_the_log_without_a_game_folder_says_so()
    {
        var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default) { ScanOwned = () => null };
        vm.RescanOwned();
        Assert.Contains("not found", vm.OwnedText);
    }

    [Fact]
    public void Ticking_an_ore_in_the_finders_list_makes_it_a_target_and_marks_its_card()
    {
        var settings = new Settings();
        var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default) { ChosenOre = "Gold" };
        Assert.False(vm.HasTargets);
        var row = vm.OreRows.Single(r => r.Name == "Gold");
        Assert.False(row.Choice!.IsTarget);
        row.Choice.IsTarget = true;
        Assert.Contains("Gold", settings.TargetOres);
        Assert.True(vm.HasTargets);
        Assert.True(vm.OreCard!.IsTarget);
    }

    [Fact]
    public void Without_sell_prices_the_card_has_none()
    {
        var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default) { ChosenOre = "Gold" };
        Assert.False(vm.OreCard!.HasSellPoints);
    }
}
