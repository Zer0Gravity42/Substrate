using Mining.Reader.Panel.Shape;

namespace Mining.Reader.Tests;

public sealed class RowInkBarTests
{
    private static List<int> List(int ground, int text, int textShare)
    {
        var v = new List<int>();
        for (var i = 0; i < 1000; i++) v.Add(i % 100 < textShare ? text : ground);
        return v;
    }

    [Fact]
    public void Bright_orange_lettering_keeps_the_usual_bar() =>
        Assert.Equal(ShapePanelReader.RowInkLift, ShapePanelReader.RowInkBar(List(20, 200, 10)));

    [Fact]
    public void Dim_lettering_at_a_small_size_lowers_the_bar_to_halfway_between_ground_and_text() =>
        Assert.Equal(50, ShapePanelReader.RowInkBar(List(25, 75, 10)));

    [Fact]
    public void A_list_with_no_lettering_does_not_drop_the_bar_below_its_floor() =>
        Assert.Equal(ShapePanelReader.RowInkFloor, ShapePanelReader.RowInkBar(List(25, 30, 10)));

    [Fact]
    public void Lettering_over_orange_sand_raises_the_bar_above_the_usual() =>
        Assert.Equal(140, ShapePanelReader.RowInkBar(List(100, 180, 10)));

    [Fact]
    public void An_empty_list_box_keeps_the_usual_bar() =>
        Assert.Equal(ShapePanelReader.RowInkLift, ShapePanelReader.RowInkBar([]));
}
