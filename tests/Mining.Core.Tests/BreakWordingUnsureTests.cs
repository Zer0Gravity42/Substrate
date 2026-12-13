using Mining.Core.Loadout;

namespace Mining.Core.Tests;

/// <summary>The words for a rock the two break calculations disagree on: short, plain, and the same wherever they show.</summary>
public class BreakWordingUnsureTests
{
    private static readonly HeadSetup Head = new(new LaserHead("Test head", 1, 0, 3000, 300, 0, 60, 180), []);

    private static BreakPlan UnsurePlan() =>
        Enumerable.Range(1, 600).Select(i => BreakPlanner.Plan(i * 50.0, 50, [Head], null, BreakMode.Solo, true)!)
            .First(p => p.Result.Verdict == BreakVerdict.Unsure);

    [Fact]
    public void The_headline_says_the_two_calculations_disagree()
    {
        Assert.Equal("BORDERLINE: THE LASER MAY BREAK IT", BreakWording.Headline(UnsurePlan(), ["Head 1"]));
    }

    [Fact]
    public void The_explanation_says_why_in_plain_words()
    {
        Assert.Equal("The two checks disagree on this rock. It comes close to the power needed, so it may break.", BreakWording.UnsureExplanation);
    }
}
