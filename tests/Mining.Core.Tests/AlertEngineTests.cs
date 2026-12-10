using Mining.Core.Alerts;
using Mining.Core.Analysis;
using Mining.Core.Config;
using Mining.Core.Loadout;
using Mining.Core.Overlay;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

public class AlertEngineTests
{
    private static readonly PixelRect Box = new(0, 0, 50, 20);
    private static readonly PanelValidation Valid = new(true, null);
    private static readonly PanelValidation Invalid = new(false, "Percentages do not add up");

    private static (PingResult Result, TagView Tag) Ping(int number, TagKind kind, string text) =>
        (new PingResult(PingState.Match, Box, number, [], number.ToString()), new TagView(kind, text));

    private static (PingResult, TagView)[] NoPings => [];

    private static CompositionRow Row(double percent, string ore, int quality, int index = 0) =>
        new(percent, ore, quality, new PixelRect(110, 300 + index * 30, 380, 24));

    private static PanelReading Panel(Badge badge, double? massKg, params CompositionRow[] rows) =>
        new(new PixelRect(100, 100, 400, 500), massKg, 0.0, 0.0, badge, new PixelRect(400, 120, 80, 20),
            13.44, rows, 0.95);

    private static PanelReading IronRock(Badge badge = Badge.Other) => Panel(badge, 21832,
        Row(40, "IRON (ORE)", 874, 0),
        Row(60, "INERT MATERIALS", 0, 1));

    // The cannot-mine alert follows the maths, never the game's badge: a saved rig (one Helix I, two Rieger-C3) against the rock.
    private static Settings Rig(int qualityThreshold = 1000) => new()
    {
        QualityThreshold = qualityThreshold,
        LoadoutShip = "Argo MOLE",
        LoadoutHeads = ["Helix I Mining Laser|Rieger-C3 Module|Rieger-C3 Module", "", ""],
        BreakMode = BreakMode.Solo,
    };

    // 400,000 kg at 90 %: the rig cannot break it, so the verdict is a clear No.
    private static PanelReading TooHeavy(PanelReading r) => r with { MassKg = 400_000, ResistancePct = 90 };

    private DateTime _now = new(2026, 12, 3, 14, 0, 0, DateTimeKind.Utc);

    private AlertEngine Engine(Settings settings) => new(() => settings, clock: () => _now);

    private void Wait(double seconds) => _now += TimeSpan.FromSeconds(seconds);

    private static Settings Defaults() => new();

    // ---- Pings ----

    [Fact]
    public void TargetPing_FiresOnceOverConsecutiveCalls_AndAgainAfterLeavingScreen()
    {
        var engine = Engine(Defaults());
        var pings = new[] { Ping(3200, TagKind.Target, "Savrilium") };

        var first = engine.OnPings(pings);
        var second = engine.OnPings(pings);
        var third = engine.OnPings(pings);

        Assert.Equal([new Alert(AlertKind.TargetFound, "Savrilium", null)], first);
        Assert.Empty(second);
        Assert.Empty(third);

        Assert.Empty(engine.OnPings(NoPings));
        Wait(AlertEngine.ForgetAfter.TotalSeconds);
        Assert.Empty(engine.OnPings(NoPings));
        Assert.Single(engine.OnPings(pings));
    }

    [Fact]
    public void ComplexTargetPing_Fires()
    {
        var engine = Engine(Defaults());

        var alerts = engine.OnPings([Ping(7000, TagKind.ComplexTarget, "Complex")]);

        Assert.Equal([new Alert(AlertKind.TargetFound, "Complex", null)], alerts);
    }

    [Fact]
    public void NonTargetPing_FiresNothing()
    {
        var engine = Engine(Defaults());

        Assert.Empty(engine.OnPings([Ping(3200, TagKind.Resource, "Savrilium")]));
        Assert.Empty(engine.OnPings([Ping(7000, TagKind.Complex, "Complex")]));
    }

    [Fact]
    public void SalvagePing_FiresNothing()
    {
        var engine = Engine(new Settings { TargetOres = ["Savrilium"] });
        var salvage = (new PingResult(PingState.Salvage, Box, 2000, [], "2000"), new TagView(TagKind.Salvage, "Salvage"));

        Assert.Empty(engine.OnPings([salvage]));
    }

