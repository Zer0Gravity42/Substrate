using Mining.App.Overlay;

namespace Mining.App.Tests;

public class ElementLayoutTests
{
    [Fact]
    public void Clamped_OutOfRange_IsPulledToLimits()
    {
        Assert.Equal(new ElementLayout(3.0, 1200, -1200), new ElementLayout(4.0, 5000, -5000).Clamped());
    }

    [Fact]
    public void Clamped_SmallScale_Is075()
    {
        Assert.Equal(new ElementLayout(0.75, 0, 0), new ElementLayout(0.1, 0, 0).Clamped());
    }

    [Fact]
    public void Clamped_InRange_IsUnchanged()
    {
        var layout = new ElementLayout(1.25, -150, 199);

        Assert.Equal(layout, layout.Clamped());
    }

    [Fact]
    public void Clamped_NaNScale_IsDefaultScale()
    {
        Assert.Equal(1.0, new ElementLayout(double.NaN, 0, 0).Clamped().Scale);
    }
}
