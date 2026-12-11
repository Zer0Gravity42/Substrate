using Mining.App.ViewModels;
using Mining.Core.Career;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Refining;

namespace Mining.App.Tests;

public class CareerViewModelTests
{
    private static MainViewModel Vm()
    {
        var s = new Settings();
        return new MainViewModel(() => s, _ => { }, OreCatalog.Default);
    }

    private static LedgerEntry E(string order, string material, double? scuIn, int? quality = null) =>
        new(order + ":0", "2026-12-09", "Levski", "Dinyx Solventation", material, quality, scuIn, null, null, null, 60, false);

    [Fact]
    public void Refreshing_reads_the_ledger_into_the_career()
    {
        var vm = Vm();
        var ledger = new RefineryLedger();
        ledger.Add(E("o1", "Stileron", 32, 905));
        vm.RefineryLedger = ledger;
        vm.CareerTracker = new CareerTracker(new CareerStore(null));

        Assert.NotNull(vm.Career);
        Assert.Equal(448, vm.Career!.RefineryXp);
        Assert.Equal("Apprentice", vm.Career.RankTitle);
    }

    [Fact]
    public void Refresh_raises_a_change_for_the_career()
    {
        var vm = Vm();
        vm.CareerTracker = new CareerTracker(new CareerStore(null));
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.RefreshCareer();

        Assert.Contains(nameof(MainViewModel.Career), raised);
    }

    [Fact]
    public void A_finished_order_updates_the_career_at_once()
    {
        var now = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
        var s = new Settings();
        var vm = new MainViewModel(() => s, _ => { }, OreCatalog.Default) { Clock = () => now };
        var book = new RefineryBook();
        vm.RefineryLedger = new RefineryLedger();
        vm.RefineryOrders = book;
        vm.CareerTracker = new CareerTracker(new CareerStore(null));
        book.Put(new RefineryOrder("a", "Levski", "Quantanium", 8, now, TimeSpan.FromMinutes(30))
        {
            Auto = true,
            Method = "Dinyx Solventation",
            Parts = [new RefineryPart("Quantanium", 700, 400, 800)],
        });
        Assert.Equal(0, vm.Career!.RefineryXp);

        now = now.AddMinutes(31);
        vm.TickOrders();

        Assert.True(vm.Career!.RefineryXp > 0);
        Assert.Contains("a18", vm.Career.Earned);
    }

    [Fact]
    public void With_no_tracker_there_is_no_career()
    {
        var vm = Vm();
        vm.RefreshCareer();
        Assert.Null(vm.Career);
    }
}
