using Mining.Reader.Panel.Shape;

namespace Mining.Reader.Tests;

public sealed class SettledFigureTests
{
    private static ShapeRow Sure(string text) => new() { Text = text, Placed = true, Read = true, Worst = 0.9f };

    [Fact]
    public void A_figure_the_two_readers_could_not_settle_is_not_sure_however_sure_the_shapes_were()
    {
        var settled = ShapePanelReader.Settled(Sure("0"), null);
        Assert.False(settled.Read);
        Assert.Equal("0", settled.Text);
    }

    [Fact]
    public void A_figure_settled_on_the_shapes_own_text_is_the_shapes_reading()
    {
        var sure = Sure("588");
        Assert.Same(sure, ShapePanelReader.Settled(sure, "588"));
    }

    [Fact]
    public void A_figure_settled_on_another_text_is_sure_of_that_text()
    {
        var settled = ShapePanelReader.Settled(Sure("508"), "588");
        Assert.True(settled.Read);
        Assert.Equal("588", settled.Text);
    }

    [Fact]
    public void A_figure_the_line_model_read_is_sure_and_carries_a_clear_likeness_for_each_numeral()
    {
        var figure = ShapePanelReader.LineFigure("2169");
        Assert.True(figure.Read);
        Assert.Equal("2169", figure.Text);
        Assert.Equal([2, 1, 6, 9], figure.Likeness.Select(l => Array.IndexOf(l, l.Max())).ToArray());
    }
}
