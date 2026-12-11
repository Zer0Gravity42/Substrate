using Mining.Reader.Panel.Shape;

namespace Mining.Reader.Tests;

public sealed class VolumeMemoryTests
{
    private static readonly TimeSpan T0 = TimeSpan.FromSeconds(100);

    [Fact]
    public void ARockWhoseVolumeReadEarlierGetsItBackWhenAnotherLookCannotRead()
    {
        var m = new VolumeMemory();
        m.Remember(7221, 22, 17.22, 9.72, T0);

        Assert.Equal(9.72, m.Recall(7221, 22, 17.22, T0 + TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void AnotherRockDoesNotGetTheVolume()
    {
        var m = new VolumeMemory();
        m.Remember(7221, 22, 17.22, 9.72, T0);

        Assert.Null(m.Recall(7222, 22, 17.22, T0));
        Assert.Null(m.Recall(7221, 23, 17.22, T0));
        Assert.Null(m.Recall(7221, 22, 17.23, T0));
    }

    [Fact]
    public void AVolumeIsForgottenAfterTheWindow()
    {
        var m = new VolumeMemory();
        m.Remember(7221, 22, 17.22, 9.72, T0);

        Assert.Equal(9.72, m.Recall(7221, 22, 17.22, T0 + VolumeMemory.Window));
        Assert.Null(m.Recall(7221, 22, 17.22, T0 + VolumeMemory.Window + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void ANewReadReplacesTheOldOne()
    {
        var m = new VolumeMemory();
        m.Remember(7221, 22, 17.22, 9.72, T0);
        m.Remember(500, 10, 3.0, 0.51275, T0 + TimeSpan.FromSeconds(1));

        Assert.Null(m.Recall(7221, 22, 17.22, T0 + TimeSpan.FromSeconds(2)));
        Assert.Equal(0.51275, m.Recall(500, 10, 3.0, T0 + TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void NothingIsRememberedWithoutAFullReadAndNothingIsRecalledWithoutThreeFigures()
    {
        var m = new VolumeMemory();
        m.Remember(null, 22, 17.22, 9.72, T0);
        m.Remember(7221, 22, 17.22, null, T0);
        Assert.Null(m.Recall(7221, 22, 17.22, T0));

        m.Remember(7221, 22, 17.22, 9.72, T0);
        Assert.Null(m.Recall(null, 22, 17.22, T0));
        Assert.Null(m.Recall(7221, null, 17.22, T0));
        Assert.Null(m.Recall(7221, 22, null, T0));
    }
}
