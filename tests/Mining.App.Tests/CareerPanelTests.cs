using Mining.App.ViewModels;
using Mining.Core.Career;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Refining;

namespace Mining.App.Tests;

public class CareerPanelTests
{
    private static LedgerEntry E(string order, string material, double? scuIn, int? quality = null, bool typed = false) =>
        new(order + ":0", "2026-12-09", "Levski", "Dinyx Solventation", material, quality, scuIn, null, null, null, 60, typed);

    private static MainViewModel Vm(params LedgerEntry[] entries)
    {
        var s = new Settings();
        var vm = new MainViewModel(() => s, _ => { }, OreCatalog.Default);
        var ledger = new RefineryLedger();
        foreach (var e in entries) ledger.Add(e);
        vm.RefineryLedger = ledger;
        vm.CareerTracker = new CareerTracker(new CareerStore(null));
        return vm;
    }

    [Fact]
    public void The_rank_lines_show_where_the_player_stands()
    {
        var vm = Vm(E("o1", "Stileron", 32, 905)); // 448 XP

        Assert.Equal("Apprentice", vm.CareerRankText);
        Assert.Equal("Rank 3 of 15", vm.CareerRankLine);
        Assert.Equal("3", vm.CareerRankNumber);
        Assert.Equal("448 / 500 XP", vm.CareerXpText);
        Assert.Equal("Next: Journeyman at 500 XP", vm.CareerNextText);
        Assert.Equal((448 - 250) / 250.0, vm.CareerBarFraction, 6);
    }

    [Fact]
    public void The_top_rank_has_a_full_bar_and_no_next()
    {
        var vm = Vm(Enumerable.Range(0, 150).Select(i => E("o" + i, "Quantainium", 96)).ToArray());

        Assert.Equal("Legend", vm.CareerRankText);
        Assert.Equal("Top rank reached", vm.CareerNextText);
        Assert.Equal(1.0, vm.CareerBarFraction);
        Assert.EndsWith("XP, top rank", vm.CareerXpText);
    }

    [Fact]
    public void With_no_career_yet_it_reads_as_a_new_trainee()
    {
        var s = new Settings();
        var vm = new MainViewModel(() => s, _ => { }, OreCatalog.Default);

        Assert.Equal("Trainee", vm.CareerRankText);
        Assert.Equal(0, vm.CareerBarFraction);
        Assert.Equal(30, vm.CareerGroups.Sum(g => g.Rows.Count));
        Assert.Equal("0 / 30", vm.CareerEarnedText);
    }

    [Fact]
    public void Hidden_achievements_show_no_name_until_earned()
    {
        var before = Vm().CareerGroups.Single(g => g.Name == "Hidden").Rows;
        Assert.All(before, r => Assert.Equal("Hidden", r.Name));

        var after = Vm(E("o1", "Iron", 0.5)).CareerGroups.Single(g => g.Name == "Hidden").Rows;
        Assert.Contains(after, r => r.Name == "Pebble" && r.Earned);
    }

    [Fact]
    public void Each_row_shows_its_progress_and_xp()
    {
        var rows = Vm(E("o1", "Iron", 10)).CareerGroups.Single(g => g.Name == "Refinery").Rows;

        var first = rows.Single(r => r.Name == "First Batch");
        Assert.True(first.Earned);
        Assert.Equal("Earned", first.ProgressText);
        Assert.Equal("+40 XP", first.XpText);
        Assert.Equal("1 / 12", rows.Single(r => r.Name == "Regular").ProgressText);
    }

    [Fact]
    public void Groups_come_in_the_design_order_with_their_counts()
    {
        var vm = Vm(E("o1", "Iron", 10));
        Assert.Equal(["Prospecting", "Up close", "Nights", "Refinery", "Quality", "Hidden"], vm.CareerGroups.Select(g => g.Name));
        Assert.Equal("1 / 6", vm.CareerGroups.Single(g => g.Name == "Refinery").CountText);
        Assert.Equal("1 / 30", vm.CareerEarnedText);
    }

    [Fact]
    public void The_stats_row_counts_orders_scu_and_rocks()
    {
        var vm = Vm(E("o1", "Iron", 10), E("o2", "Iron", 20, typed: true));
        Assert.Equal("2", vm.CareerOrdersValue);
        Assert.Equal("Orders finished (1 typed)", vm.CareerOrdersLabel);
        Assert.Equal("30", vm.CareerScuValue);
        Assert.Equal("0", vm.CareerRocksValue);

        var one = Vm(E("o1", "Iron", 10));
        Assert.Equal("1", one.CareerOrdersValue);
        Assert.Equal("Orders finished", one.CareerOrdersLabel);
    }

    [Fact]
    public void The_ladder_has_a_step_per_rank_and_marks_where_the_player_is()
    {
        var vm = Vm(E("o1", "Stileron", 32, 905)); // rank 3

        Assert.Equal(15, vm.CareerLadder.Count);
        Assert.Equal(["Trainee", "Rookie", "Apprentice"], vm.CareerLadder.Where(s => s.Reached).Select(s => s.Title));
        Assert.Equal("Apprentice", Assert.Single(vm.CareerLadder, s => s.Current).Title);
    }

