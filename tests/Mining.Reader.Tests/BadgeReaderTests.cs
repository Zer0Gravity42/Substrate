using Mining.Core.Reading;
using Mining.Reader.Panel;

namespace Mining.Reader.Tests;

/// <summary>The badge: colour first (Easy green, Impossible red), OCR text adds MEDIUM.</summary>
public class BadgeReaderTests
{
    [Theory]
    [InlineData(Badge.Other, "MEDIUM", Badge.Medium)]
    [InlineData(Badge.Other, "medium", Badge.Medium)]
    [InlineData(Badge.Other, "MEDlUM", Badge.Medium)]     // one OCR slip
    [InlineData(Badge.Unknown, "MEDIUM", Badge.Medium)]
    [InlineData(Badge.Other, "MEDIUMS", Badge.Medium)]
    [InlineData(Badge.Other, "MED", Badge.Other)]          // too far from MEDIUM
    [InlineData(Badge.Other, "", Badge.Other)]
    [InlineData(Badge.Other, null, Badge.Other)]
    [InlineData(Badge.Unknown, null, Badge.Unknown)]       // an unread badge stays Unknown
    [InlineData(Badge.Unknown, "EASY", Badge.Unknown)]     // only MEDIUM comes from text
    public void WithText_AddsMediumOnly(Badge colour, string? text, Badge expected) =>
        Assert.Equal(expected, BadgeReader.WithText(colour, text));

    [Theory]
    [InlineData(Badge.Impossible)]
    [InlineData(Badge.Easy)]
    public void WithText_NeverOverridesAColourReadBadge(Badge colour) =>
        Assert.Equal(colour, BadgeReader.WithText(colour, "MEDIUM"));

    [Fact]
    public void Medium_IsANewValue_AfterTheExistingOnes()
    {
        // Appended, so stored or compared values of the old ones do not move.
        Assert.Equal(0, (int)Badge.Unknown);
        Assert.Equal(3, (int)Badge.Other);
        Assert.Equal(4, (int)Badge.Medium);
    }

    [Fact]
    public void Eval_LabelMedium_MatchesBadgeMedium()
    {
        Assert.True(Mining.Reader.Eval.EvalScorer.BadgeMatches("medium", Badge.Medium));
        Assert.False(Mining.Reader.Eval.EvalScorer.BadgeMatches("medium", Badge.Other));
    }
}
