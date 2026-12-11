using Mining.Reader.Panel.Shape;

namespace Mining.Reader.Tests;

public sealed class RowAgreementTests
{
    [Theory]
    [InlineData("62.80% TORITE(ORE) 262", "62.80%", "262")]
    [InlineData("4.88%AGRICIUM(ORE) 588", "4.88%", "588")]
    [InlineData("34.31% TORITE(ORE)-262", "34.31%", "262")]
    [InlineData("1.36% AGRICIUM (ORE) 588.", "1.36%", "588")]
    [InlineData("54.01% INERT MATERIALS", "54.01%", null)]
    [InlineData("TORITE(ORE)", null, null)]
    [InlineData("", null, null)]
    public void A_whole_line_splits_into_its_share_and_quality(string line, string? share, string? quality)
    {
        var (s, q) = RowAgreement.Split(line);
        Assert.Equal(share, s);
        Assert.Equal(quality, q);
    }

    [Fact]
    public void Two_readers_that_agree_keep_the_figure() =>
        Assert.Equal("588", RowAgreement.Pick("588", true, "588", FigureFormat.Whole));

    [Theory]
    [InlineData("508", "588", "588")]
    [InlineData("500", "528", "528")]
    [InlineData("11.00%", "11.66%", "11.66%")]
    [InlineData("89.43%", "09.43%", "89.43%")]
    [InlineData("8.29%", "0.29%", "8.29%")]
    public void A_zero_gives_way_to_the_other_readers_numeral(string shape, string line, string expected)
    {
        var format = shape.EndsWith('%') ? FigureFormat.PercentTwoPlaces : FigureFormat.Whole;
        Assert.Equal(expected, RowAgreement.Pick(shape, true, line, format));
    }

    [Theory]
    [InlineData("348", "346", "346")]
    [InlineData("88", "588", "588")]
    [InlineData("1", "671", "671")]
    public void Otherwise_the_line_model_is_taken(string shape, string line, string expected) =>
        Assert.Equal(expected, RowAgreement.Pick(shape, true, line, FigureFormat.Whole));

    [Fact]
    public void An_unsure_shape_reading_is_settled_by_the_line_model() =>
        Assert.Equal("262", RowAgreement.Pick("262", false, "262", FigureFormat.Whole));

    [Fact]
    public void A_shape_reading_with_no_line_reading_counts_only_when_sure()
    {
        Assert.Equal("588", RowAgreement.Pick("588", true, null, FigureFormat.Whole));
        Assert.Null(RowAgreement.Pick("588", false, null, FigureFormat.Whole));
    }

    [Fact]
    public void A_line_reading_that_is_no_quality_leaves_only_a_sure_shape_reading_of_its_length()
    {
        Assert.Equal("860", RowAgreement.Pick("860", true, "060", FigureFormat.Whole));
        Assert.Null(RowAgreement.Pick("0", true, "3100", FigureFormat.Whole));
        Assert.Null(RowAgreement.Pick("", false, "3100", FigureFormat.Whole));
    }

    [Theory]
    [InlineData("72.25% RAW OURATITE 310", "RAW OURATITE")]
    [InlineData("54.01% INERT MATERIALS@", "INERT MATERIALS")]
    [InlineData("TORITE(ORE)-262", "TORITE(ORE)")]
    [InlineData("% RAW OURATITE 3", "RAW OURATITE")]
    [InlineData("12.00% 345", null)]
    public void A_whole_line_gives_its_name_without_the_figures(string line, string? name) =>
        Assert.Equal(name, RowAgreement.NamePart(line));

    [Fact]
    public void A_share_that_is_not_two_places_is_not_used() =>
        Assert.Null(RowAgreement.Pick("", false, "4.8%", FigureFormat.PercentTwoPlaces));

    [Fact]
    public void Shares_that_do_not_add_to_100_take_the_other_readers_figure_when_that_makes_them_add_up()
    {
        // the line model's 48.58 against the shapes' 46.58: only the shapes' figure makes the list whole
        var shares = RowAgreement.Balance([("46.58%", "48.58%", "48.58%"), ("53.41%", "53.41%", "53.41%")]);
        Assert.Equal(["46.58%", "53.41%"], shares);
    }

    [Fact]
    public void Shares_that_add_up_are_left_alone()
    {
        var shares = RowAgreement.Balance([("62.00%", "62.80%", "62.80%"), ("37.20%", "37.20%", "37.20%")]);
        Assert.Equal(["62.80%", "37.20%"], shares);
    }

    [Fact]
    public void A_zero_both_readers_saw_is_made_the_6_8_or_9_that_makes_the_shares_add_up() =>
        Assert.Equal(["10.49%", "62.80%", "26.69%"], RowAgreement.FillZero(["10.49%", "62.00%", "26.69%"]));

    [Fact]
    public void No_zero_is_filled_when_no_numeral_makes_the_shares_add_up() =>
        Assert.Null(RowAgreement.FillZero(["0.29%", "91.38%"]));

    [Fact]
    public void No_zero_is_filled_when_two_could_be_the_one() =>
        Assert.Null(RowAgreement.FillZero(["10.00%", "50.00%", "39.20%"]));

    [Fact]
    public void Shares_that_add_up_need_no_zero_filled() =>
        Assert.Null(RowAgreement.FillZero(["62.80%", "37.20%"]));

    [Theory]
    [InlineData(new[] { "62.80%", "37.20%" }, true)]
    [InlineData(new[] { "33.33%", "33.33%", "33.33%" }, true)]
    [InlineData(new[] { "0.29%", "91.38%" }, false)]
    public void Shares_add_up_to_100_within_the_rounding_of_each(string[] shares, bool whole) =>
        Assert.Equal(whole, RowAgreement.AddsUp(shares));

    [Fact]
    public void Shares_are_left_as_chosen_when_no_single_change_makes_them_add_up()
    {
        var shares = RowAgreement.Balance([("10.40%", "10.49%", "10.49%"), ("3.40%", "3.46%", "3.46%")]);
        Assert.Equal(["10.49%", "3.46%"], shares);
    }

    [Theory]
    [InlineData("TORITE", "TORITE (ORE)", "TORITE (ORE)")]
    [InlineData("ASLARITE", "ASLARITE (RAW)", "ASLARITE (RAW)")]
    [InlineData("TORITE (ORE)", "TORITE", "TORITE (ORE)")]
    [InlineData("TORITE", "COPPER (ORE)", "TORITE")]
    [InlineData("TORITE", null, "TORITE")]
    public void A_bare_name_takes_the_tag_the_whole_line_shows_for_the_same_ore(string name, string? lineName, string expected) =>
        Assert.Equal(expected, RowAgreement.Tagged(name, lineName));

    [Theory]
    [InlineData("2169", "2169")]
    [InlineData(" 3090.", "3090")]
    [InlineData("21 69", null)]
    [InlineData("MASS 2169", null)]
    [InlineData("0217", null)]
    [InlineData("", null)]
    public void A_mass_box_read_by_the_line_model_gives_one_whole_number(string line, string? expected) =>
        Assert.Equal(expected, RowAgreement.WholeFigure(line));
}