    [Fact]
    public void The_xp_split_follows_refining_and_scanning()
    {
        var vm = Vm(E("o1", "Stileron", 32, 905));

        Assert.Equal("448 XP", vm.CareerXpTotalText);
        Assert.Equal(448, vm.CareerRefineryWidth.Value);
        Assert.Equal(0, vm.CareerScanWidth.Value);
        Assert.Equal("Refinery 448", vm.CareerRefineryLegend);
        Assert.Equal("Scanning 0", vm.CareerScanLegend);
    }

    [Fact]
    public void The_latest_xp_log_shows_the_newest_five_orders_first()
    {
        var entries = Enumerable.Range(1, 7).Select(i => E("o" + i, i == 7 ? "Stileron" : "Iron", i == 7 ? 32 : 10, i == 7 ? 905 : null)).ToArray();
        entries[6] = entries[6] with { Typed = false };
        entries[5] = entries[5] with { Typed = true };
        var log = Vm(entries).CareerLog;

        Assert.Equal(5, log.Count);
        Assert.Equal("Refined 32 SCU Stileron", log[0].Text);
        Assert.Equal("+168", log[0].XpText); // 30 base + 32 SCU x 4 + 10 for quality 900 (the career total of 448 adds two achievements)
        Assert.Equal(CareerRules.RarityOf("Stileron").ToString(), log[0].Rarity);
        Assert.False(log[0].Typed);
        Assert.True(log[1].Typed);
        Assert.Equal("Refined 10 SCU Iron", log[2].Text);
    }

    [Fact]
    public void The_log_is_empty_before_any_order()
    {
        Assert.Empty(Vm().CareerLog);
    }

    [Fact]
    public void Every_badge_has_its_own_icon_picked_in_the_gallery()
    {
        var rows = Vm().CareerGroups.SelectMany(g => g.Rows).ToList();
        Assert.Equal(30, rows.Count);
        Assert.All(rows, r => Assert.False(string.IsNullOrWhiteSpace(r.Icon), r.Code));
        Assert.Equal(30, rows.Select(r => r.Icon).Distinct().Count());
    }

    [Fact]
    public void Blip_shows_the_first_cluster_option_the_owner_picked()
    {
        var blip = Vm().CareerGroups.SelectMany(g => g.Rows).Single(r => r.Name == "Blip");
        Assert.Equal("M3.8 19A1.2 1.2 0 1 1 6.2 19A1.2 1.2 0 1 1 3.8 19ZM5 15A4 4 0 0 1 9 19", blip.Icon);
    }

    [Fact]
    public void A_badge_detail_says_what_it_asks_and_how_far_along_the_player_is()
    {
        var vm = Vm(E("o1", "Iron", 10));
        var rows = vm.CareerGroups.SelectMany(g => g.Rows).ToList();

        var earned = rows.Single(r => r.Name == "First Batch");
        Assert.Equal($"{earned.Ask} · Earned · +40 XP", earned.Detail);

        var locked = rows.Single(r => r.Name == "Regular");
        Assert.Equal($"{locked.Ask}, not yet · 1 / 12 · +100 XP", locked.Detail);

        var hidden = rows.First(r => r.Name == "Hidden");
        Assert.Equal("Keep mining to find it.", hidden.Detail);
    }

    [Fact]
    public void The_panel_starts_closed_and_opening_it_clears_the_dot()
    {
        var vm = Vm(E("o1", "Iron", 10));
        Assert.False(vm.CareerPanelOpen);
        Assert.True(vm.CareerHasNew);

        vm.ToggleCareerPanel();
        Assert.True(vm.CareerPanelOpen);
        Assert.False(vm.CareerHasNew);

        vm.ToggleCareerPanel();
        Assert.False(vm.CareerPanelOpen);

        vm.ToggleCareerPanel();
        vm.CloseCareerPanel();
        Assert.False(vm.CareerPanelOpen);
    }

    [Fact]
    public void An_achievement_earned_with_the_panel_open_does_not_light_the_dot()
    {
        var vm = Vm();
        vm.ToggleCareerPanel();
        vm.RefineryLedger.Add(E("o1", "Iron", 10));

        vm.RefreshCareer();

        Assert.Contains("a18", vm.Career!.Earned);
        Assert.False(vm.CareerHasNew);
    }

    [Fact]
    public void A_new_achievement_marks_the_pip_until_the_career_is_opened()
    {
        var vm = Vm(E("o1", "Iron", 10));
        Assert.True(vm.CareerHasNew);

        vm.CareerOpened();

        Assert.False(vm.CareerHasNew);
    }

    [Fact]
    public void Scu_refined_keeps_its_decimals_when_it_has_some()
    {
        Assert.Equal("10.5", Vm(E("o1", "Iron", 10.5)).CareerScuValue);
        Assert.Equal("30", Vm(E("o1", "Iron", 10), E("o2", "Iron", 20)).CareerScuValue);
    }

    [Fact]
    public void Pings_scanned_count_each_cluster_once_as_the_career_sees_it()
    {
        var vm = Vm();
        var now = DateTime.UtcNow;
        vm.CareerTracker!.ObserveCluster("Iron", "Stanton", 1, "Levski", 3, now);
        vm.CareerTracker.ObserveCluster("Iron", "Stanton", 1, "Levski", 3, now); // the same ping again is not new
        vm.CareerTracker.ObserveCluster("Iron", "Stanton", 2, "Levski", 3, now);
        vm.RefreshCareer();

        Assert.Equal("2", vm.CareerPingsValue);
    }
}
