using Mining.Core.Refining;

namespace Mining.Core.Tests;

public class RefineryOrderTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 20, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("1h 23m", 83 * 60)]
    [InlineData("2d 4h 13m", (2 * 24 * 60 + 4 * 60 + 13) * 60)]
    [InlineData("1h 05m 30s", 3930)]
    [InlineData("45m", 2700)]
    [InlineData("45 min", 2700)]
    [InlineData("1:23", 83 * 60)]
    [InlineData("1:23:45", 83 * 60 + 45)]
    [InlineData("90", 5400)]
    [InlineData("30s", 30)]
    public void Terminal_and_typed_times_are_read(string text, int seconds)
    {
        Assert.True(RefineryTime.TryParse(text, out var time));
        Assert.Equal(TimeSpan.FromSeconds(seconds), time);
    }

    [Theory]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("0m")]
    [InlineData("1:75")]
    [InlineData("30d")]
    public void Nonsense_times_are_refused(string text) => Assert.False(RefineryTime.TryParse(text, out _));

    [Theory]
    [InlineData(2 * 86400 + 4 * 3600 + 100, "2d 4h")]
    [InlineData(3930, "1h 05m")]
    [InlineData(750, "12m 30s")]
    [InlineData(40, "40s")]
    [InlineData(0, "0s")]
    public void Times_are_shown_short(int seconds, string text) => Assert.Equal(text, RefineryTime.Format(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void An_order_is_done_once_its_time_has_passed()
    {
        var order = new RefineryOrder("a", "ARC-L1", "Quantainium", 32, T0, TimeSpan.FromHours(2));
        Assert.False(order.IsDone(T0.AddHours(1)));
        Assert.Equal(TimeSpan.FromHours(1), order.Left(T0.AddHours(1)));
        Assert.True(order.IsDone(T0.AddHours(2)));
        Assert.Equal(TimeSpan.Zero, order.Left(T0.AddHours(3)));
    }

    [Fact]
    public void The_book_counts_done_orders_lists_soonest_first_and_keeps_them_in_a_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "refinery-book-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "refinery-orders.json");
        try
        {
            var book = new RefineryBook(path);
            book.Add("ARC-L1", "Quantainium", 32, T0, TimeSpan.FromHours(5));
            var soon = book.Add("CRU-L1", "Taranite, Bexalite", 12.5, T0, TimeSpan.FromHours(1));
            Assert.Equal(soon.Id, book.Orders[0].Id);
            Assert.Equal(0, book.DoneCount(T0.AddMinutes(30)));
            Assert.Equal(1, book.DoneCount(T0.AddHours(2)));

            var again = new RefineryBook(path);
            again.Load();
            Assert.Null(again.LoadProblem);
            Assert.Equal(2, again.Orders.Count);
            Assert.Equal(12.5, again.Orders[0].Scu);
            Assert.Equal(TimeSpan.FromHours(1), again.Orders[0].Duration);

            Assert.True(again.Remove(soon.Id));
            var third = new RefineryBook(path);
            third.Load();
            Assert.Single(third.Orders);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void A_corrupt_orders_file_gives_an_empty_book_and_is_set_aside()
    {
        var dir = Path.Combine(Path.GetTempPath(), "refinery-book-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "refinery-orders.json");
        try
        {
            File.WriteAllText(path, "{ not json");
            var book = new RefineryBook(path);
            book.Load();
            Assert.Empty(book.Orders);
            Assert.NotNull(book.LoadProblem);
            Assert.True(File.Exists(path + ".bad"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void A_book_without_a_path_lives_in_memory()
    {
        var book = new RefineryBook();
        book.Add("ARC-L1", "Gold", 4, T0, TimeSpan.FromMinutes(10));
        book.Load();
        Assert.Empty(book.Orders);
    }
}
