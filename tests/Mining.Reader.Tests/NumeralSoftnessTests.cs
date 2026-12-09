using Mining.Reader.Panel.Shape;
using Xunit;

namespace Mining.Reader.Tests;

public class NumeralSoftnessTests
{
    [Theory]
    [InlineData(1.0, 0.0)]
    [InlineData(1.1, 0.0)]
    [InlineData(1.35, 0.75)]
    [InlineData(1.5, 0.808)]
    [InlineData(2.0, 1.0)]
    [InlineData(3.0, 1.0)]
    public void The_softness_follows_how_far_the_frame_was_enlarged(double factor, double sigma) =>
        Assert.Equal(sigma, NumeralShapes.SoftnessFor(factor), 3);

    [Fact]
    public void A_frame_that_was_shrunk_is_not_softened() => Assert.Equal(0, NumeralShapes.SoftnessFor(0.5));

    private static NumeralShapes Numerals()
    {
        // each numeral a one-pixel dot at a different place in the 9 x 15 cell
        var shapes = new List<GreyPlane?>();
        for (var k = 0; k < 11; k++)
        {
            var w = k == 10 ? NumeralShapes.PctW : NumeralShapes.CellW;
            var p = new GreyPlane(w, NumeralShapes.CellH);
            p.Data[(k + 2) * w + 4] = 200;
            shapes.Add(p);
        }
        return new NumeralShapes("test", shapes, Enumerable.Repeat(1, 11).ToList());
    }

    [Fact]
    public void No_softening_is_the_numerals_themselves()
    {
        var n = Numerals();
        Assert.Same(n, n.Blurred(0));
    }

    [Fact]
    public void Softening_spreads_a_dot_over_its_neighbours_and_keeps_the_total()
    {
        var n = Numerals();
        var soft = n.Blurred(1.0);
        Assert.NotSame(n, soft);
        var before = n.Shapes[0]!;
        var after = soft.Shapes[0]!;
        Assert.True(after[4, 2] < before[4, 2]);
        Assert.True(after[5, 2] > 0 && after[4, 3] > 0);
        Assert.Equal(before.Data.Sum(), after.Data.Sum(), 0.01 * before.Data.Sum());
    }

    [Fact]
    public void The_same_softening_is_made_once()
    {
        var n = Numerals();
        Assert.Same(n.Blurred(0.8), n.Blurred(0.8));
    }
}
