using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Loadout;
using Mining.Core.Logging;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Tests;

public class ScanTopTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    private static MainViewModel Vm(Settings? settings = null)
    {
        settings ??= new Settings();
        return new MainViewModel(() => settings, _ => { }, OreCatalog.Default) { Clock = () => Now };
    }

    internal static PanelView Panel(double mass, double resistance, double scu, params (string Ore, double Pct, int Q, double Scu)[] rows)
    {
        var rect = new PixelRect(0, 0, 10, 10);
        var reading = new PanelReading(rect, mass, resistance, 970.14, Badge.Easy, rect, scu,
            rows.Select(r => new CompositionRow(r.Pct, r.Ore.ToUpperInvariant() + " (ORE)", r.Q, rect)).ToList(), 0.92);
        var summary = new Mining.Core.Analysis.PanelSummary(
            rows.Select(r => new Mining.Core.Analysis.ScuRow(r.Ore, false, r.Pct, r.Q, r.Scu, rect)).ToList(), null);
        return new PanelView(reading, new PanelValidation(true, null), summary, rows.Select(_ => (string?)"465k").ToList());
    }

    [Fact]
    public void The_deposit_shows_the_mass_the_stats_and_each_ore_with_its_value()
    {
        var vm = Vm(new Settings { TargetOres = ["Savrilium"] });
        Assert.Equal("—", vm.DepositMassText);
        vm.Latest = Make.State(EngineStatus.Active, panel: Panel(95129, 86, 38.34, ("Savrilium", 74.29, 322, 28.48), ("Gold", 9.95, 553, 3.81)));

        Assert.Equal("95,129", vm.DepositMassText);
        Assert.Equal("86 %", vm.DepositResistanceText);
        Assert.Equal("970.14", vm.DepositInstabilityText);
        Assert.Equal("38.34", vm.DepositScuText);
        var rows = vm.DepositRows;
        Assert.Equal(["Savrilium", "Gold"], rows.Select(r => r.Ore));
        Assert.Equal("Q322", rows[0].QualityText);
        Assert.Equal("74.29 %", rows[0].PercentText);
        Assert.Equal("28.48 SCU", rows[0].ScuText);
        Assert.Equal("465k aUEC", rows[0].ValueText);
        Assert.True(rows[0].IsTarget);
        Assert.False(rows[1].IsTarget);
        Assert.Equal("", vm.DepositNote);
        Assert.False(vm.ShowFarScan); // up close: the far scan steps aside
    }

    [GearFact]
    public void Every_gadget_row_lists_what_it_raises_and_what_it_lowers_on_their_own_side()
    {
        var vm = Vm(new Settings());
        vm.Latest = Make.State(EngineStatus.Active, panel: Panel(95129, 86, 38.34, ("Savrilium", 74.29, 322, 28.48)));

        Assert.NotEmpty(vm.GadgetRows);
        foreach (var row in vm.GadgetRows)
        {
            Assert.All(row.Ups, e => Assert.True(e.Up));
            Assert.All(row.Downs, e => Assert.False(e.Up));
            Assert.NotEmpty(row.Ups.Concat(row.Downs));
        }
    }

    [GearFact]
    public void Applying_a_gadget_remembers_the_rock_as_the_panel_showed_it_and_taking_it_off_forgets()
    {
        var settings = new Settings();
        var vm = Vm(settings);
        vm.Latest = Make.State(EngineStatus.Active, panel: Panel(95129, 86, 38.34, ("Savrilium", 74.29, 322, 28.48)));
        var gadget = vm.GadgetRows[0].Name;

        vm.ApplyGadgetCommand.Execute(gadget);
        Assert.Equal((95129.0, 86.0), (settings.LoadoutGadgetRockMassKg, settings.LoadoutGadgetRockResistancePct));

        vm.ApplyGadgetCommand.Execute(gadget);
        Assert.Null(settings.LoadoutGadgetRockMassKg);
    }

    [GearFact]
    public void A_gadget_is_applied_by_a_click_removed_by_another_and_the_hint_says_whether_one_could_help()
    {
        var vm = Vm();
        Assert.True(vm.HasGear);
        vm.LoadoutShip = vm.LoadoutShips.First(s => s.Contains("MOLE", StringComparison.OrdinalIgnoreCase));
        vm.Latest = Make.State(EngineStatus.Active, panel: Panel(95129, 86, 38.34, ("Savrilium", 74.29, 322, 28.48)));
        Assert.Contains("CANNOT", vm.BreakHeadline);
        Assert.StartsWith("Required power: 19,026", vm.BreakSummary);
        Assert.Contains("gadget", vm.GadgetHint, StringComparison.OrdinalIgnoreCase);

        var first = vm.GadgetRows[0].Name;
        vm.ApplyGadgetCommand.Execute(first);
        Assert.Equal(first, vm.GadgetSummary);
        Assert.True(vm.GadgetRows[0].IsApplied);
        vm.ApplyGadgetCommand.Execute(first);
        Assert.Equal("None", vm.GadgetSummary);
        Assert.All(vm.GadgetRows, g => Assert.False(g.IsApplied));
    }

    [Fact]
    public void The_plus_pickers_tick_adds_a_chip_and_the_chips_cross_removes_it()
    {
        var settings = new Settings();
        var vm = Vm(settings);
        Assert.Empty(vm.TargetChips);

        vm.Ores.Single(o => o.Name == "Gold").IsTarget = true;
        Assert.Equal(["Gold"], vm.TargetChips.Select(c => c.Name));

        vm.RemoveTargetCommand.Execute("Gold");
        Assert.Empty(vm.TargetChips);
        Assert.DoesNotContain("Gold", settings.TargetOres);
        Assert.False(vm.Ores.Single(o => o.Name == "Gold").IsTarget);
    }

    [Fact]
    public void The_systems_are_picked_by_hand_or_filled_from_the_log_and_survive_a_restart()
    {
        var settings = new Settings();
        var vm = Vm(settings);
        Assert.Equal("Not set", vm.LocationSystem);
        Assert.False(vm.HasLocation);

        vm.LocationFromLog(new LocationEvent("Crusader Industries", "Stanton", new DateTime(2026, 12, 4, 18, 13, 0)));
        Assert.Equal("Stanton", vm.LocationSystem);
        Assert.Equal("From the game log: entered Crusader Industries space at 18:13.", vm.LocationNote);

        vm.LocationFromLog(new LocationEvent("Levski", "Nyx", new DateTime(2026, 12, 9, 18, 36, 0), "Levski"));
        Assert.Equal("Nyx", vm.LocationSystem);
        Assert.Equal("From the game log: Nyx, at Levski at 18:36.", vm.LocationNote);

        vm.LocationSystem = "Pyro";
        Assert.Equal("", vm.LocationNote);
        Assert.Equal("Pyro", Vm(settings).LocationSystem); // saved in the settings

        settings.Location = "Narnia";
        Assert.Equal("Not set", Vm(settings).LocationSystem); // not a system we know

        vm.LocationSystem = "Not set";
        Assert.False(vm.HasLocation);
    }

    [Fact]
    public void The_edit_ship_button_opens_the_ships_page()
    {
        var vm = Vm();
        vm.EditShipCommand.Execute(null); // no window yet: nothing happens
        string? opened = null;
        vm.OpenPage = id => opened = id;
        vm.EditShipCommand.Execute(null);
        Assert.Equal("ships", opened);
    }

    [GearFact]
    public void Heads_and_gadget_are_summed_up_one_line_per_seat()
    {
        var vm = Vm();
        Assert.True(vm.HasGear);
        vm.LoadoutShip = vm.LoadoutShips.First(s => s.Contains("MOLE", StringComparison.OrdinalIgnoreCase));
        var rows = vm.HeadSummaries;
        Assert.Equal(["LEFT", "RIGHT", "MIDDLE"], rows.Select(r => r.Seat));
        Assert.All(rows, r => Assert.False(string.IsNullOrWhiteSpace(r.Text)));
        Assert.Equal("None", vm.GadgetSummary);
    }

    [Fact]
    public void The_rock_section_shows_only_while_a_rock_panel_is_being_read()
    {
        var now = Now;
        var vm = Vm();
        vm.Clock = () => now;
        Assert.False(vm.HasRockInfo);

        var rect = new PixelRect(0, 0, 10, 10);
        var panel = new PanelReading(rect, 50000, 40, 100, Badge.Easy, rect, 20, [], 0.92);
        vm.Latest = Make.State(EngineStatus.Active, panel: new PanelView(panel, new PanelValidation(true, null), null, []));
        Assert.True(vm.HasRockInfo);

        now = now.AddSeconds(5);
        Assert.True(vm.HasRockInfo); // one missed read does not blink it away

        now = now.AddSeconds(30);
        Assert.False(vm.HasRockInfo);
    }
}

public class GameVersionTests
{
    [Fact]
    public void The_last_game_version_seen_is_shown_and_kept_after_the_game_closes()
    {
        var settings = new Settings();
        var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
        Assert.Equal("", vm.GameVersionText);

        vm.GameSeen(new Mining.Core.Logging.GameLogInfo("4.10.201.48085", "13220821", "LIVE"));
        Assert.Equal("Game 4.10.201.48085 LIVE", vm.GameVersionText);
        Assert.Equal("4.10.201.48085 LIVE", settings.LastGameVersion);

        var reopened = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
        Assert.Equal("Game 4.10.201.48085 LIVE", reopened.GameVersionText);
    }
}
