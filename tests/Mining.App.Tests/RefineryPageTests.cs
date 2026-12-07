using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Pricing;
using Mining.Core.Refining;

namespace Mining.App.Tests;

public class RefineryPageTests
{
    private DateTimeOffset _now = new(2026, 12, 4, 20, 0, 0, TimeSpan.Zero);
    private readonly Settings _settings = new();

    private const string Prices = """
        {"status":"ok","data":[ {"name":"Gold","price_sell":10000}, {"name":"Taranite","price_sell":20000} ]}
        """;

    private MainViewModel Vm(bool prices = true)
    {
        var vm = new MainViewModel(() => _settings, _ => { }, OreCatalog.Default) { Clock = () => _now };
        if (prices) vm.Prices = PriceBook.FromUexJson(Prices, _now);
        vm.RefineryOrders = new RefineryBook();
        return vm;
    }

    private static string Local(DateTimeOffset t) => t.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    private static void Add(MainViewModel vm, string contents, string scu, string time)
    {
        vm.NewOrderStation = "ARC-L1";
        vm.NewOrderContents = contents;
        vm.NewOrderScu = scu;
        vm.NewOrderTime = time;
        vm.AddOrder();
    }

    [Fact]
    public void A_running_order_shows_its_progress_and_a_cancel_and_a_ready_one_a_collect()
    {
        var vm = Vm();
        Add(vm, "Gold", "10", "2h");
        var row = Assert.Single(vm.OrderRows);
        Assert.Equal(0, row.Progress, 3);
        Assert.Equal("Cancel", row.ActionText);
        Assert.Equal("REFINING", row.StatusText);

        _now = _now.AddHours(1);
        vm.TickOrders();
        Assert.Equal(0.5, vm.OrderRows[0].Progress, 3);

        _now = _now.AddHours(2);
        vm.TickOrders();
        Assert.Equal(1, vm.OrderRows[0].Progress, 3);
        Assert.Equal("Collect", vm.OrderRows[0].ActionText);
        Assert.Equal("READY", vm.OrderRows[0].StatusText);
    }

    [Fact]
    public void A_one_ore_order_gets_an_estimated_value_and_a_mixed_one_does_not()
    {
        var vm = Vm();
        Add(vm, "Gold", "10", "2h");
        Assert.StartsWith("≈ ", vm.OrderRows[0].ValueText);
        Assert.EndsWith(" aUEC", vm.OrderRows[0].ValueText);

        Add(vm, "Gold, Taranite", "10", "3h");
        Assert.Equal("", vm.OrderRows.Single(r => r.Contents.Contains(',')).ValueText);
    }

    [Fact]
    public void Without_prices_no_value_is_guessed()
    {
        var vm = Vm(prices: false);
        Add(vm, "Gold", "10", "2h");
        Assert.Equal("", vm.OrderRows[0].ValueText);
    }

    [Fact]
    public void The_summary_counts_ready_and_refining_and_says_when_the_next_is_done()
    {
        var vm = Vm();
        Assert.False(vm.HasOrders);
        Add(vm, "Gold", "10", "1h");
        Add(vm, "Taranite", "4", "3h");
        Assert.Equal("0", vm.ReadyCountText);
        Assert.Equal("2", vm.RefiningCountText);
        Assert.Contains(Local(_now.AddHours(1)), vm.NextDoneText);

        _now = _now.AddMinutes(90);
        vm.TickOrders();
        Assert.Equal("1", vm.ReadyCountText);
        Assert.Equal("1", vm.RefiningCountText);
        Assert.Contains(Local(_now.AddMinutes(-90).AddHours(3)), vm.NextDoneText);
        Assert.StartsWith("≈ ", vm.OnOrderValueText);
    }

    [Fact]
    public void The_new_order_form_is_open_only_when_there_are_no_orders()
    {
        var vm = Vm();
        Assert.True(vm.NewOrderOpen);
        Add(vm, "Gold", "10", "1h");
        Assert.False(vm.NewOrderOpen);
    }
}
