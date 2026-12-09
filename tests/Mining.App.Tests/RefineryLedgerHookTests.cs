using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Refining;

namespace Mining.App.Tests;

public class RefineryLedgerHookTests
{
    private DateTimeOffset _now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private (MainViewModel Vm, RefineryBook Book, RefineryLedger Ledger) Make(RefineryBook? book = null, RefineryLedger? ledger = null)
    {
        var settings = new Settings();
        var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default) { Clock = () => _now };
        book ??= new RefineryBook();
        ledger ??= new RefineryLedger();
        vm.RefineryLedger = ledger;
        vm.RefineryOrders = book;
        return (vm, book, ledger);
    }

    private RefineryOrder Read(string id, TimeSpan runs) =>
        new(id, "Levski", "Quantanium", 8, _now, runs)
        {
            Auto = true,
            Method = "Dinyx Solventation",
            Cost = 900,
            Parts = [new RefineryPart("Quantanium", 700, 400, 800)],
        };

    [Fact]
    public void A_done_order_is_recorded_when_the_tick_announces_it()
    {
        var (vm, book, ledger) = Make();
        book.Put(Read("a", TimeSpan.FromMinutes(30)));
        vm.TickOrders();
        Assert.Empty(ledger.Entries);          // not done yet

        _now = _now.AddMinutes(31);
        vm.TickOrders();

        var e = Assert.Single(ledger.Entries);
        Assert.Equal("a:0", e.Id);
        Assert.Equal("2026-12-09", e.Day);
        Assert.False(e.Typed);
    }

    [Fact]
    public void An_order_collected_before_the_tick_is_still_recorded()
    {
        var (vm, book, ledger) = Make();
        book.Put(Read("a", TimeSpan.FromMinutes(30)));
        _now = _now.AddMinutes(31);

        vm.CollectOrder("a");                   // collected in the same second it finished, before any tick

        Assert.Single(ledger.Entries);
        Assert.Empty(book.Orders);
    }

    [Fact]
    public void An_order_that_is_not_done_is_not_recorded_when_removed()
    {
        var (vm, book, ledger) = Make();
        book.Put(Read("a", TimeSpan.FromMinutes(30)));
        vm.CollectOrder("a");
        Assert.Empty(ledger.Entries);
    }

    [Fact]
    public void An_order_that_finished_while_the_app_was_closed_is_recorded_once()
    {
        var book = new RefineryBook();
        var ledger = new RefineryLedger();
        book.Put(Read("a", TimeSpan.FromMinutes(30)));
        _now = _now.AddHours(5);

        var (vm, _, _) = Make(book, ledger);     // start-up: already done
        vm.TickOrders();
        var (vm2, _, _) = Make(book, ledger);    // and again after another restart
        vm2.TickOrders();

        Assert.Single(ledger.Entries);
    }

    [Fact]
    public void A_typed_order_is_marked_typed_in_the_ledger()
    {
        var (vm, book, ledger) = Make();
        vm.NewOrderStation = "Levski";
        vm.NewOrderContents = "Silicon";
        vm.NewOrderScu = "12";
        vm.NewOrderTime = "10m";
        vm.AddOrder();
        _now = _now.AddMinutes(11);
        vm.TickOrders();

        var e = Assert.Single(ledger.Entries);
        Assert.True(e.Typed);
        Assert.Equal("Silicon", e.Material);
    }

    [Fact]
    public void The_estimated_value_uses_the_price_the_view_model_is_given()
    {
        var (vm, book, ledger) = Make();
        vm.PricePerScu = material => material == "Quantanium" ? 120 : null;
        book.Put(Read("a", TimeSpan.FromMinutes(30)));
        _now = _now.AddMinutes(31);
        vm.TickOrders();

        Assert.Equal(4.0 * 120, Assert.Single(ledger.Entries).ValueAuec);
    }
}