    [Fact]
    public void SalvageResult_FiresNothingEvenWithATargetTag()
    {
        var engine = Engine(Defaults());
        var salvage = (new PingResult(PingState.Salvage, Box, 4000, [], "4000"), new TagView(TagKind.Target, "Savrilium"));

        Assert.Empty(engine.OnPings([salvage]));
    }

    [Fact]
    public void ShipTag_FiresNothing()
    {
        var engine = Engine(Defaults());
        var ship = (new PingResult(PingState.Ship, Box, null, [], null), new TagView(TagKind.Ship, "Ship"));

        Assert.Empty(engine.OnPings([ship]));
    }

    [Fact]
    public void Ship_NeverAlerts_WhateverItsNumberOrTag()
    {
        // A ship group's numbers are ignored: even a Ship result carrying a number and an ore-target tag is not ore.
        var engine = Engine(Defaults());
        var shipLabel = (new PingResult(PingState.Ship, Box, 3200, [], "3200"), new TagView(TagKind.Ship, "Ship"));
        var targetTagged = (new PingResult(PingState.Ship, Box, 4270, [], "4270"), new TagView(TagKind.Target, "Iron"));
        var complexTagged = (new PingResult(PingState.Ship, Box, 6400, [], "6400"), new TagView(TagKind.ComplexTarget, "Complex"));

        Assert.Empty(engine.OnPings([shipLabel, targetTagged, complexTagged]));
        Assert.Empty(engine.OnPings([shipLabel, targetTagged, complexTagged]));
    }

    [Fact]
    public void PingMemory_IsPerNumber_AndDroppedOnlyForAbsentNumbers()
    {
        var engine = Engine(Defaults());
        var a = Ping(3200, TagKind.Target, "Savrilium");
        var b = Ping(4270, TagKind.Target, "Iron");

        Assert.Single(engine.OnPings([a]));
        var both = engine.OnPings([a, b]);
        Assert.Equal([new Alert(AlertKind.TargetFound, "Iron", null)], both);

        Assert.Empty(engine.OnPings([b]));      // a leaves, b stays remembered
        Wait(AlertEngine.ForgetAfter.TotalSeconds);
        Assert.Empty(engine.OnPings([b]));      // a has been gone long enough to be forgotten
        Assert.Single(engine.OnPings([a, b]));  // a returns and fires again
    }

    [Fact]
    public void ResourcePing_ThatBecomesTarget_Fires()
    {
        var engine = Engine(Defaults());

        Assert.Empty(engine.OnPings([Ping(3200, TagKind.Resource, "Savrilium")]));
        Assert.Single(engine.OnPings([Ping(3200, TagKind.Target, "Savrilium")]));
    }

    // ---- Panel: quality ----

    [Fact]
    public void QualityAtOrAboveThreshold_FiresQualityHit()
    {
        var engine = Engine(new Settings { QualityThreshold = 800 });

        var alerts = engine.OnPanel(IronRock(), Valid, null);

        Assert.Equal([new Alert(AlertKind.QualityHit, "Iron, 874", "Iron, 874")], alerts);
    }

    [Fact]
    public void QualityEqualToThreshold_Fires()
    {
        var engine = Engine(new Settings { QualityThreshold = 874 });

        Assert.Single(engine.OnPanel(IronRock(), Valid, null));
    }

    [Fact]
    public void SamePanelResent_FiresOnlyOnce()
    {
        var engine = Engine(new Settings { QualityThreshold = 800 });

        var total = 0;
        for (var i = 0; i < 5; i++)
            total += engine.OnPanel(IronRock(), Valid, null).Count;

        Assert.Equal(1, total);
    }

    [Fact]
    public void DifferentRock_FiresAgain()
    {
        var engine = Engine(new Settings { QualityThreshold = 800 });
        Assert.Single(engine.OnPanel(IronRock(), Valid, null));

        var other = Panel(Badge.Other, 18000, Row(40, "IRON (ORE)", 874, 0), Row(60, "INERT MATERIALS", 0, 1));

        Assert.Single(engine.OnPanel(other, Valid, null));
    }

    [Fact]
    public void DifferentRowsSameMass_IsDifferentRock()
    {
        var engine = Engine(new Settings { QualityThreshold = 800 });
        Assert.Single(engine.OnPanel(IronRock(), Valid, null));

        var other = Panel(Badge.Other, 21832, Row(41, "IRON (ORE)", 874, 0), Row(59, "INERT MATERIALS", 0, 1));

        Assert.Single(engine.OnPanel(other, Valid, null));
    }

