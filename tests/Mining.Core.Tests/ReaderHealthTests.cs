using Mining.Core.Health;

namespace Mining.Core.Tests;

public class ReaderHealthTests
{
    private static ReaderHealth WithPanels(int valid, int total)
    {
        var h = new ReaderHealth();
        for (var i = 0; i < total; i++)
            h.RecordPanel(i < valid);
        return h;
    }

    private static ReaderHealth WithPings(int unclear, int total)
    {
        var h = new ReaderHealth();
        for (var i = 0; i < total; i++)
            h.RecordPing(i < unclear);
        return h;
    }

    [Fact]
    public void New_IsGreenWithZeroes()
    {
        Assert.Equal(new HealthSnapshot(0, 0, 0, 0, 0, HealthLevel.Green), new ReaderHealth().Snapshot());
    }

    // ---- Panels ----

    [Theory]
    [InlineData(10, 10, HealthLevel.Green)]
    [InlineData(9, 10, HealthLevel.Green)]
    [InlineData(8, 10, HealthLevel.Amber)]
    [InlineData(6, 10, HealthLevel.Amber)]
    [InlineData(5, 10, HealthLevel.Red)]
    [InlineData(0, 5, HealthLevel.Red)]
    public void Panels_ValidShare_SetsLevel(int valid, int total, HealthLevel expected)
    {
        var s = WithPanels(valid, total).Snapshot();

        Assert.Equal(expected, s.Level);
        Assert.Equal(total, s.PanelsFound);
        Assert.Equal(valid, s.PanelsValid);
    }

    [Fact]
    public void Panels_BelowMinimum_StayGreen()
    {
        Assert.Equal(HealthLevel.Green, WithPanels(0, 4).Snapshot().Level);
    }

    // ---- Pings ----

    [Theory]
    [InlineData(0, 10, HealthLevel.Green)]
    [InlineData(1, 10, HealthLevel.Green)]
    [InlineData(2, 10, HealthLevel.Amber)]
    [InlineData(4, 10, HealthLevel.Amber)]
    [InlineData(5, 10, HealthLevel.Red)]
    public void Pings_UnclearShare_SetsLevel(int unclear, int total, HealthLevel expected)
    {
        var s = WithPings(unclear, total).Snapshot();

        Assert.Equal(expected, s.Level);
        Assert.Equal(total, s.PingsRead);
        Assert.Equal(unclear, s.PingsUnclear);
    }

    [Fact]
    public void Pings_BelowMinimum_StayGreen()
    {
        Assert.Equal(HealthLevel.Green, WithPings(9, 9).Snapshot().Level);
    }

    [Fact]
    public void WorstOfPingsAndPanels_Wins()
    {
        var h = WithPanels(8, 10);
        for (var i = 0; i < 10; i++)
            h.RecordPing(unclear: i < 5);

        Assert.Equal(HealthLevel.Red, h.Snapshot().Level);
    }

    // ---- Latency ----

    [Fact]
    public void MeanLatency_AveragesRecordedTimes()
    {
        var h = new ReaderHealth();
        h.RecordLatency(TimeSpan.FromMilliseconds(20));
        h.RecordLatency(TimeSpan.FromMilliseconds(40));
        h.RecordLatency(TimeSpan.FromMilliseconds(90));

        Assert.Equal(50, h.Snapshot().MeanLatencyMs, 6);
    }

    // ---- HUD-scale ladder ----

    [Fact]
    public void ScaleLadderHits_CountAndKeepTheLatestFactor()
    {
        var h = new ReaderHealth();
        Assert.Equal(0, h.Snapshot().ScaleLadderHits);
        Assert.Equal(1.0, h.Snapshot().ScaleFactor);

        h.RecordScaleLadderHit(0.9);
        h.RecordScaleLadderHit(1.1);

        Assert.Equal(2, h.Snapshot().ScaleLadderHits);
        Assert.Equal(1.1, h.Snapshot().ScaleFactor);
        Assert.Equal(HealthLevel.Green, h.Snapshot().Level);
    }

    // ---- Reader warnings ----

    [Fact]
    public void Warning_IsNullUntilRecordedThenKeepsTheLatest()
    {
        var h = new ReaderHealth();
        Assert.Null(h.Snapshot().Warning);

        h.RecordWarning("digit set incomplete: missing 3,4,9");

        Assert.Equal("digit set incomplete: missing 3,4,9", h.Snapshot().Warning);
    }

    // ---- Each tag once ----

    private static readonly DateTime T0 = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Mining.Core.Reading.PixelRect Tag = new(100, 100, 60, 14);

    [Fact]
    public void ATagReadOnEveryLookCountsOnce()
    {
        var h = new ReaderHealth();
        for (var i = 0; i < 5; i++) h.RecordPingTag(Tag, unclear: true, T0.AddMilliseconds(200 * i));
        Assert.Equal(1, h.Snapshot().PingsRead);
        Assert.Equal(1, h.Snapshot().PingsUnclear);
    }

    [Fact]
    public void ATagThatReadsLaterIsNotUnclear()
    {
        var h = new ReaderHealth();
        h.RecordPingTag(Tag, unclear: true, T0);
        h.RecordPingTag(Tag with { X = 103 }, unclear: false, T0.AddSeconds(1));
        h.RecordPingTag(Tag, unclear: true, T0.AddSeconds(2));
        Assert.Equal(1, h.Snapshot().PingsRead);
        Assert.Equal(0, h.Snapshot().PingsUnclear);
    }

    [Fact]
    public void TagsInDifferentPlacesCountApart()
    {
        var h = new ReaderHealth();
        h.RecordPingTag(Tag, unclear: false, T0);
        h.RecordPingTag(Tag with { Y = 400 }, unclear: true, T0);
        Assert.Equal(2, h.Snapshot().PingsRead);
        Assert.Equal(1, h.Snapshot().PingsUnclear);
    }

    [Fact]
    public void ATagGoneLongerThanTheMemoryCountsAgain()
    {
        var h = new ReaderHealth();
        h.RecordPingTag(Tag, unclear: false, T0);
        h.RecordPingTag(Tag, unclear: false, T0.AddSeconds(ReaderHealth.TagMemorySeconds + 1));
        Assert.Equal(2, h.Snapshot().PingsRead);
    }
}