using Mining.Core.Analysis;
using Mining.Core.Ores;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

public class PanelTests
{
    private static readonly OreCatalog Catalog = OreCatalog.Default;

    private static readonly PixelRect PanelBounds = new(100, 100, 400, 500);

    private static CompositionRow Row(double percent, string ore, int quality, int index = 0) =>
        new(percent, ore, quality, new PixelRect(110, 300 + index * 30, 380, 24));

    private static PanelReading Panel(double? totalScu, double? massKg, params CompositionRow[] rows) =>
        new(PanelBounds, massKg, 0.0, 0.0, Badge.Easy, new PixelRect(400, 120, 80, 20),
            totalScu, rows, 0.95);

    private static PanelReading RockA() => Panel(13.44, 21832,
        Row(9.39, "BEXALITE (RAW)", 632, 0),
        Row(32.04, "BEXALITE (RAW)", 302, 1),
        Row(2.16, "GOLD (ORE)", 644, 2),
        Row(4.04, "BORASE (ORE)", 584, 3),
        Row(52.35, "INERT MATERIALS", 0, 4));

    private static PanelReading RockB() => Panel(57.65, null,
        Row(9.87, "BEXALITE (RAW)", 597, 0),
        Row(33.75, "BEXALITE (RAW)", 302, 1),
        Row(3.63, "GOLD (ORE)", 553, 2),
        Row(2.66, "BORASE (ORE)", 584, 3),
        Row(50.06, "INERT MATERIALS", 0, 4));

    private static PanelReading WithRows(params CompositionRow[] rows) => Panel(13.44, 21832, rows);

    // ---- Name resolution ----

    [Fact]
    public void ResolvePanelName_NameCutAtThePanelEdge_IsTheOre()
    {
        // The Hyun's panel cuts a long name short: "HEPHAESTANITE (R".
        Assert.Equal("Hephaestanite", Catalog.ResolvePanelName("HEPHAESTANITE (R").Ore?.Name);
    }

    [Fact]
    public void ResolvePanelName_BexaliteRaw_IsBexalite()
    {
        var r = Catalog.ResolvePanelName("BEXALITE (RAW)");
        Assert.NotNull(r.Ore);
        Assert.Equal("Bexalite", r.Ore.Name);
        Assert.False(r.IsInert);
    }

    [Fact]
    public void ResolvePanelName_GoldOre_IsGold()
    {
        var r = Catalog.ResolvePanelName("GOLD (ORE)");
        Assert.Equal("Gold", r.Ore?.Name);
        Assert.False(r.IsInert);
    }

    [Fact]
    public void ResolvePanelName_ToleratesWhitespaceAndCase()
    {
        Assert.Equal("Borase", Catalog.ResolvePanelName("  borase  (ore) ").Ore?.Name);
        Assert.Equal("Gold", Catalog.ResolvePanelName("Gold").Ore?.Name);
    }

    [Fact]
    public void ResolvePanelName_InertMaterials_IsInert()
    {
        var r = Catalog.ResolvePanelName("INERT MATERIALS");
        Assert.Null(r.Ore);
        Assert.True(r.IsInert);
        Assert.True(Catalog.ResolvePanelName("inert materials").IsInert);
    }

    [Theory]
    [InlineData("RAW ICE")]
    [InlineData("raw ice")]
    [InlineData("  Raw  Ice ")]
    public void ResolvePanelName_RawIce_IsIce_ByPanelAlias(string printed)
    {
        var r = Catalog.ResolvePanelName(printed);
        Assert.Equal("Ice", r.Ore?.Name);
        Assert.False(r.IsInert);
        Assert.Equal("Ice", OreCatalog.PanelAliases["RAW ICE"]);
    }

    [Fact]
    public void Validate_RawIceRow_IsValid()
    {
        var v = PanelValidator.Validate(WithRows(
            Row(83.52, "RAW ICE", 0, 0),
            Row(16.48, "INERT MATERIALS", 0, 1)), Catalog);

        Assert.True(v.IsValid, v.Reason);
    }

    [Theory]
    [InlineData("RAW GOLD")]
    [InlineData("RAW")]
    [InlineData("FOO (ORE)")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("(RAW)")]
    public void ResolvePanelName_Unknown_IsNeitherOreNorInert(string printed)
    {
        var r = Catalog.ResolvePanelName(printed);
        Assert.Null(r.Ore);
        Assert.False(r.IsInert);
    }

    // ---- Validation ----

