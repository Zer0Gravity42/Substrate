using Mining.Core.Loadout;

namespace Mining.Core.Tests;

/// <summary>
/// Which gadget to put on a rock: one per deposit, so one is picked by a fixed order of needs. Breaking it comes first
/// (resistance), then a calmer rock (instability), then more ore kept on the break (cluster).
/// </summary>
public class GadgetAdvisorTests
{
    // A plain head: 3000 power, no resistance factor of its own. On a 50 % rock about 1703 gets through.
    private static readonly HeadSetup Head = new(new LaserHead("Test head", 1, 0, 3000, 300, 0, 60, 180), []);

    // Test figures only, shaped like the game's: resistance, instability, window, rate, cluster in percent.
    private static readonly Gadget[] Gadgets =
    [
        new("BoreMax", 10, -70, 0, 0, 30),
        new("Okunis", 0, 0, 50, 100, -20),
        new("OptiMax", -25, 0, -30, 0, 60),
        new("Sabir", -50, 15, 50, 0, 0),
        new("Stalwart", 0, -35, -30, 50, 30),
        new("Waveshift", 0, -35, 100, -30, 0),
    ];

    private static GadgetAdvice Advise(double mass, double instability = 2) =>
        GadgetAdvisor.Advise(mass, 50, instability, [Head], Gadgets, BreakMode.Solo, countActive: true)!;

    [Fact]
    public void A_rock_the_heads_cannot_hold_needs_the_gadget_that_makes_it_breakable()
    {
        // Drain 1900 against 1703 through: 112 %. Sabir halves the resistance: 78 %.
        var advice = Advise(9_500);

        Assert.Equal(GadgetNeed.Required, advice.Need);
        Assert.Equal("Sabir", advice.Gadget!.Name);
        Assert.Equal(112, advice.HoldWithout!.Value, 0);
        Assert.Equal(78, advice.HoldWith!.Value, 0);
    }

    [Fact]
    public void A_rock_no_gadget_can_bring_into_reach_gets_none()
    {
        var advice = Advise(15_000);

        Assert.Equal(GadgetNeed.None, advice.Need);
        Assert.Null(advice.Gadget);
        Assert.True(advice.Hopeless);
    }

    [Fact]
    public void A_rock_held_near_full_power_by_both_calculations_gets_a_resistance_gadget_recommended()
    {
        // The main model holds it at 90 to 100 % of full power and the cross-check agrees it breaks.
        var (mass, resistance) = (from r in Enumerable.Range(1, 99).Select(i => (double)i)
                                  from m in Enumerable.Range(1, 600).Select(i => i * 50.0)
                                  where BreakPlanner.Plan(m, r, [Head], null, BreakMode.Solo, true) is { Result: { Verdict: BreakVerdict.Yes, HoldPercent: > 90 } }
                                  select (m, r)).FirstOrDefault();
        Assert.NotEqual(0, mass); // a rock both calculations agree breaks at over 90 % must exist for this head
        var advice = GadgetAdvisor.Advise(mass, resistance, 2, [Head], Gadgets, BreakMode.Solo, true)!;

        Assert.Equal(GadgetNeed.Recommended, advice.Need);
    }

    [Fact]
    public void An_8000_kg_rock_the_calculations_disagree_on_is_settled_by_Sabir()
    {
        // 94 % by the main model, but the cross-check says the heads fall short: unsure, and Sabir makes both agree.
        var advice = Advise(8_000);

        Assert.Equal(GadgetNeed.Settles, advice.Need);
        Assert.Equal("Sabir", advice.Gadget!.Name);
    }

    [Fact]
    public void An_easy_unstable_rock_gets_the_gadget_that_calms_it_most()
    {
        var advice = Advise(2_000, instability: 12);

        Assert.Equal(GadgetNeed.Optional, advice.Need);
        Assert.Equal(GadgetGoal.Safer, advice.Goal);
        Assert.Equal("BoreMax", advice.Gadget!.Name);
    }

    [Fact]
    public void An_easy_calm_rock_under_a_narrow_window_laser_gets_the_gadget_that_widens_it_most()
    {
        // A Helix-like head narrows the window by 40 %: 60 % of the rock's own, under the 70 % mark.
        var narrow = new HeadSetup(new LaserHead("Narrow", 1, 0, 3000, 300, 0, 60, 180, WindowPct: -40), []);
        var advice = GadgetAdvisor.Advise(2_000, 50, 2, [narrow], Gadgets, BreakMode.Solo, true)!;

        Assert.Equal(GadgetGoal.Easier, advice.Goal);
        Assert.Equal("Waveshift", advice.Gadget!.Name);
        Assert.Equal("Optional: Waveshift widens the charge window (+100 %), which this laser narrows.", GadgetWording.Line(advice, 50));
    }

    [Fact]
    public void A_module_that_widens_the_window_back_takes_the_laser_out_of_that_case()
    {
        var focus = new MiningModule("Focus III", "passive", 0.95, 0, null, WindowPct: 40);
        var widened = new HeadSetup(new LaserHead("Narrow", 1, 1, 3000, 300, 0, 60, 180, WindowPct: -40), [focus]);
        Assert.Equal(0.84, widened.WindowFactor, 6);
        Assert.Equal(GadgetGoal.Yield, GadgetAdvisor.Advise(2_000, 50, 2, [widened], Gadgets, BreakMode.Solo, true)!.Goal);
    }

