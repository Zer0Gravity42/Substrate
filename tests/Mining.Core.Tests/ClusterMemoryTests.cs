using Mining.Core.Career;

namespace Mining.Core.Tests;

public class ClusterMemoryTests
{
    private static readonly DateTime T = new(2026, 12, 9, 20, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Same_number_same_place_within_30_minutes_counts_once()
    {
        var m = new ClusterMemory();
        Assert.True(m.Add(12680, "Yela", T));
        Assert.False(m.Add(12680, "Yela", T.AddMinutes(29)));
    }

    [Fact]
    public void Seeing_it_again_keeps_it_remembered()
    {
        var m = new ClusterMemory();
        Assert.True(m.Add(12680, "Yela", T));
        Assert.False(m.Add(12680, "Yela", T.AddMinutes(20)));
        Assert.False(m.Add(12680, "Yela", T.AddMinutes(45)));
    }

    [Fact]
    public void Same_number_after_30_minutes_away_counts_again()
    {
        var m = new ClusterMemory();
        Assert.True(m.Add(12680, "Yela", T));
        Assert.True(m.Add(12680, "Yela", T.AddMinutes(31)));
    }

    [Fact]
    public void Same_number_at_a_new_place_counts_again()
    {
        var m = new ClusterMemory();
        Assert.True(m.Add(12680, "Yela", T));
        Assert.True(m.Add(12680, "Aberdeen", T.AddMinutes(1)));
    }

    [Fact]
    public void A_missing_place_uses_a_10_minute_window()
    {
        var m = new ClusterMemory();
        Assert.True(m.Add(12680, null, T));
        Assert.False(m.Add(12680, null, T.AddMinutes(9)));
        Assert.True(m.Add(12680, null, T.AddMinutes(20)));
    }
}