    [Fact]
    public void LeavingPanel_ForgetsRock_SoSameRockFiresAgain()
    {
        var engine = Engine(new Settings { QualityThreshold = 800 });
        Assert.Single(engine.OnPanel(IronRock(), Valid, null));

        Assert.Empty(engine.OnPanel(null, null, null));
        Wait(AlertEngine.ForgetAfter.TotalSeconds);
        Assert.Empty(engine.OnPanel(null, null, null));

        Assert.Single(engine.OnPanel(IronRock(), Valid, null));
    }

    // ---- One-read dropouts ----

    [Fact]
    public void TargetPing_ThatDropsOutForOneRead_DoesNotFireAgain()
    {
        var engine = Engine(Defaults());
        var pings = new[] { Ping(3200, TagKind.Target, "Savrilium") };

        Assert.Single(engine.OnPings(pings));
        Wait(0.2);
        Assert.Empty(engine.OnPings(NoPings)); // one read shows "Reading…" (no number)
        Wait(0.2);
        Assert.Empty(engine.OnPings(pings));
    }

    [Fact]
    public void TargetPing_GoneJustUnderTheForgetDelay_IsStillRemembered()
    {
        var engine = Engine(Defaults());
        var pings = new[] { Ping(3200, TagKind.Target, "Savrilium") };

        Assert.Single(engine.OnPings(pings));
        Wait(AlertEngine.ForgetAfter.TotalSeconds - 0.1);
        Assert.Empty(engine.OnPings(NoPings));
        Assert.Empty(engine.OnPings(pings));
    }

    [Fact]
    public void TargetPing_StillOnScreen_IsNeverForgotten()
    {
        var engine = Engine(Defaults());
        var pings = new[] { Ping(3200, TagKind.Target, "Savrilium") };

        Assert.Single(engine.OnPings(pings));
        for (var i = 0; i < 50; i++)
        {
            Wait(0.2);
            Assert.Empty(engine.OnPings(pings));
        }
    }

    [Fact]
    public void ForgetAfter_IsThreeSeconds() => Assert.Equal(TimeSpan.FromSeconds(3), AlertEngine.ForgetAfter);

    [Fact]
    public void Panel_ThatDropsOutForOneRead_DoesNotReplayQualityOrCannotMine()
    {
        var engine = Engine(Rig(800));

        var first = engine.OnPanel(TooHeavy(IronRock()), Valid, null);
        Wait(0.2);
        Assert.Empty(engine.OnPanel(null, null, null)); // a header glyph dips: no panel this read
        Wait(0.2);
        var again = engine.OnPanel(TooHeavy(IronRock()), Valid, null);

        Assert.Equal(2, first.Count); // cannot mine + quality hit
        Assert.Empty(again);
    }

    [Fact]
    public void Panel_SwitchingToAnotherRockAndBackQuickly_DoesNotFireTheFirstRockAgain()
    {
        var engine = Engine(new Settings { QualityThreshold = 800 });
        var other = Panel(Badge.Other, 18000, Row(40, "IRON (ORE)", 874, 0), Row(60, "INERT MATERIALS", 0, 1));

        Assert.Single(engine.OnPanel(IronRock(), Valid, null));
        Wait(0.2);
        Assert.Single(engine.OnPanel(other, Valid, null));
        Wait(0.2);
        Assert.Empty(engine.OnPanel(IronRock(), Valid, null));
    }

    [Fact]
    public void Panel_ThatMovesOnScreen_IsTheSameRock()
    {
        var engine = Engine(new Settings { QualityThreshold = 800 });
        var moved = IronRock() with { Bounds = new PixelRect(101, 99, 400, 500) };

        Assert.Single(engine.OnPanel(IronRock(), Valid, null));
        Assert.Empty(engine.OnPanel(moved, Valid, null));
    }

    [Fact]
    public void PanelKeys_Rock_IgnoresBounds_ButNotContent()
    {
        var rock = IronRock();

        Assert.Equal(PanelKeys.Rock(rock), PanelKeys.Rock(rock with { Bounds = new PixelRect(1, 2, 3, 4) }));
        Assert.NotEqual(PanelKeys.Rock(rock), PanelKeys.Rock(rock with { MassKg = 21833 }));
        Assert.NotEqual(PanelKeys.Rock(rock), PanelKeys.Rock(rock with { TotalScu = 13.45 }));
        Assert.NotEqual(PanelKeys.Rock(rock), PanelKeys.Rock(Panel(Badge.Other, 21832,
            Row(40, "IRON (ORE)", 875, 0), Row(60, "INERT MATERIALS", 0, 1))));
    }

