using Mining.Reader.Panel;
using Mining.Reader.Panel.Shape;

namespace Mining.Reader.Tests;

/// <summary>
/// The line model's text when the HUD's colon, point or spaces are lost in reading ("MASS9079", "334%", "3229SCU",
/// "4.41% RAWSILICON510"). The printed layout fixes where a point and a colon go, so each has one reading.
/// </summary>
public class PanelRunTextTests
{
    [Theory]
    [InlineData("MASS9079", "MASS", "9079")]
    [InlineData("RESISTANCEO%", "RES", "O%")]
    [InlineData("INSTABILTY36.84", "INST", "36.84")]
    [InlineData("MASS 2614", "MASS", null)]           // a space is a separate field: still needs a colon
    [InlineData("MASSXXXXXXXXXXXX1", "MASS", null)]   // the label word is too long to be a label
    public void A_label_whose_colon_was_lost_takes_the_figure_run_on_it(string line, string prefix, string? want) =>
        Assert.Equal(want, LineRows.LabelledFigure(line, prefix));

    [Theory]
    [InlineData("334%", 3.34)]
    [InlineData("4159%", 41.59)]
    [InlineData("441%", 4.41)]
    [InlineData("9.82%", 9.82)]
    public void A_share_read_without_its_point_has_two_places(string text, double want) =>
        Assert.Equal(want, LineFigures.Share(text)!.Value, 6);

    [Theory]
    [InlineData("3229SCU", 32.29)]
    [InlineData("1000SCU", 10.0)]
    [InlineData("8.58 SCU", 8.58)]
    public void A_volume_read_without_its_point_has_two_places(string text, double want) =>
        Assert.Equal(want, LineFigures.Volume(text)!.Value, 6);

    [Fact]
    public void A_composition_label_and_its_volume_in_one_field_are_both_found()
    {
        var (label, after) = LineRows.CompositionText(["COMPOSITION3229SCU"]);
        Assert.True(label);
        Assert.Equal(32.29, LineFigures.Volume(after)!.Value, 6);
    }

    [Fact]
    public void A_rock_row_read_as_one_field_splits_into_share_name_and_quality()
    {
        var vocabulary = new Dictionary<string, string> { ["RAWSILICON"] = "RAW SILICON", ["QUARTZ(RAW)"] = "QUARTZ (RAW)", ["INERTMATERIALS"] = "INERT MATERIALS" };

        Assert.True(LineRows.TrySingleFieldRow("4.41% RAWSILICON510", vocabulary, out var p1, out var n1, out var q1));
        Assert.Equal((4.41, "RAW SILICON", 510), (p1, n1, q1));

        Assert.True(LineRows.TrySingleFieldRow("4159% INERTMATERIALSO", vocabulary, out var p2, out var n2, out var q2));
        Assert.Equal((41.59, "INERT MATERIALS", 0), (p2, n2, q2));

        Assert.True(LineRows.TrySingleFieldRow("10.54% QUARTZ(RAW)641", vocabulary, out _, out var n3, out var q3));
        Assert.Equal(("QUARTZ (RAW)", 641), (n3, q3));
    }

    [Fact]
    public void A_single_field_that_names_no_printed_ore_is_not_a_row()
    {
        var vocabulary = new Dictionary<string, string> { ["RAWSILICON"] = "RAW SILICON" };
        Assert.False(LineRows.TrySingleFieldRow("4.41% BOGUSNAME510", vocabulary, out _, out _, out _));
    }
}
