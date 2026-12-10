using Mining.App.ViewModels;
using Mining.Core.Career;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Refining;

namespace Mining.App.Tests;

public class CareerPageTests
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
        var vm = Vm(E("o1", "Stileron", 32, 905)); // 218 XP

        Assert.Equal("Rookie", vm.CareerRankText);
        Assert.Equal("Rank 2 of 15", vm.CareerRankLine);
        Assert.Equal("2", vm.CareerRankNumber);
        Assert.Equal("218 / 250 XP", vm.CareerXpText);
        Assert.Equal("Next: Apprentice at 250 XP", vm.CareerNextText);
        Assert.Equal((218 - 100) / 150.0, vm.CareerBarFraction, 6);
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
        Assert.Equal("+10 XP", first.XpText);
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
    public void The_orders_line_says_how_many_were_typed()
    {
        var vm = Vm(E("o1", "Iron", 10), E("o2", "Iron", 10, typed: true));
        Assert.Equal("2 orders, 1 typed", vm.CareerOrdersText);
        Assert.Equal("1 order", Vm(E("o1", "Iron", 10)).CareerOrdersText);
    }

    [Fact]
    public void A_new_achievement_marks_the_pip_until_the_career_is_opened()
    {
        var vm = Vm(E("o1", "Iron", 10));
        Assert.True(vm.CareerHasNew);

        vm.CareerOpened();

        Assert.False(vm.CareerHasNew);
    }
}