    [Fact]
    public void Settings_QualityThresholdFor_UsesTheOverrideCaseInsensitively()
    {
        var settings = new Settings
        {
            QualityThreshold = 800,
            QualityOverrides = new Dictionary<string, int> { ["IRON"] = 900 }, // case-sensitive comparer on purpose
        };

        Assert.Equal(900, settings.QualityThresholdFor("Iron"));
        Assert.Equal(800, settings.QualityThresholdFor("Gold"));
    }

    [Fact]
    public void InertAtThresholdZero_FiresNothing()
    {
        var engine = Engine(new Settings { QualityThreshold = 0 });
        var rock = Panel(Badge.Other, 21832, Row(100, "INERT MATERIALS", 0, 0));

        Assert.Empty(engine.OnPanel(rock, Valid, null));
    }

    [Fact]
    public void PerOreOverride_SuppressesIron_ButGoldStillFires()
    {
        var engine = Engine(new Settings
        {
            QualityThreshold = 800,
            QualityOverrides = new Dictionary<string, int> { ["Iron"] = 900 },
        });
        var rock = Panel(Badge.Other, 21832,
            Row(30, "IRON (ORE)", 874, 0),
            Row(20, "GOLD (ORE)", 905, 1),
            Row(50, "INERT MATERIALS", 0, 2));

        var alerts = engine.OnPanel(rock, Valid, null);

        Assert.Equal([new Alert(AlertKind.QualityHit, "Gold, 905", "Gold, 905")], alerts);
    }

    [Fact]
    public void PerOreOverride_KeyComparedCaseInsensitively()
    {
        // Case-sensitive dictionary: the engine must not rely on its comparer.
        var engine = Engine(new Settings
        {
            QualityThreshold = 800,
            QualityOverrides = new Dictionary<string, int> { ["IRON"] = 900 },
        });

        Assert.Empty(engine.OnPanel(IronRock(), Valid, null));
    }

    [Fact]
    public void QualityHit_FiresPerRow()
    {
        var engine = Engine(new Settings { QualityThreshold = 800 });
        var rock = Panel(Badge.Other, 21832,
            Row(30, "IRON (ORE)", 874, 0),
            Row(20, "IRON (ORE)", 910, 1),
            Row(50, "INERT MATERIALS", 0, 2));

        var alerts = engine.OnPanel(rock, Valid, null);

        Assert.Equal(
            [new Alert(AlertKind.QualityHit, "Iron, 874", "Iron, 874"),
             new Alert(AlertKind.QualityHit, "Iron, 910", "Iron, 910")],
            alerts);
    }

    [Fact]
    public void ThresholdLoweredAtRuntime_FiresNewlyQualifyingRow_Once()
    {
        var settings = new Settings { QualityThreshold = 900 };
        var engine = Engine(settings);
        Assert.Empty(engine.OnPanel(IronRock(), Valid, null));

        settings.QualityThreshold = 800;

        Assert.Single(engine.OnPanel(IronRock(), Valid, null));
        Assert.Empty(engine.OnPanel(IronRock(), Valid, null));
    }

    // ---- Panel: can / cannot mine ----

    [Fact]
    public void ARockTheMathsSaysCannotBeBroken_FiresOneCannotMine()
    {
        var engine = Engine(Rig());

        var first = engine.OnPanel(TooHeavy(IronRock()), Valid, null);
        var second = engine.OnPanel(TooHeavy(IronRock()), Valid, null);

        Assert.Equal([new Alert(AlertKind.CannotMine, "Cannot mine this", null)], first);
        Assert.Empty(second);
    }

    [Fact]
    public void ImpossibleBadge_FiresNoCannotMine_WhenTheSavedRigBreaksTheRock()
    {
        // 12,458 kg at 36 %: the game's badge reads Impossible, one Helix I with two Rieger-C3 modules breaks it at about half throttle.
        var engine = Engine(Rig());
        var rock = IronRock(Badge.Impossible) with { MassKg = 12_458, ResistancePct = 36 };

        Assert.DoesNotContain(engine.OnPanel(rock, Valid, null), a => a.Kind == AlertKind.CannotMine);
    }

    [Fact]
    public void ImpossibleBadge_AloneFiresNoCannotMine_WithoutARigToDoTheMaths()
    {
        var engine = Engine(new Settings { QualityThreshold = 1000 });

        Assert.Empty(engine.OnPanel(IronRock(Badge.Impossible), Valid, null));
    }

