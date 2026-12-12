using Mining.Core.Refining;

namespace Mining.Core.Tests;

/// <summary>What the refinery terminal's fields read as, parsed the way the line model's slips need.</summary>
public class TerminalParseTests
{
    [Theory]
    [InlineData("593", 593)]
    [InlineData(".234", 234)]
    [InlineData("1,234", 1234)]
    [InlineData("5O7", 507)]
    [InlineData("--", -1)]
    [InlineData("", -1)]
    [InlineData("12a4", -1)]
    [InlineData("12345678", -1)]
    public void Counts_drop_edge_marks_and_fix_letters_taken_for_digits(string text, int expected) =>
        Assert.Equal(expected, TerminalParse.ParseCount(text));

    [Theory]
    [InlineData("194.00aUEC", 194.00)]
    [InlineData("1,250.50", 1250.50)]
    [InlineData("26.65 cSCU", 26.65)]
    [InlineData("--", -1)]
    [InlineData("1.2.3", -1)]
    public void Amounts_stop_at_the_unit(string text, double expected) =>
        Assert.Equal(expected, TerminalParse.ParseAmount(text), 3);

    [Theory]
    [InlineData("2513%", 2513)]
    [InlineData("CURRENT CAPACITY 420 %", 420)]
    [InlineData("420", -1)]
    public void Percents_are_the_figure_right_before_the_sign(string text, int expected) =>
        Assert.Equal(expected, TerminalParse.ParsePercent(text));

    [Theory]
    [InlineData("7m 22s", 442)]
    [InlineData("1h 2m 3s", 3723)]
    [InlineData("45s", 45)]
    [InlineData("2d 3h", 183600)]
    [InlineData("3h 32m", 12720)]
    [InlineData("--", -1)]
    [InlineData("7m 22", -1)]
    public void Times_are_numbers_each_followed_by_its_unit(string text, int expected) =>
        Assert.Equal(expected, TerminalParse.ParseTime(text));

    [Theory]
    [InlineData("This refinery has an extreme workload", 3)]
    [InlineData("a heavy workload. A moderate surcharge", 2)]
    [InlineData("A light workload. No surcharge", 0)]
    [InlineData("a moderate workload", 1)]
    [InlineData("nothing here", -1)]
    public void The_workload_word_comes_first(string text, int expected) =>
        Assert.Equal(expected, TerminalParse.WorkloadIn(text));

    [Theory]
    [InlineData("PYROMETRIC CHROMALYSIS", "Pyrometric Chromalysis")]
    [InlineData("PYROMETRIC CHROMAL", "Pyrometric Chromalysis")]
    [InlineData("Dinyx Solventaton", "Dinyx Solventation")]
    [InlineData("Select an option", "")]
    public void Methods_match_as_much_of_the_name_as_was_read(string text, string expected) =>
        Assert.Equal(expected, TerminalParse.MethodIn(text));

    [Theory]
    [InlineData("COPPER (ORE)", "Copper", false)]
    [InlineData("COPPER", "Copper", false)]
    [InlineData("QUANTAINIUM (RAW)", "Quantainium", false)]
    [InlineData("ALUMINUM (ORE)", "Aluminum", false)]
    [InlineData("PRESSURIZED ICE", "Ice", false)]
    [InlineData("RAW ICE", "Ice", false)]
    [InlineData("SILICON", "Silicon", false)]
    [InlineData("TRUCTION PIECES", "Construction Pieces", false)]
    [InlineData("CONSTRUCTION M", "Construction Salvage", false)]
    [InlineData("INERT MATERIALS", "Inert Materials", true)]
    [InlineData("NERT MATERIALS", "Inert Materials", true)]
    [InlineData("WORK ORDER ACCEPTED", "", false)]
    public void Materials_come_back_in_the_catalogue_names(string text, string expected, bool inert)
    {
        Assert.Equal(expected, TerminalParse.MaterialIn(text, out var isInert));
        Assert.Equal(inert, isInert);
    }

    [Theory]
    [InlineData("Copper", 593, true)]
    [InlineData("Copper", 594, false)]
    [InlineData("Tin", 340, true)]
    [InlineData("Ice", 322, true)]
    [InlineData("Construction Salvage", 0, true)]
    public void A_quality_its_ore_does_not_come_in_is_a_misreading(string material, int quality, bool fits) =>
        Assert.Equal(fits, TerminalParse.QualityFits(material, quality));
}