    [Fact]
    public void An_easy_calm_rock_gets_the_gadget_that_keeps_the_most_ore()
    {
        var advice = Advise(2_000);

        Assert.Equal(GadgetNeed.Optional, advice.Need);
        Assert.Equal(GadgetGoal.Yield, advice.Goal);
        Assert.Equal("OptiMax", advice.Gadget!.Name);
    }

    // A rock the two break calculations disagree on, found by scanning masses at 50 % resistance with the test head.
    private static IEnumerable<double> UnsureMasses() =>
        Enumerable.Range(1, 600).Select(i => i * 50.0)
            .Where(m => BreakPlanner.Plan(m, 50, [Head], null, BreakMode.Solo, true)?.Result.Verdict == BreakVerdict.Unsure);

    [Fact]
    public void An_unsure_rock_gets_the_gadget_that_makes_both_calculations_agree_it_breaks()
    {
        var masses = UnsureMasses().ToList();
        Assert.NotEmpty(masses); // the scan must find rocks the calculations disagree on, or this test proves nothing

        foreach (var mass in masses)
        {
            var settles = Gadgets.Where(g => g.ResistancePct < 0)
                .Where(g => BreakPlanner.Plan(mass, 50, [Head], g, BreakMode.Solo, true)?.Result.Verdict == BreakVerdict.Yes)
                .Select(g => g.Name).ToList();
            if (settles.Count == 0) continue;

            var advice = Advise(mass);
            Assert.Equal(GadgetNeed.Settles, advice.Need);
            Assert.Contains(advice.Gadget!.Name, settles);
            Assert.Equal(GadgetGoal.Breakable, advice.Goal);
        }
    }

    [Fact]
    public void A_gadget_that_settles_an_unsure_rock_is_named_on_the_pill_and_in_the_line()
    {
        var mass = UnsureMasses().First(m => Gadgets.Any(g => g.ResistancePct < 0
            && BreakPlanner.Plan(m, 50, [Head], g, BreakMode.Solo, true)?.Result.Verdict == BreakVerdict.Yes));
        var advice = Advise(mass);

        Assert.Equal(advice.Gadget!.Name.ToUpperInvariant() + " ADVISED", GadgetWording.Pill(advice));
        Assert.Equal($"{advice.Gadget.Name} advised: the two break calculations disagree on this rock, and with it they agree it breaks.",
            GadgetWording.Line(advice, 50));
    }

    [Fact]
    public void An_easy_rock_still_gets_a_gadget_when_none_keeps_more_ore()
    {
        // No gadget here raises cluster, so the general pick is the one with the most good effects: Waveshift raises the window
        // and lowers instability (two good), Okunis raises the window and the rate (two good, but later in the list).
        Gadget[] noCluster = [new("Waveshift", 0, -35, 100, -30, 0), new("Okunis", 0, 0, 50, 100, 0)];
        var advice = GadgetAdvisor.Advise(2_000, 50, 2, [Head], noCluster, BreakMode.Solo, true)!;

        Assert.Equal(GadgetNeed.Optional, advice.Need);
        Assert.Equal(GadgetGoal.General, advice.Goal);
        Assert.Equal("Waveshift", advice.Gadget!.Name);
        Assert.Equal("Optional: Waveshift helps with mining in general.", GadgetWording.Line(advice, 50));
    }

    [Fact]
    public void Without_gadgets_or_a_rock_there_is_no_advice()
    {
        Assert.Null(GadgetAdvisor.Advise(9_500, 50, 2, [Head], [], BreakMode.Solo, true));
        Assert.Null(GadgetAdvisor.Advise(0, 50, 2, [Head], Gadgets, BreakMode.Solo, true));
    }

    [Fact]
    public void Gadgets_that_only_carry_a_resistance_figure_still_load_and_advise()
    {
        var advice = GadgetAdvisor.Advise(9_500, 50, 2, [Head], [new Gadget("Sabir", -50)], BreakMode.Solo, true)!;
        Assert.Equal(GadgetNeed.Required, advice.Need);
    }

    [Theory]
    [InlineData(9_500, "NEEDS SABIR")]
    [InlineData(8_000, "SABIR ADVISED")]
    public void The_pill_names_a_needed_or_advised_gadget(double mass, string words) =>
        Assert.Equal(words, GadgetWording.Pill(Advise(mass)));

    [Fact]
    public void Optional_advice_stays_off_the_pill() =>
        Assert.Null(GadgetWording.Pill(Advise(2_000)));

    [Fact]
    public void The_scan_page_says_why_in_one_line()
    {
        Assert.Equal("Needs Sabir: resistance 50 → 25 %. Without it the charge can't be held; with it about 78 % laser power holds it.",
            GadgetWording.Line(Advise(9_500), 50));
        Assert.Equal("No gadget can help break this deposit: more laser power is required.", GadgetWording.Line(Advise(15_000), 50));
        Assert.Equal("Optional: BoreMax for a calmer rock, instability 12 → 3.6.", GadgetWording.Line(Advise(2_000, 12), 50, 12));
        Assert.Equal("Optional: OptiMax keeps more ore on the break (+60 %).", GadgetWording.Line(Advise(2_000), 50));
    }
}
