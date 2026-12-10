using Mining.Reader.Panel.Shape;
using Xunit;

namespace Mining.Reader.Tests;

/// <summary>
/// The rock list's inert line always shows quality 0, so its quality is not read: a lone 0 is the hardest figure to place
/// and failing it refused whole panels (8 of 22 frames from a 2560x1600 tester, 2026-12-09).
/// </summary>
public class InertRowTests
{
    private static ShapeRow Read(string text) => new() { Text = text, Placed = true, Read = true, Worst = 0.9f };
    private static ShapeRow Unplaced(string text) => new() { Text = text, Placed = false, Read = false, Worst = 0.4f };

    [Fact]
    public void The_inert_line_gets_quality_0_even_when_its_quality_was_not_placed()
    {
        var why = ShapePanelReader.RowProblem(Read("47.87%"), Unplaced("0?"), "INERT MATERIALS", null, out var quality);
        Assert.Null(why);
        Assert.Equal(0, quality);
    }

    [Fact]
    public void The_inert_line_gets_quality_0_even_when_its_quality_read_as_another_number()
    {
        var why = ShapePanelReader.RowProblem(Read("47.87%"), Read("8"), "INERT MATERIALS", null, out var quality);
        Assert.Null(why);
        Assert.Equal(0, quality);
    }

    [Fact]
    public void An_ore_line_still_needs_its_quality_read()
    {
        var why = ShapePanelReader.RowProblem(Read("12.64%"), Unplaced("51?"), "LARANITE (RAW)", null, out _);
        Assert.Equal("quality '51?' not placed", why);
    }

    [Fact]
    public void An_ore_line_keeps_the_quality_it_read()
    {
        var why = ShapePanelReader.RowProblem(Read("12.64%"), Read("510"), "LARANITE (RAW)", null, out var quality);
        Assert.Null(why);
        Assert.Equal(510, quality);
    }

    [Fact]
    public void The_inert_line_still_needs_its_share_read()
    {
        var why = ShapePanelReader.RowProblem(Unplaced("47.8?"), Read("0"), "INERT MATERIALS", null, out _);
        Assert.Equal("share '47.8?' not placed", why);
    }
}
