using Mining.Core.Ores;
using Mining.Core.Overlay;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

public class TagDeciderTests
{
    private static readonly OreCatalog Catalog = OreCatalog.Default;
    private static readonly PixelRect Box = new(0, 0, 50, 20);

    // Plain HashSets use the default (case-sensitive) comparer, as after JSON loading.
    private static HashSet<string> Targets(params string[] names) => new(names);

    private static PingResult Interpret(PingReadKind kind, int? number = null, string? raw = null) =>
        PingInterpreter.Interpret(new PingReading(kind, Box, number, raw), Catalog);

    // Made-up ores whose numbers overlap: 200 is Alpha x2 and Beta x1. The real catalog has no overlap under the cluster limits.
    private static readonly OreCatalog Ambiguous = OreCatalog.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
        """{ "maxRocks": 12, "ores": [ { "name": "Alpha", "signature": 100 }, { "name": "Beta", "signature": 200 } ] }""")));

    private static PingResult InterpretAmbiguous(int number) =>
        PingInterpreter.Interpret(new PingReading(PingReadKind.Number, Box, number, number.ToString()), Ambiguous);

    [Fact]
    public void MatchWithoutTargets_IsResource()
    {
        var view = TagDecider.Decide(Interpret(PingReadKind.Number, 3200), Targets());

        Assert.Equal(new TagView(TagKind.Resource, "Savrilium"), view);
    }

    [Fact]
    public void MatchOnTarget_IsTarget()
    {
        var view = TagDecider.Decide(Interpret(PingReadKind.Number, 3200), Targets("Savrilium"));

        Assert.Equal(new TagView(TagKind.Target, "Savrilium"), view);
    }

    [Fact]
    public void MatchOnTarget_ComparesNamesCaseInsensitively()
    {
        var view = TagDecider.Decide(Interpret(PingReadKind.Number, 3200), Targets("SAVRILIUM"));

        Assert.Equal(new TagView(TagKind.Target, "Savrilium"), view);
    }

    [Fact]
    public void MatchOnOtherTarget_IsResource()
    {
        var view = TagDecider.Decide(Interpret(PingReadKind.Number, 3200), Targets("Aslarite"));

        Assert.Equal(new TagView(TagKind.Resource, "Savrilium"), view);
    }

    [Fact]
    public void ComplexWithoutTargets_IsComplex()
    {
        var view = TagDecider.Decide(InterpretAmbiguous(200), Targets());

        Assert.Equal(new TagView(TagKind.Complex, "Complex"), view);
    }

    [Fact]
    public void ComplexContainingTarget_IsComplexTarget()
    {
        var view = TagDecider.Decide(InterpretAmbiguous(200), Targets("Beta"));

        Assert.Equal(new TagView(TagKind.ComplexTarget, "Complex"), view);
    }

    [Fact]
    public void ComplexContainingTarget_ComparesNamesCaseInsensitively()
    {
        var view = TagDecider.Decide(InterpretAmbiguous(200), Targets("beta"));

        Assert.Equal(new TagView(TagKind.ComplexTarget, "Complex"), view);
    }

    [Fact]
    public void Salvage_IsSalvageTag()
    {
        var view = TagDecider.Decide(Interpret(PingReadKind.Number, 2000), Targets("Savrilium"));

        Assert.Equal(new TagView(TagKind.Salvage, "Salvage"), view);
    }

    [Fact]
    public void A_ground_number_that_fits_several_kinds_is_a_grey_tag_naming_them()
    {
        // 12,000 is ROC x3, hand x4 and salvage x6; the number cannot say which, and it is never a target.
        var view = TagDecider.Decide(Interpret(PingReadKind.Number, 12000), Targets("Savrilium"));

        Assert.Equal(new TagView(TagKind.Salvage, "ROC / Hand / Salvage"), view);
    }

    [Fact]
    public void A_ground_number_that_fits_one_kind_shows_its_count()
    {
        var view = TagDecider.Decide(Interpret(PingReadKind.Number, 3000), Targets());

        Assert.Equal(new TagView(TagKind.Salvage, "Hand ×1"), view);
    }

    [Fact]
    public void A_cluster_past_the_rarity_limit_is_no_match_not_ore()
    {
        // Savrilium x3 would be 9,600; a Legendary cluster holds two rocks.
        var view = TagDecider.Decide(Interpret(PingReadKind.Number, 9600), Targets("Savrilium"));

        Assert.Equal(new TagView(TagKind.NoMatch, "No match"), view);
    }

    [Fact]
    public void ComplexNotContainingTarget_IsComplex()
    {
        var view = TagDecider.Decide(InterpretAmbiguous(200), Targets("Gamma"));

        Assert.Equal(new TagView(TagKind.Complex, "Complex"), view);
    }

    [Fact]
    public void Unclear_IsUnsure()
    {
        var view = TagDecider.Decide(Interpret(PingReadKind.Unclear, raw: "3?00"), Targets());

        Assert.Equal(new TagView(TagKind.Unsure, "Reading…"), view);
    }

    [Fact]
    public void NoMatch_IsNoMatch()
    {
        var view = TagDecider.Decide(Interpret(PingReadKind.Number, 20100), Targets());

        Assert.Equal(new TagView(TagKind.NoMatch, "No match"), view);
    }

    // A ship group's numbers are ignored: whatever number the reading carries (none, a valid ore
    // signature, a target's signature or garbage) and whatever the targets, the tag is the grey Ship label.
    [Theory]
    [InlineData(null)]
    [InlineData(3200)]
    [InlineData(4048)]
    [InlineData(24000)]
    [InlineData(20100)]
    public void Ship_IsShipLabel_WhateverItsNumberAndTargets(int? number)
    {
        Assert.Equal(new TagView(TagKind.Ship, "Ship"), TagDecider.Decide(Interpret(PingReadKind.Ship, number), Targets()));
        Assert.Equal(new TagView(TagKind.Ship, "Ship"), TagDecider.Decide(Interpret(PingReadKind.Ship, number), Targets("Savrilium")));
        Assert.Equal(new TagView(TagKind.Ship, "Ship"), TagDecider.Decide(Interpret(PingReadKind.Ship, number), Targets("Savrilium", "Iron", "Gold")));
    }
}
