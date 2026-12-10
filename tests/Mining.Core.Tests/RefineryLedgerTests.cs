using Mining.Core.Refining;

namespace Mining.Core.Tests;

public class RefineryLedgerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private static RefineryOrder ReadOrder(double cost = 1200) =>
        new("o1", "Levski", "Quantanium, Silicon", 10, Start, TimeSpan.FromMinutes(90))
        {
            Auto = true,
            Method = "Dinyx Solventation",
            Cost = cost,
            Parts = [new RefineryPart("Quantanium", 700, 400, 500), new RefineryPart("Silicon", 310, 66, -1)],
        };

    private static double? Price(string material) => material == "Quantanium" ? 100 : 50;

    [Fact]
    public void A_read_order_gives_one_entry_per_material_with_cost_on_the_first()
    {
        var entries = RefineryLedger.EntriesFor(ReadOrder(), Start.AddMinutes(90), Price);

        Assert.Equal(2, entries.Count);
        Assert.Equal("o1:0", entries[0].Id);
        Assert.Equal("o1:1", entries[1].Id);
        Assert.Equal(1200, entries[0].CostAuec);
        Assert.Null(entries[1].CostAuec);
        Assert.Equal(4.0, entries[0].ScuOut);
        Assert.Equal(5.0, entries[0].ScuIn);
        Assert.Equal(400.0, entries[0].ValueAuec); // 4 SCU out at 100
        Assert.Null(entries[1].ScuIn);             // quantity -1 is unknown
        Assert.Equal(0.66 * 50, entries[1].ValueAuec!.Value, 6);
        Assert.Equal(700, entries[0].Quality);
        Assert.Equal("Dinyx Solventation", entries[0].Method);
        Assert.Equal("Levski", entries[0].Station);
        Assert.Equal(90, entries[0].Minutes);
        Assert.False(entries[0].Typed);
    }

    [Fact]
    public void A_cost_that_is_unknown_is_null()
    {
        var entries = RefineryLedger.EntriesFor(ReadOrder(cost: -1), Start.AddMinutes(90), Price);
        Assert.Null(entries[0].CostAuec);
    }

    [Fact]
    public void A_typed_order_gives_one_entry_marked_typed()
    {
        var typed = new RefineryOrder("t1", "Levski", "Silicon", 12.5, Start, TimeSpan.FromMinutes(30));
        var entries = RefineryLedger.EntriesFor(typed, Start.AddMinutes(30), Price);

        var e = Assert.Single(entries);
        Assert.Equal("t1:0", e.Id);
        Assert.True(e.Typed);
        Assert.Equal("Silicon", e.Material);
        Assert.Null(e.Quality);
        Assert.Equal(12.5, e.ScuIn);
        Assert.Null(e.ScuOut);
        Assert.Null(e.ValueAuec);
    }

    [Fact]
    public void The_day_is_the_utc_day_of_the_finish_time_and_never_a_clock_time()
    {
        var finished = new DateTimeOffset(2026, 12, 9, 23, 30, 0, TimeSpan.FromHours(-5));
        var entries = RefineryLedger.EntriesFor(ReadOrder(), finished, Price);
        Assert.All(entries, e => Assert.Equal("2026-12-10", e.Day));
    }

    [Fact]
    public void Adding_the_same_id_twice_keeps_one_entry()
    {
        var ledger = new RefineryLedger();
        var entry = RefineryLedger.EntriesFor(ReadOrder(), Start, Price)[0];
        Assert.True(ledger.Add(entry));
        Assert.False(ledger.Add(entry));
        Assert.Single(ledger.Entries);
    }

    [Fact]
    public void The_ledger_survives_a_reload()
    {
        var path = Path.Combine(Path.GetTempPath(), "ledger-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var first = new RefineryLedger(path);
            foreach (var e in RefineryLedger.EntriesFor(ReadOrder(), Start, Price)) first.Add(e);

            var second = new RefineryLedger(path);
            second.Load();
            Assert.Equal(first.Entries, second.Entries);
            Assert.Null(second.LoadProblem);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_file_that_could_not_be_read_is_merged_on_the_next_add_and_never_overwritten()
    {
        var path = Path.Combine(Path.GetTempPath(), "ledger-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var entries = RefineryLedger.EntriesFor(ReadOrder(), Start, Price);
            var kept = entries[0];
            var added = entries[0] with { Id = "later:0" };
            new RefineryLedger(path).Add(kept);

            var ledger = new RefineryLedger(path);
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                ledger.Load();
                Assert.NotNull(ledger.LoadProblem);
            }

            Assert.True(ledger.Add(added));

            var check = new RefineryLedger(path);
            check.Load();
            Assert.Contains(kept, check.Entries);
            Assert.Contains(added, check.Entries);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_corrupt_file_is_kept_as_bad_and_loads_empty()
    {
        var path = Path.Combine(Path.GetTempPath(), "ledger-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{");
            var ledger = new RefineryLedger(path);
            ledger.Load();
            Assert.NotNull(ledger.LoadProblem);
            Assert.True(File.Exists(path + ".bad"));
            Assert.Empty(ledger.Entries);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bad");
        }
    }
}
