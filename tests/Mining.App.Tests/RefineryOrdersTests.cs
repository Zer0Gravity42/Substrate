using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Refining;

namespace Mining.App.Tests;

public class RefineryOrdersTests
{
    private DateTimeOffset _now = new(2026, 12, 4, 20, 0, 0, TimeSpan.Zero);

    private MainViewModel Vm()
    {
        var settings = new Settings();
        var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default) { Clock = () => _now };
        vm.RefineryOrders = new RefineryBook();
        return vm;
    }

    [Fact]
    public void An_order_is_added_from_the_form_and_the_form_clears()
    {
        var vm = Vm();
        vm.NewOrderStation = "ARC-L1";
        vm.NewOrderContents = "Quantainium";
        vm.NewOrderScu = "32";
        vm.NewOrderTime = "1h 30m";
        vm.AddOrder();

        var row = Assert.Single(vm.OrderRows);
        Assert.Equal("Quantainium", row.Contents);
        Assert.Equal("32 SCU", row.ScuText);
        Assert.Equal("1h 30m", row.LeftText);
        Assert.False(row.IsDone);
        Assert.Equal("", vm.NewOrderContents);
        Assert.Equal("", vm.NewOrderTime);
        Assert.Equal("", vm.NewOrderProblem);
    }

    [Theory]
    [InlineData("Gold", "5", "soon")]
    [InlineData("", "5", "1h")]
    [InlineData("Gold", "five", "1h")]
    public void A_bad_form_is_refused_with_a_reason(string contents, string scu, string time)
    {
        var vm = Vm();
        vm.NewOrderContents = contents;
        vm.NewOrderScu = scu;
        vm.NewOrderTime = time;
        vm.AddOrder();
        Assert.Empty(vm.OrderRows);
        Assert.NotEqual("", vm.NewOrderProblem);
    }

    [Fact]
    public void A_finished_order_shows_done_counts_for_the_badge_and_is_announced_once()
    {
        var vm = Vm();
        vm.NewOrderContents = "Taranite";
        vm.NewOrderTime = "10m";
        vm.AddOrder();
        Assert.Equal(0, vm.RefineryDoneCount);

        _now = _now.AddMinutes(11);
        vm.TickOrders();
        vm.TickOrders();
        Assert.Equal(1, vm.RefineryDoneCount);
        Assert.Equal("DONE", vm.OrderRows[0].LeftText);
        Assert.Single(vm.Notices, n => n.Contains("Refinery order done", StringComparison.Ordinal));

        vm.OrderRows[0].Collect.Execute(null);
        Assert.Empty(vm.OrderRows);
        Assert.Equal(0, vm.RefineryDoneCount);
    }

    [Fact]
    public void The_refinery_button_shows_the_done_count()
    {
        var vm = Vm();
        vm.NewOrderContents = "Gold";
        vm.NewOrderTime = "1m";
        vm.AddOrder();
        var shell = new Mining.App.Shell.ShellViewModel(Mining.App.Shell.Modules.Default(() => vm.RefineryDoneCount));
        shell.RefreshBadges();
        Assert.False(shell.Items.Single(i => i.Id == "refinery").HasBadge);
        _now = _now.AddMinutes(2);
        shell.RefreshBadges();
        Assert.Equal("1", shell.Items.Single(i => i.Id == "refinery").BadgeText);
    }

    private static RefineryScreenReading Running(string header, int number, int seconds, string material = "Iron") =>
        new([new RefineryPanelReading(RefineryPanelKind.Processing, number, "", -1, seconds, -1,
            [new RefineryRowReading(material, 874, -1, 235, 235, 0)])], header, false);

    [Fact]
    public void An_order_read_off_the_terminal_shows_with_the_auto_tag_and_what_the_terminal_said()
    {
        var vm = Vm();
        var quote = new RefineryScreenReading([new RefineryPanelReading(RefineryPanelKind.Setup, 0, "Pyrometric Chromalysis", 1194, 442, -1,
            [new RefineryRowReading("Iron", 874, 484, 235)])], "LEVSKI", false);
        vm.TakeRefineryReading(quote, _now);
        vm.TakeRefineryReading(Running("LEVSKI", 1, 438), _now.AddSeconds(5));
        vm.TakeRefineryReading(Running("LEVSKI", 1, 437), _now.AddSeconds(6));

        var row = Assert.Single(vm.OrderRows);
        Assert.True(row.IsAuto);
        Assert.Equal("Levski", row.Station);
        Assert.Equal("Iron", row.Contents);
        Assert.Equal("2.35 SCU", row.ScuText);
        Assert.Equal("work order 1 · Pyrometric Chromalysis · cost 1,194 aUEC", row.Detail);
        Assert.Equal("from terminal", row.SourceText);
        Assert.Contains(vm.TakeRefineryNotes(), n => n.Contains("quote seen", StringComparison.Ordinal));

        _now = _now.AddMinutes(8);
        vm.TickOrders();
        Assert.Equal(1, vm.RefineryDoneCount);
        Assert.True(vm.AnyRefineryOrderDone);
    }

    [Fact]
    public void Typed_orders_have_no_auto_tag_and_no_detail()
    {
        var vm = Vm();
        vm.NewOrderContents = "Gold";
        vm.NewOrderTime = "1h";
        vm.AddOrder();
        var row = Assert.Single(vm.OrderRows);
        Assert.False(row.IsAuto);
        Assert.Equal("", row.Detail);
    }

    [Fact]
    public void A_terminal_whose_header_was_not_read_is_at_the_station_named_last_else_the_picked_one()
    {
        var vm = Vm();
        Assert.Equal("CRU-L1 Ambitious Dream Station", vm.TerminalStation("CRU-L1 AMBITIOUS DREAM STATION", _now));
        Assert.Equal("CRU-L1 Ambitious Dream Station", vm.TerminalStation("~~", _now.AddMinutes(5)));
        Assert.Equal("Levski", vm.TerminalStation("", _now.AddMinutes(30))); // the picker's default is Levski's refinery
    }

    [Fact]
    public void The_game_log_marks_a_typed_order_done()
    {
        var vm = Vm();
        vm.NewOrderStation = "Refinement Center - Levski";
        vm.NewOrderContents = "Gold";
        vm.NewOrderTime = "1h";
        vm.AddOrder();

        vm.RefineryCompletedInLog([new RefineryCompletion("Levski", _now.AddMinutes(58))]);
        Assert.Equal("DONE", Assert.Single(vm.OrderRows).LeftText);
        Assert.Single(vm.Notices, n => n.Contains("Refinery order done", StringComparison.Ordinal));
    }

    [Fact]
    public void Reading_the_terminal_is_on_by_default_and_can_be_turned_off_in_settings()
    {
        var settings = new Settings();
        var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
        Assert.True(vm.ReadRefineryTerminal);
        vm.ReadRefineryTerminal = false;
        Assert.False(settings.ReadRefineryTerminal);
    }
}