    [Fact]
    public void Validate_RockA_IsValid()
    {
        var v = PanelValidator.Validate(RockA(), Catalog);
        Assert.True(v.IsValid, v.Reason);
        Assert.Null(v.Reason);
    }

    [Fact]
    public void Validate_MassConsistentWithScu_IsValid()
    {
        // 21832 kg over 13.44 SCU is about 1624 kg per SCU, inside the plausible range.
        Assert.True(PanelValidator.MassFitsScu(21832, 13.44));
        Assert.True(PanelValidator.Validate(RockA(), Catalog).IsValid);
    }

    [Fact]
    public void Validate_MassGrosslyInconsistentWithScu_IsInvalidWithMassReason()
    {
        // 34 kg for a rock showing 3,413 SCU: a misread, not a rock.
        var v = PanelValidator.Validate(RockA() with { MassKg = 34, TotalScu = 3413 }, Catalog);

        Assert.False(v.IsValid);
        Assert.Contains("mass", v.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(218, 13.44)]      // 21832 with its last two digits lost
    [InlineData(218320, 13.44)]   // one digit too many
    [InlineData(21832, 1344)]     // the SCU's decimal point lost
    public void MassFitsScu_GrossMisreads_AreRefused(double mass, double scu) =>
        Assert.False(PanelValidator.MassFitsScu(mass, scu));

    [Theory]
    [InlineData(22788, 27.94)]   // Hyun Bexalite rock, about 816 kg per SCU
    [InlineData(1022, 7.15)]     // Hyun ice rock, about 143 kg per SCU
    [InlineData(45817, 27.96)]   // Argo Savrilium rock, about 1639 kg per SCU
    public void MassFitsScu_MeasuredRocks_Pass(double mass, double scu) =>
        Assert.True(PanelValidator.MassFitsScu(mass, scu));

    [Theory]
    [InlineData(2278, 27.94)]    // Hyun Bexalite 22788 with one digit dropped: 82 kg per SCU, inside the band
    [InlineData(4581, 27.96)]    // Argo Savrilium 45817 with one digit dropped: 164 kg per SCU
    [InlineData(10220, 7.15)]    // Hyun ice 1022 with one digit added: 1429 kg per SCU
    public void MassFitsScu_ASingleDigitError_IsNotCaughtForMostRocks(double mass, double scu) =>
        // Documented limit: the bound is a backstop for gross misreads; one-digit errors rely on the two readers agreeing.
        Assert.True(PanelValidator.MassFitsScu(mass, scu));

    [Fact]
    public void Validate_NoMass_SkipsTheMassCheck() =>
        Assert.True(PanelValidator.Validate(RockB(), Catalog).IsValid);

    [Fact]
    public void Validate_RockB_IsValid()
    {
        var v = PanelValidator.Validate(RockB(), Catalog);
        Assert.True(v.IsValid, v.Reason);
    }

    [Fact]
    public void Validate_PercentagesSummingTo80_IsInvalidWithSumReason()
    {
        var v = PanelValidator.Validate(WithRows(
            Row(30, "BEXALITE (RAW)", 302, 0),
            Row(50, "INERT MATERIALS", 0, 1)), Catalog);

        Assert.False(v.IsValid);
        Assert.NotNull(v.Reason);
        Assert.Contains("sum", v.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(99.0)]
    [InlineData(99.5)]
    [InlineData(100.5)]
    [InlineData(101.0)]
    public void Validate_SumWithinOneOf100_IsAccepted(double sum)
    {
        var v = PanelValidator.Validate(WithRows(
            Row(sum - 50, "BEXALITE (RAW)", 302, 0),
            Row(50, "INERT MATERIALS", 0, 1)), Catalog);

        Assert.True(v.IsValid, v.Reason);
    }

    [Theory]
    [InlineData(98.9)]
    [InlineData(101.1)]
    public void Validate_SumJustOutsideTolerance_IsRejected(double sum)
    {
        var v = PanelValidator.Validate(WithRows(
            Row(sum - 50, "BEXALITE (RAW)", 302, 0),
            Row(50, "INERT MATERIALS", 0, 1)), Catalog);

        Assert.False(v.IsValid);
        Assert.Contains("sum", v.Reason!, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(1200)]
    [InlineData(1001)]
    [InlineData(-1)]
    public void Validate_QualityOutOfRange_IsInvalid(int quality)
    {
        var v = PanelValidator.Validate(WithRows(
            Row(50, "BEXALITE (RAW)", quality, 0),
            Row(50, "INERT MATERIALS", 0, 1)), Catalog);

        Assert.False(v.IsValid);
        Assert.Contains("quality", v.Reason!, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public void Validate_QualityAtBounds_IsValid(int quality)
    {
        var v = PanelValidator.Validate(WithRows(
            Row(50, "BEXALITE (RAW)", quality, 0),
            Row(50, "INERT MATERIALS", 0, 1)), Catalog);

        Assert.True(v.IsValid, v.Reason);
    }

    [Fact]
    public void Validate_UnknownOreName_IsInvalid()
    {
        var v = PanelValidator.Validate(WithRows(
            Row(50, "FOO (ORE)", 302, 0),
            Row(50, "INERT MATERIALS", 0, 1)), Catalog);

        Assert.False(v.IsValid);
        Assert.Contains("FOO (ORE)", v.Reason!);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    public void Validate_MissingOrNonPositiveTotalScu_IsInvalid(double? total)
    {
        var p = RockA() with { TotalScu = total };

        var v = PanelValidator.Validate(p, Catalog);

        Assert.False(v.IsValid);
        Assert.NotNull(v.Reason);
    }

    [Fact]
    public void Validate_EmptyRows_IsInvalid()
    {
        var v = PanelValidator.Validate(WithRows(), Catalog);

        Assert.False(v.IsValid);
        Assert.NotNull(v.Reason);
    }

    [Fact]
    public void Validate_NegativePercent_IsInvalid()
    {
        var v = PanelValidator.Validate(WithRows(
            Row(-5, "BEXALITE (RAW)", 302, 0),
            Row(105, "INERT MATERIALS", 0, 1)), Catalog);

        Assert.False(v.IsValid);
    }

    // ---- SCU maths ----

    [Fact]
    public void Summarise_RockA_ScuPerRow()
    {
        var s = ScuCalculator.Summarise(RockA(), Catalog);

        Assert.Equal(new[] { 1.26, 4.31, 0.29, 0.54, 7.04 }, s.Rows.Select(r => r.Scu));
        Assert.Equal(new[] { "Bexalite", "Bexalite", "Gold", "Borase", "Inert" }, s.Rows.Select(r => r.OreName));
        Assert.Equal(new[] { false, false, false, false, true }, s.Rows.Select(r => r.IsInert));
        Assert.Equal(new[] { 632, 302, 644, 584, 0 }, s.Rows.Select(r => r.Quality));
        Assert.Equal(new[] { 9.39, 32.04, 2.16, 4.04, 52.35 }, s.Rows.Select(r => r.Percent));
    }

    [Fact]
    public void Summarise_RockA_RowsKeepTheirBounds()
    {
        var p = RockA();

        var s = ScuCalculator.Summarise(p, Catalog);

        Assert.Equal(p.Rows.Select(r => r.Bounds), s.Rows.Select(r => r.Bounds));
    }

    [Fact]
    public void Summarise_RockA_TopIsLargestNonInertRow_Bexalite431q302()
    {
        var s = ScuCalculator.Summarise(RockA(), Catalog);

        Assert.NotNull(s.Top);
        Assert.Equal("Bexalite", s.Top.OreName);
        Assert.Equal(4.31, s.Top.Scu);
        Assert.Equal(302, s.Top.Quality);
        Assert.False(s.Top.IsInert);
    }

    [Fact]
    public void Summarise_RockB_FirstRowIs569()
    {
        var s = ScuCalculator.Summarise(RockB(), Catalog);

        Assert.Equal(5.69, s.Rows[0].Scu);
        Assert.Equal("Bexalite", s.Top?.OreName);
        Assert.Equal(302, s.Top?.Quality);
    }

    [Fact]
    public void Summarise_OnlyInert_TopIsNull()
    {
        var s = ScuCalculator.Summarise(Panel(10, null, Row(100, "INERT MATERIALS", 0)), Catalog);

        Assert.Single(s.Rows);
        Assert.Null(s.Top);
    }

    [Fact]
    public void Summarise_RoundsMidpointAwayFromZero()
    {
        // 50% of 0.25 = 0.125 exactly in binary -> 0.13 (banker's rounding would give 0.12).
        var s = ScuCalculator.Summarise(Panel(0.25, null,
            Row(50, "GOLD (ORE)", 500, 0),
            Row(50, "INERT MATERIALS", 0, 1)), Catalog);

        Assert.Equal(0.13, s.Rows[0].Scu);
    }
}
