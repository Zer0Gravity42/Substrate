using Mining.Reader.Panel.Shape;

namespace Mining.Reader.Tests;

public sealed class VolumeLineTests
{
    [Theory]
    [InlineData("512.75m SCU", 512.75, true)]
    [InlineData("COMPOSITION512.75mSCU", 512.75, true)]
    [InlineData("COMPOSITION 512.75m SCU", 512.75, true)]
    [InlineData("8.58 SCU", 8.58, false)]
    [InlineData("COMPOSITION 18.30 SCU", 18.30, false)]
    [InlineData("O.5O SCU", 0.50, false)]
    [InlineData("12,75M", 12.75, true)]
    [InlineData("512.75 m", 512.75, true)]
    public void TheNumberIsFoundAnywhereInTheLine(string line, double value, bool milli)
    {
        var read = VolumeLine.In(line);
        Assert.NotNull(read);
        Assert.Equal(value, read!.Value.Number, 3);
        Assert.Equal(milli, read.Value.Milli);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("COMPOSITION SCU")]
    [InlineData("1234.56 SCU")]
    [InlineData("4159 SCU")]
    public void ALineWithoutAVolumeReadsNothing(string? line) => Assert.Null(VolumeLine.In(line));

    // 512.75 mSCU is 0.51275 SCU, so a 640 kg rock is 1248 kg a SCU: it fits.
    [Fact]
    public void ALineShowingMilliTakesOverAShapeReadThatCannotSeeTheUnit()
    {
        var chosen = VolumeLine.Choose(shape: 12.75, line: VolumeLine.In("512.75m SCU"), massKg: 640);
        Assert.Equal(0.51275, chosen!.Value, 5);
    }

    [Fact]
    public void ALineFillsAVolumeTheShapesDidNotRead()
    {
        Assert.Equal(8.58, VolumeLine.Choose(null, VolumeLine.In("8.58 SCU"), 5000)!.Value, 5);
    }

    [Fact]
    public void ALineThatLostTheUnitIsRepairedWhenOnlyMilliFitsTheMass()
    {
        // 640 kg over 512.75 SCU is 1.2 kg a SCU: not a rock. Over 0.51275 SCU it is 1248.
        Assert.Equal(0.51275, VolumeLine.Choose(null, VolumeLine.In("512.75 SCU"), 640)!.Value, 5);
    }

    [Fact]
    public void AgreeingReadsKeepTheShapeValue() =>
        Assert.Equal(8.58, VolumeLine.Choose(8.58, VolumeLine.In("8.58 SCU"), 5000));

    [Fact]
    public void TheShapeValueStandsWhenTheLineDiffersAndItFitsTheMass() =>
        Assert.Equal(8.58, VolumeLine.Choose(8.58, VolumeLine.In("6.58 SCU"), 5000));

    [Fact]
    public void TheLineStandsWhenTheShapeValueCannotFitTheMass() =>
        Assert.Equal(8.58, VolumeLine.Choose(88.58, VolumeLine.In("8.58 SCU"), 2000));

    [Fact]
    public void ANoisyMilliMarkOnAGoodShapeReadDoesNotChangeIt() =>
        // 0.00858 SCU would put 5000 kg at 580,000 kg a SCU: the line's m cannot be right.
        Assert.Equal(8.58, VolumeLine.Choose(8.58, VolumeLine.In("8.58m SCU"), 5000));

    [Fact]
    public void NoLineLeavesTheShapeValueAlone() => Assert.Equal(8.58, VolumeLine.Choose(8.58, null, 5000));

    [Fact]
    public void NothingFittingReturnsTheShapeValue() => Assert.Equal(99.0, VolumeLine.Choose(99.0, VolumeLine.In("1.00 SCU"), 20));
}