    [Fact]
    public void A_name_read_with_or_without_its_form_is_the_same_rock()
    {
        // Quantainium's red name is clipped in game ("UANTAINIUM (RAW"): one read snaps it to QUANTAINIUM, the next to
        // QUANTAINIUM (RAW). Both are the same ore, so CANNOT MINE sounded again at every flip (owner, 2026-12-07).
        var engine = Engine(Rig());
        PanelReading Quant(string name) => TooHeavy(Panel(Badge.Impossible, 53592,
            Row(5.92, name, 669, 0), Row(68.59, name, 344, 1), Row(6.7, "BERYL (RAW)", 547, 2), Row(18.76, "INERT MATERIALS", 0, 3)));

        Assert.Single(engine.OnPanel(Quant("QUANTAINIUM"), Valid, null));
        Assert.Empty(engine.OnPanel(Quant("QUANTAINIUM (RAW)"), Valid, null));
        Assert.Empty(engine.OnPanel(Quant("QUANTAINIUM"), Valid, null));
        Assert.Equal(PanelKeys.Rock(Quant("QUANTAINIUM")), PanelKeys.Rock(Quant("QUANTAINIUM (RAW)")));
    }

    [Fact]
    public void MediumBadge_FiresNoCannotMine()
    {
        var engine = Engine(new Settings { QualityThreshold = 1000 });

        Assert.Empty(engine.OnPanel(IronRock(Badge.Medium), Valid, null));
    }

    [Fact]
    public void InvalidPanel_FiresNothing()
    {
        var engine = Engine(new Settings
        {
            QualityThreshold = 0,
            TargetOres = new HashSet<string> { "Iron" },
        });

        Assert.Empty(engine.OnPanel(IronRock(Badge.Impossible), Invalid, null));
        Assert.Empty(engine.OnPanel(IronRock(Badge.Easy), null, null));
    }

    [Fact]
    public void ARockTheMathsSaysBreaks_WithATargetOre_FiresCanMine_Once()
    {
        // The badge is read Other here: only the saved rig's verdict counts. 21,832 kg at 0 % is well within one Helix I.
        var settings = Rig();
        settings.TargetOres = new HashSet<string> { "iron" }; // case-sensitive set, different case
        var engine = Engine(settings);

        var first = engine.OnPanel(IronRock(Badge.Other), Valid, null);
        var second = engine.OnPanel(IronRock(Badge.Other), Valid, null);

        Assert.Equal([new Alert(AlertKind.CanMine, "Can mine this", null)], first);
        Assert.Empty(second);
    }

    [Fact]
    public void AnEasyBadge_FiresNoCanMine_WithoutARigToDoTheMaths()
    {
        var engine = Engine(new Settings { QualityThreshold = 1000, TargetOres = new HashSet<string> { "Iron" } });

        Assert.Empty(engine.OnPanel(IronRock(Badge.Easy), Valid, null));
    }

    [Fact]
    public void ARockTheMathsSaysBreaks_WithoutATargetOre_FiresNothing()
    {
        var settings = Rig();
        settings.TargetOres = new HashSet<string> { "Gold" };

        Assert.Empty(Engine(settings).OnPanel(IronRock(Badge.Other), Valid, null));
    }

    [Fact]
    public void SettingsAreReadOnEveryCall()
    {
        var settings = Rig();
        var engine = new AlertEngine(() => settings, clock: () => _now);
        Assert.Empty(engine.OnPanel(IronRock(Badge.Other), Valid, null));

        settings = Rig();
        settings.TargetOres = new HashSet<string> { "Iron" };

        Assert.Single(engine.OnPanel(IronRock(Badge.Other), Valid, null));
    }

    [Fact]
    public void SummaryIsOptional_AndIgnoredForDecisions()
    {
        var engine = Engine(new Settings { QualityThreshold = 800 });
        var summary = new PanelSummary([], null);

        Assert.Single(engine.OnPanel(IronRock(), Valid, summary));
    }

    [Fact]
    public void GroundResult_FiresNothingEvenWithATargetTag()
    {
        var engine = Engine(Defaults());
        var ground = (new PingResult(PingState.Ground, Box, 12000, [], "12000"), new TagView(TagKind.Target, "Savrilium"));

        Assert.Empty(engine.OnPings([ground]));
    }
}
