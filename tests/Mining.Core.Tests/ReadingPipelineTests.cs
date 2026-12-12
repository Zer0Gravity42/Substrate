using Mining.Core.Alerts;
using Mining.Core.Config;
using Mining.Core.Health;
using Mining.Core.Logging;
using Mining.Core.Ores;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Pricing;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

public sealed class ReadingPipelineTests : IDisposable
{
    private const string PricesJson = """
        {"status":"ok","data":[
          {"name":"Bexalite","price_sell":28567},
          {"name":"Gold","price_sell":28629},
          {"name":"Borase","price_sell":27211}
        ]}
        """;

    private static readonly OreCatalog Catalog = OreCatalog.Default;
    private static readonly DateTimeOffset FetchedAt = new(2026, 12, 3, 18, 30, 0, TimeSpan.Zero);

    // Frame centre is (1920, 1080): the default fake frame is a 4K (3840 x 2160) capture.
    private static readonly PixelRect NearCentre = new(1900, 1070, 40, 20);
    private static readonly PixelRect FarFromCentre = new(100, 100, 40, 20);

    private readonly string _dir;
    private DateTime _now = new(2026, 12, 3, 14, 5, 9);

    // When set, every SessionLog write throws this (the log reads its clock inside each write).
    private Exception? _logThrow;

    private readonly FakeFrames _frames = new();
    private readonly FakePings _pings = new();
    private readonly FakePanel _panel = new();
    private readonly FakeFocus _focus = new();
    private readonly Settings _settings = new();
    private PriceBook? _book;
    private StationModifiers? _yields;
    private Exception? _yieldsThrow;
    private readonly SessionLog _log;
    private readonly ReaderHealth _health = new();

    public ReadingPipelineTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"MiningOverlayTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
        _log = new SessionLog(_dir, () => _logThrow is { } e ? throw e : _now);
    }

    public void Dispose()
    {
        _log.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private ReadingPipeline Pipeline() => new(_frames, _pings, _panel, _focus, Catalog,
        () => _settings, () => _book, () => _yieldsThrow is { } e ? throw e : _yields, new AlertEngine(() => _settings, Catalog, () => _now), _log, _health, () => _now);

    // Under the one-frame bar (ReadConfirmer.SingleFrameConfidence): such a read waits for a second, agreeing one.
    private static PingReading Number(int number, PixelRect? bounds = null, double confidence = 0.85) =>
        new(PingReadKind.Number, bounds ?? NearCentre, number, number.ToString(), confidence);

    [Fact]
    public void A_clean_single_ore_value_shows_and_alerts_off_one_frame()
    {
        _settings.TargetOres.Add("Savrilium");
        _pings.Readings = [Number(3200, confidence: 0.95)];
        var first = Pipeline().Tick();
        Assert.Equal(new TagView(TagKind.Target, "Savrilium"), Assert.Single(first.Pings).Tag);
        Assert.Equal([new Alert(AlertKind.TargetFound, "Savrilium", null)], first.NewAlerts);
    }

    private static CompositionRow Row(double percent, string ore, int quality, int index) =>
        new(percent, ore, quality, new PixelRect(110, 300 + index * 30, 380, 24));

    // Total 57.65 SCU: the first row is 5.69 SCU of Bexalite, the last is inert.
    private static PanelReading RockB(double? totalScu = 57.65) =>
        new(new PixelRect(100, 100, 400, 500), 21832, 0.0, 0.0, Badge.Other, new PixelRect(400, 120, 80, 20), totalScu,
        [
            Row(9.87, "BEXALITE (RAW)", 597, 0),
            Row(33.75, "BEXALITE (RAW)", 302, 1),
            Row(3.63, "GOLD (ORE)", 553, 2),
            Row(2.66, "BORASE (ORE)", 584, 3),
            Row(50.06, "INERT MATERIALS", 0, 4),
        ], 0.95);

    private int PingRows() => _log.Entries.Count(e => e.Kind == "ping");
    private int PanelRows() => _log.Entries.Count(e => e.Kind == "panel");

    // Two reads: a number or a valid panel is shown, alerted and logged only when the next read agrees.
    private static OverlayState Twice(ReadingPipeline pipeline)
    {
        pipeline.Tick();
        return pipeline.Tick();
    }

    // ---- Pings ----

    [Fact]
    public void Ship_IsGreyShipLabel_NeverAlerts_AndIsNotLogged()
    {
        // The ship's number equals a valid single-ore signature (Savrilium x1), and Savrilium is a target:
        // the number is ignored all the same.
        _settings.TargetOres.Add("Savrilium");
        _pings.Readings = [new PingReading(PingReadKind.Ship, NearCentre, 3200, "3200")];
        var pipeline = Pipeline();

        var first = pipeline.Tick();
        var second = pipeline.Tick();

        Assert.Equal(EngineStatus.Active, first.Status);
        var view = Assert.Single(first.Pings);
        Assert.Equal(PingState.Ship, view.Result.State);
        Assert.Equal(NearCentre, view.Result.Bounds);
        Assert.Equal(new TagView(TagKind.Ship, "Ship"), view.Tag);
        Assert.Equal(new TagView(TagKind.Ship, "Ship"), Assert.Single(second.Pings).Tag);
        Assert.Empty(first.NewAlerts);
        Assert.Empty(second.NewAlerts);
        Assert.Equal(0, PingRows());
    }

    [Fact]
    public void MatchTarget_IsTaggedTarget_AndAlertsOnceOnly()
    {
        _settings.TargetOres.Add("Savrilium");
        _pings.Readings = [Number(3200)];
        var pipeline = Pipeline();

        pipeline.Tick(); // the first read waits for a second, agreeing one
        var first = pipeline.Tick();
        var second = pipeline.Tick();

        var view = Assert.Single(first.Pings);
        Assert.Equal(new TagView(TagKind.Target, "Savrilium"), view.Tag);
        Assert.Equal([new Alert(AlertKind.TargetFound, "Savrilium", null)], first.NewAlerts);
        Assert.Empty(second.NewAlerts);
        Assert.Single(second.Pings);
    }

    [Fact]
    public void TwoPings_TheOneNearerTheCentreIsFirst()
    {
        _pings.Readings = [Number(3600, FarFromCentre), Number(3200, NearCentre)];

        var state = Twice(Pipeline());

        Assert.Equal([3200, 3600], state.Pings.Select(p => p.Result.Number!.Value));
    }

    // ---- Two agreeing reads ----

    [Fact]
    public void OneReadOfATargetNumber_ShowsReading_DoesNotAlert_AndIsNotLogged()
    {
        _settings.TargetOres.Add("Savrilium");
        _pings.Readings = [Number(3200)];

        var state = Pipeline().Tick();

        var view = Assert.Single(state.Pings);
        Assert.Equal(new TagView(TagKind.Unsure, "Reading…"), view.Tag);
        Assert.Equal(PingState.Unclear, view.Result.State);
        Assert.Null(view.Result.Number);
        Assert.Empty(view.Result.Candidates);
        Assert.Equal(NearCentre, view.Result.Bounds);
        Assert.Equal("3200", view.Result.Raw);
        Assert.Empty(state.NewAlerts);
        Assert.Equal(0, PingRows());
    }

    [Fact]
    public void ASingleMisreadFrame_BetweenTwoGoodReads_NeverShowsAlertsOrLogsTheMisread()
    {
        _settings.TargetOres.Add("Savrilium");
        var pipeline = Pipeline();

        _pings.Readings = [Number(3600)];
        Twice(pipeline);
        _pings.Readings = [Number(3200)]; // one frame misread as a target
        var misread = pipeline.Tick();
        _pings.Readings = [Number(3600)];
        var back = pipeline.Tick();
        var settled = pipeline.Tick();

        Assert.Equal(TagKind.Unsure, Assert.Single(misread.Pings).Tag.Kind);
        Assert.Empty(misread.NewAlerts);
        Assert.Equal(TagKind.Resource, Assert.Single(back.Pings).Tag.Kind); // three reads of 3600 in the window: the misread does not spoil it
        Assert.Equal(3600, Assert.Single(settled.Pings).Result.Number);
        Assert.Equal([3600], _log.Entries.Select(e => e.Signature!.Value));
    }

    [Fact]
    public void AgreeingRead_MustBeAtTheSameTag()
    {
        _pings.Readings = [Number(3200, NearCentre)];
        var pipeline = Pipeline();
        pipeline.Tick();
        _pings.Readings = [Number(3200, FarFromCentre)];

        var state = pipeline.Tick();

        Assert.Equal(TagKind.Unsure, Assert.Single(state.Pings).Tag.Kind);
    }

    [Fact]
    public void AReadMoreThanTheWindowAgoDoesNotCountTowardsAgreement()
    {
        _pings.Readings = [Number(3200)];
        var pipeline = Pipeline();
        pipeline.Tick();
        _now += TimeSpan.FromSeconds(ReadConfirmer.WindowSeconds + 1);

        var state = pipeline.Tick();

        Assert.Equal(TagKind.Unsure, Assert.Single(state.Pings).Tag.Kind);
    }

    [Fact]
    public void AgreeingRead_ToleratesATagThatMovesALittle()
    {
        _pings.Readings = [Number(3200, NearCentre)];
        var pipeline = Pipeline();
        pipeline.Tick();
        _pings.Readings = [Number(3200, NearCentre with { X = NearCentre.X + 30, Y = NearCentre.Y - 10 })];

        var state = pipeline.Tick();

        Assert.Equal(new TagView(TagKind.Resource, "Savrilium"), Assert.Single(state.Pings).Tag);
    }

    [Fact]
    public void UnclearReadings_AreShownOnTheFirstRead()
    {
        _pings.Readings = [new PingReading(PingReadKind.Unclear, NearCentre, Raw: "3,?00")];

        var state = Pipeline().Tick();

        Assert.Equal(new TagView(TagKind.Unsure, "Reading…"), Assert.Single(state.Pings).Tag);
    }

    [Fact]
    public void AnIdleTick_BetweenTwoReads_MeansTheyDoNotCountAsAgreeing()
    {
        _pings.Readings = [Number(3200)];
        var pipeline = Pipeline();
        pipeline.Tick();
        _focus.GameIsForeground = false;
        pipeline.Tick();
        _focus.GameIsForeground = true;

        var state = pipeline.Tick();

        Assert.Equal(TagKind.Unsure, Assert.Single(state.Pings).Tag.Kind);
    }

    [Fact]
    public void ARocksPanelStaysWhileItsLabelsAreSeen_AndForEightEmptyLooksAfter_ThenGoesBackToSignatures()
    {
        _settings.QualityThreshold = 590;
        _panel.Reading = RockB();
        var pipeline = Pipeline();
        Assert.NotNull(Twice(pipeline).Panel!.Summary);

        // The labels are found, no figure is read (the seat's layout, nothing placed): not a miss, however long it lasts
        _panel.Reading = RockB() with
        {
            Seat = 'Q',
            Figures = [new PanelFigureLook("", [], false), new PanelFigureLook("", [], false), new PanelFigureLook("", [], false)],
        };
        for (var i = 0; i < 20; i++)
            Assert.NotNull(pipeline.Tick().Panel?.Summary);

        // Nothing found at all: eight looks hold the view, the ninth lets it go
        _panel.Reading = null;
        for (var i = 0; i < RockViewHold.Misses; i++)
            Assert.NotNull(pipeline.Tick().Panel?.Summary);
        Assert.Null(pipeline.Tick().Panel);
    }

    private ReadingPipeline Paced(FakePacedPanel panel, RockLookSchedule? schedule = null, Func<bool>? panelsWanted = null) => new(_frames, _pings, panel, _focus, Catalog,
        () => _settings, () => _book, () => _yields, new AlertEngine(() => _settings, Catalog, () => _now), _log, _health, () => _now,
        lookSchedule: schedule, panelsWanted: panelsWanted);

    [Fact]
    public void InAShipThatCannotMine_ThePanelIsNeverLookedFor_ButPingsAreStillReadEveryTick()
    {
        var panel = new FakePacedPanel { Reading = RockB() with { Seat = 'A' } };
        _pings.Readings = [Number(3200, confidence: 0.95)];
        var pipeline = Paced(panel, new RockLookSchedule(), panelsWanted: () => false);
        for (var i = 0; i < 10; i++)
        {
            var state = pipeline.Tick();
            Assert.Null(state.Panel);
            Assert.Single(state.Pings);
            _now = _now.AddMilliseconds(200);
        }
        Assert.Equal(0, panel.Calls);
        Assert.Equal(10, _pings.Calls);
    }

    [Fact]
    public void APanelAlreadyUp_IsStillLookedAt_WhenTheShipTurnsOutNotToMine()
    {
        _settings.QualityThreshold = 590;
        var wanted = true;
        var panel = new FakePacedPanel { Reading = RockB() with { Seat = 'A' } };
        var pipeline = Paced(panel, new RockLookSchedule(), () => wanted);
        for (var i = 0; i < 6; i++) { pipeline.Tick(); _now = _now.AddMilliseconds(200); }
        Assert.NotNull(pipeline.Tick().Panel);
        wanted = false;
        var before = panel.Calls;
        for (var i = 0; i < 10; i++) { Assert.NotNull(pipeline.Tick().Panel); _now = _now.AddMilliseconds(200); }
        Assert.True(panel.Calls > before);
    }

    [Fact]
    public void ALookTheReaderRested_IsNotAMiss_SoTheHeldPanelStays()
    {
        _settings.QualityThreshold = 590;
        var panel = new FakePacedPanel { Reading = RockB() };
        var pipeline = Paced(panel);
        Assert.NotNull(Twice(pipeline).Panel!.Summary);

        panel.Rest = true;
        for (var i = 0; i < 3 * RockViewHold.Misses; i++)
            Assert.NotNull(pipeline.Tick().Panel?.Summary);
    }

    [Fact]
    public void WhileAPanelIsUp_TheReaderGetsAFullLookEverySevenTenths_AndMayNotRest()
    {
        _settings.QualityThreshold = 590;
        var panel = new FakePacedPanel { Reading = RockB() with { Seat = 'A' } };
        var pipeline = Paced(panel, new RockLookSchedule());
        for (var i = 0; i < 6; i++) { pipeline.Tick(); _now = _now.AddMilliseconds(200); } // settle
        var before = panel.Calls;
        for (var i = 0; i < 35; i++) { Assert.NotNull(pipeline.Tick().Panel); _now = _now.AddMilliseconds(200); }
        Assert.Equal(9, panel.Calls - before); // 7 s of 200 ms ticks: a look every 0.8 s (the 0.7 s wait lands on the next tick)
        Assert.False(panel.MayRest);

        panel.Reading = null;
        for (var i = 0; i < 25; i++) { pipeline.Tick(); _now = _now.AddMilliseconds(200); } // four empty looks 0.8 s apart, then the next look
        Assert.True(panel.MayRest);
    }

    [Fact]
    public void ALookTheSteadierCorrected_IsMarkedHard_WithTheRawLook_AndCleanLooksAreNot()
    {
        var clean = RockB() with { Seat = 'A' };
        var misread = clean with { MassKg = 21632 };
        var pipeline = Pipeline();

        _panel.Reading = clean;
        Assert.Null(pipeline.Tick().Doubt);
        Assert.Null(pipeline.Tick().Doubt);

        _panel.Reading = misread;
        var state = pipeline.Tick();
        Assert.Equal(ReadDoubt.Corrected, state.Doubt?.Reason);
        Assert.Equal(21632, state.Doubt!.Look.MassKg);
        Assert.Equal(21832, state.Panel!.Reading.MassKg);
    }

    [Fact]
    public void ASignatureReadOnALookThatFoundNoPanel_TakesTheViewBackAtOnce()
    {
        _settings.QualityThreshold = 590;
        _panel.Reading = RockB();
        var pipeline = Pipeline();
        Assert.NotNull(Twice(pipeline).Panel!.Summary);

        _panel.Reading = null;
        _pings.Readings = [Number(3200)];

        Assert.Null(pipeline.Tick().Panel);
    }

    [Fact]
    public void OneReadOfAValidPanel_IsPending_NoSummary_NoAlert_NoLog()
    {
        _settings.QualityThreshold = 590;
        _book = PriceBook.FromUexJson(PricesJson, FetchedAt);
        _panel.Reading = RockB();

        var state = Pipeline().Tick();

        Assert.NotNull(state.Panel);
        Assert.True(state.Panel.Pending);
        Assert.False(state.Panel.Validation.IsValid);
        Assert.Null(state.Panel.Summary);
        Assert.All(state.Panel.RowValues, Assert.Null);
        Assert.Same(_panel.Reading, state.Panel.Reading);
        Assert.Empty(state.NewAlerts);
        Assert.Equal(0, PanelRows());
        Assert.Equal(1, state.Health.PanelsValid); // health counts what the reader read
    }

    [Fact]
    public void SecondAgreeingPanelRead_IsShownAlertedAndLogged()
    {
        _settings.QualityThreshold = 590;
        _panel.Reading = RockB();
        var pipeline = Pipeline();
        pipeline.Tick();

        var state = pipeline.Tick();

        Assert.False(state.Panel!.Pending);
        Assert.NotNull(state.Panel.Summary);
        Assert.Single(state.NewAlerts);
        Assert.Equal(5, PanelRows());
    }

    [Fact]
    public void PanelReadsThatDisagree_StayPending()
    {
        _settings.QualityThreshold = 590;
        var pipeline = Pipeline();
        _panel.Reading = RockB();
        pipeline.Tick();
        _panel.Reading = RockB() with { MassKg = 21882 }; // one glyph read differently

        var state = pipeline.Tick();

        Assert.True(state.Panel!.Pending);
        Assert.Empty(state.NewAlerts);
        Assert.Equal(0, PanelRows());
    }

    [Fact]
    public void AReadThatOnlyDiffersInTheGamesBadge_IsTheSamePanel_NotPending()
    {
        // The badge is not used for anything, so a read that differs only in it confirms the first one instead of starting over.
        var pipeline = Pipeline();
        _panel.Reading = RockB();
        pipeline.Tick();
        _panel.Reading = RockB() with { Badge = Badge.Impossible };

        Assert.False(pipeline.Tick().Panel!.Pending);
    }

    [Fact]
    public void InvalidPanel_IsShownOnTheFirstRead_NotPending()
    {
        _panel.Reading = RockB(totalScu: null);

        var panel = Pipeline().Tick().Panel;

        Assert.False(panel!.Pending);
        Assert.False(panel.Validation.IsValid);
    }

    [Fact]
    public void SamePing_OverFiveTicks_IsLoggedOnce()
    {
        _pings.Readings = [Number(3200)];
        var pipeline = Pipeline();

        for (var i = 0; i < 5; i++)
            pipeline.Tick();

        var row = Assert.Single(_log.Entries);
        Assert.Equal("ping", row.Kind);
        Assert.Equal(3200, row.Signature);
    }

    [Fact]
    public void PingThatLeavesAndReturns_IsLoggedAgain()
    {
        _pings.Readings = [Number(3200)];
        var pipeline = Pipeline();

        Twice(pipeline);
        _pings.Readings = [];
        pipeline.Tick();
        _now += AlertEngine.ForgetAfter;
        pipeline.Tick();
        _pings.Readings = [Number(3200)];
        Twice(pipeline);

        Assert.Equal(2, PingRows());
    }

    [Fact]
    public void PingThatDropsOutForOneRead_IsNotLoggedAgain()
    {
        _pings.Readings = [Number(3200)];
        var pipeline = Pipeline();

        Twice(pipeline);
        Assert.Equal(1, PingRows());
        _now += TimeSpan.FromMilliseconds(200);
        _pings.Readings = [new PingReading(PingReadKind.Unclear, NearCentre)];
        pipeline.Tick();
        _now += TimeSpan.FromMilliseconds(200);
        _pings.Readings = [Number(3200)];
        pipeline.Tick();
        pipeline.Tick();

        Assert.Equal(1, PingRows());
    }

    [Fact]
    public void TargetPingThatDropsOutForOneRead_AlertsOnce()
    {
        _settings.TargetOres.Add("Savrilium");
        _pings.Readings = [Number(3200)];
        var pipeline = Pipeline();
        var alerts = 0;

        for (var i = 0; i < 3; i++)
        {
            alerts += pipeline.Tick().NewAlerts.Count;
            _now += TimeSpan.FromMilliseconds(200);
        }
        _pings.Readings = [new PingReading(PingReadKind.Unclear, NearCentre)];
        alerts += pipeline.Tick().NewAlerts.Count;
        _now += TimeSpan.FromMilliseconds(200);
        _pings.Readings = [Number(3200)];
        for (var i = 0; i < 3; i++)
        {
            alerts += pipeline.Tick().NewAlerts.Count;
            _now += TimeSpan.FromMilliseconds(200);
        }

        Assert.Equal(1, alerts);
    }

    [Fact]
    public void TargetPingMissedForOneRead_IsShownAgainAtOnce_AlertsOnce_AndIsLoggedOnce()
    {
        _settings.TargetOres.Add("Savrilium");
        _pings.Readings = [Number(3200)];
        var pipeline = Pipeline();
        var alerts = 0;
        for (var i = 0; i < 3; i++)
        {
            alerts += pipeline.Tick().NewAlerts.Count;
            _now += TimeSpan.FromMilliseconds(200);
        }
        _pings.Readings = []; // the finder missed the tag for one read
        var missed = pipeline.Tick();
        alerts += missed.NewAlerts.Count;
        _now += TimeSpan.FromMilliseconds(200);
        _pings.Readings = [Number(3200)];
        var back = pipeline.Tick();
        alerts += back.NewAlerts.Count;

        Assert.Empty(missed.Pings);
        Assert.Equal(TagKind.Target, Assert.Single(back.Pings).Tag.Kind); // not "Reading…" again
        Assert.Equal(1, alerts);
        Assert.Equal(1, PingRows());
    }

    [Fact]
    public void Pings_AreCountedInHealth()
    {
        _pings.Readings = [Number(3200), new PingReading(PingReadKind.Unclear, FarFromCentre)];

        var state = Pipeline().Tick();

        Assert.Equal(2, state.Health.PingsRead);
        Assert.Equal(1, state.Health.PingsUnclear);
    }

    // ---- Status ----

    [Fact]
    public void NotFocused_IsGameNotFocused_AndReadersAreNotCalled()
    {
        _focus.GameIsForeground = false;
        _pings.Readings = [Number(3200)];
        _panel.Reading = RockB();

        var state = Pipeline().Tick();

        Assert.Equal(EngineStatus.GameNotFocused, state.Status);
        Assert.Equal("Star Citizen is not the active window", state.StatusDetail);
        Assert.Equal(0, _frames.Calls);
        Assert.Equal(0, _pings.Calls);
        Assert.Equal(0, _panel.Calls);
        Assert.Empty(state.Pings);
        Assert.Null(state.Panel);
        Assert.Empty(state.NewAlerts);
    }

    [Fact]
    public void NoGameProcess_IsGameNotFocused_SayingTheGameIsNotRunning()
    {
        _focus.GameIsForeground = false;
        _focus.GameIsRunning = false;

        var state = Pipeline().Tick();

        Assert.Equal(EngineStatus.GameNotFocused, state.Status);
        Assert.Equal("Star Citizen is not running", state.StatusDetail);
        Assert.Equal(0, _frames.Calls);
    }

    [Fact]
    public void ForegroundProbe_DefaultsToRunning()
    {
        IForegroundProbe probe = new MinimalProbe();
        Assert.True(probe.GameIsRunning);
    }

    private sealed class MinimalProbe : IForegroundProbe
    {
        public bool GameIsForeground => false;
    }

    [Fact]
    public void NullFrame_IsCannotCapture_AndReadersAreNotCalled()
    {
        _frames.Next = null;

        var state = Pipeline().Tick();

        Assert.Equal(EngineStatus.CannotCapture, state.Status);
        Assert.Equal("Cannot capture the screen", state.StatusDetail);
        Assert.Equal(0, _pings.Calls);
        Assert.Equal(0, _panel.Calls);
        Assert.Empty(state.Pings);
        Assert.Null(state.Panel);
    }

    [Fact]
    public void LowResolutionFrame_IsResolutionTooLow_AndReadersAreNotCalled()
    {
        _frames.Next = OfHeight(1000); // below the 1080 default gate
        _pings.Readings = [Number(3200)];
        _panel.Reading = RockB();

        var state = Pipeline().Tick();

        Assert.Equal(EngineStatus.ResolutionTooLow, state.Status);
        Assert.Equal("Resolution too low to read reliably (1000 px; minimum 1080 px)", state.StatusDetail);
        Assert.Equal(1, _frames.Calls);
        Assert.Equal(0, _pings.Calls);
        Assert.Equal(0, _panel.Calls);
        Assert.Empty(state.Pings);
        Assert.Null(state.Panel);
        Assert.Empty(state.NewAlerts);
        Assert.Equal(0, state.Health.PingsRead);
    }

    [Fact]
    public void NotFocused_WinsOverALowResolutionFrame_AndCaptureIsNotCalled()
    {
        _focus.GameIsForeground = false;
        _frames.Next = OfHeight(1000); // below the 1080 default gate

        var state = Pipeline().Tick();

        Assert.Equal(EngineStatus.GameNotFocused, state.Status);
        Assert.Equal(0, _frames.Calls);
        Assert.Equal(0, _pings.Calls);
        Assert.Equal(0, _panel.Calls);
    }

    [Fact]
    public void ResolutionTooLow_LeavesHealthUntouched()
    {
        _pings.Readings = [Number(3200), new PingReading(PingReadKind.Unclear, FarFromCentre)];
        _panel.Reading = RockB();
        var pipeline = Pipeline();
        var before = pipeline.Tick().Health;
        Assert.Equal(2, before.PingsRead);

        _frames.Next = OfHeight(1000); // below the 1080 default gate
        var low1 = pipeline.Tick();
        var low2 = pipeline.Tick();

        Assert.Equal(EngineStatus.ResolutionTooLow, low1.Status);
        Assert.Equal(before, low1.Health);
        Assert.Equal(before, low2.Health);
    }

    [Theory]
    [InlineData(2160)]
    [InlineData(2158)]
    [InlineData(2080)] // a windowed or maximised game on a 4K screen: client height below 2160
    [InlineData(2000)] // exactly the default minimum
    public void FrameAtOrNearReferenceHeight_ReadsNormally(int height)
    {
        _frames.Next = OfHeight(height);
        _pings.Readings = [Number(3200)];

        var state = Pipeline().Tick();

        Assert.Equal(EngineStatus.Active, state.Status);
        Assert.Null(state.StatusDetail);
        Assert.Equal(1, _pings.Calls);
        Assert.Equal(1, _panel.Calls);
        Assert.Single(state.Pings);
    }

    [Fact]
    public void MinReadableHeight_ComesFromSettings()
    {
        _settings.MinReadableHeight = 1400;
        _frames.Next = OfHeight(1440);

        Assert.Equal(EngineStatus.Active, Pipeline().Tick().Status);

        _settings.MinReadableHeight = 1500;

        var state = Pipeline().Tick();
        Assert.Equal(EngineStatus.ResolutionTooLow, state.Status);
        Assert.Equal("Resolution too low to read reliably (1440 px; minimum 1500 px)", state.StatusDetail);
    }

    [Theory]
    [InlineData(2160, 2000, true)]
    [InlineData(2080, 2000, true)]
    [InlineData(2000, 2000, true)]
    [InlineData(1999, 2000, false)]
    [InlineData(1440, 2000, false)]
    [InlineData(1080, 0, true)]
    [InlineData(0, 2000, false)]
    public void ResolutionGate_IsReadable_AtOrAboveTheMinimum(int height, int min, bool expected) =>
        Assert.Equal(expected, ResolutionGate.IsReadable(height, min));

    [Fact]
    public void EngineStatus_ResolutionTooLow_IsTheLastValue()
    {
        Assert.Equal(
            [EngineStatus.Active, EngineStatus.GameNotFocused, EngineStatus.CannotCapture, EngineStatus.ReaderError, EngineStatus.ResolutionTooLow],
            Enum.GetValues<EngineStatus>());
    }

    [Fact]
    public void ThrowingPingReader_IsReaderError_WithMessage_AndCountedInHealth()
    {
        _pings.Throw = new InvalidOperationException("OCR engine missing");
        var pipeline = Pipeline();

        var state = pipeline.Tick();

        Assert.Equal(EngineStatus.ReaderError, state.Status);
        Assert.Equal("OCR engine missing", state.StatusDetail);
        Assert.Empty(state.Pings);
        Assert.Null(state.Panel);
        Assert.Empty(state.NewAlerts);
        Assert.Equal(1, state.Health.PingsUnclear);
    }

    [Fact]
    public void ThrowingPanelReader_IsReaderError()
    {
        _panel.Throw = new InvalidOperationException("panel blew up");

        var state = Pipeline().Tick();

        Assert.Equal(EngineStatus.ReaderError, state.Status);
        Assert.Equal("panel blew up", state.StatusDetail);
    }

    [Fact]
    public void ThrowingCaptureOrProbe_IsReaderError()
    {
        _frames.Throw = new InvalidOperationException("capture lost");
        Assert.Equal("capture lost", Pipeline().Tick().StatusDetail);

        _frames.Throw = null;
        _focus.Throw = new InvalidOperationException("no window");
        var state = Pipeline().Tick();
        Assert.Equal(EngineStatus.ReaderError, state.Status);
        Assert.Equal("no window", state.StatusDetail);
    }

    [Fact]
    public void ReaderError_KeepsAlertMemory()
    {
        _settings.TargetOres.Add("Savrilium");
        _pings.Readings = [Number(3200)];
        var pipeline = Pipeline();

        Assert.Single(Twice(pipeline).NewAlerts);
        _pings.Throw = new InvalidOperationException("flicker");
        Assert.Empty(pipeline.Tick().NewAlerts);
        _pings.Throw = null;

        var pending = pipeline.Tick(); // a failed tick is not a read: the next read needs a second one again
        var after = pipeline.Tick();

        Assert.Equal(TagKind.Unsure, Assert.Single(pending.Pings).Tag.Kind);
        Assert.Equal(EngineStatus.Active, after.Status);
        Assert.Equal(TagKind.Target, Assert.Single(after.Pings).Tag.Kind);
        Assert.Empty(after.NewAlerts);
    }

    [Fact]
    public void LogWriteFailure_KeepsStatusActive_AndTheAlert()
    {
        _settings.TargetOres.Add("Savrilium");
        _settings.QualityThreshold = 590;
        _pings.Readings = [Number(3200)];
        _panel.Reading = RockB();
        var pipeline = Pipeline();
        _log.Dispose(); // every write now throws ObjectDisposedException

        Assert.False(pipeline.Tick().LogFaulted); // the first read only waits for a second one: nothing written
        var state = pipeline.Tick();
        var next = pipeline.Tick();

        Assert.Equal(EngineStatus.Active, state.Status);
        Assert.Null(state.StatusDetail);
        Assert.True(state.LogFaulted);
        Assert.Single(state.Pings);
        Assert.NotNull(state.Panel?.Summary);
        Assert.Equal(
            [new Alert(AlertKind.TargetFound, "Savrilium", null), new Alert(AlertKind.QualityHit, "Bexalite, 597", "Bexalite, 597")],
            state.NewAlerts);
        Assert.Equal(EngineStatus.Active, next.Status);
        Assert.True(next.LogFaulted);
        Assert.Empty(next.NewAlerts);
    }

    [Fact]
    public void HealthyLog_IsNotFaulted()
    {
        _pings.Readings = [Number(3200)];

        Assert.False(Pipeline().Tick().LogFaulted);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void LogIoFailure_SetsLogFaulted_StatusActive_AlertIntact(Type exceptionType)
    {
        _settings.TargetOres.Add("Savrilium");
        _pings.Readings = [Number(3200)];
        _logThrow = (Exception)Activator.CreateInstance(exceptionType, "disk full")!;

        var state = Twice(Pipeline());

        Assert.Equal(EngineStatus.Active, state.Status);
        Assert.True(state.LogFaulted);
        Assert.Equal([new Alert(AlertKind.TargetFound, "Savrilium", null)], state.NewAlerts);
        Assert.Empty(_log.Entries);
    }

    [Fact]
    public void AfterLogFailure_NoWriteWithin30s_ThenRetried_AndSuccessClearsLogFaulted()
    {
        _pings.Readings = [Number(3200)];
        var pipeline = Pipeline();

        _logThrow = new IOException("disk full");
        Assert.True(Twice(pipeline).LogFaulted);
        _logThrow = null; // the log works again, but the pipeline must not try yet

        _now += TimeSpan.FromSeconds(10);
        _pings.Readings = [Number(3200), Number(3600, FarFromCentre)];
        var during = pipeline.Tick();
        _now += TimeSpan.FromMilliseconds(19_900);
        var stillDuring = pipeline.Tick();

        Assert.Equal(EngineStatus.Active, during.Status);
        Assert.True(during.LogFaulted);
        Assert.True(stillDuring.LogFaulted);
        Assert.Empty(_log.Entries);

        _now += TimeSpan.FromMilliseconds(100); // exactly 30 s after the failure
        var after = pipeline.Tick();

        Assert.False(after.LogFaulted);
        Assert.Equal([3200, 3600], _log.Entries.Select(e => e.Signature!.Value).Order());
    }

    [Fact]
    public void NonIoExceptionFromTheLog_IsReaderError()
    {
        _pings.Readings = [Number(3200)];
        _logThrow = new InvalidOperationException("log clock broke");

        var state = Twice(Pipeline());

        Assert.Equal(EngineStatus.ReaderError, state.Status);
        Assert.Equal("log clock broke", state.StatusDetail);
        Assert.False(state.LogFaulted);
    }

    [Fact]
    public void ReaderError_WithEmptyMessage_FallsBackToTheExceptionTypeName()
    {
        _pings.Throw = new InvalidOperationException("");

        var state = Pipeline().Tick();

        Assert.Equal(EngineStatus.ReaderError, state.Status);
        Assert.Equal(nameof(InvalidOperationException), state.StatusDetail);
    }

    [Fact]
    public void ActiveTick_HasNoStatusDetail()
    {
        var state = Pipeline().Tick();

        Assert.Equal(EngineStatus.Active, state.Status);
        Assert.Null(state.StatusDetail);
        Assert.Empty(state.Pings);
        Assert.Null(state.Panel);
    }

    // ---- Panel ----

    [Fact]
    public void ValidPanel_WithPriceBook_HasRowValues_NoneForInert()
    {
        _book = PriceBook.FromUexJson(PricesJson, FetchedAt);
        _panel.Reading = RockB();

        var panel = Twice(Pipeline()).Panel;

        Assert.NotNull(panel);
        Assert.True(panel.Validation.IsValid);
        Assert.NotNull(panel.Summary);
        Assert.Equal(5.69, panel.Summary.Rows[0].Scu);
        Assert.Equal(5, panel.RowValues.Count);
        // No station data: best default yield 93 %. 5.69 x 28567 x 0.93 = 151,168
        Assert.Equal("151k", panel.RowValues[0]);
        Assert.Null(panel.RowValues[4]);
    }

    [Fact]
    public void RowValues_UseTheStationModifier_AtLevski()
    {
        _book = PriceBook.FromUexJson(PricesJson, FetchedAt);
        _yields = StationModifiers.FromUexJson(RefineryYieldTests.FixtureJson(), FetchedAt);
        _panel.Reading = RockB();

        var panel = Twice(Pipeline()).Panel;

        // Bexalite at Levski: 93 + 8 capped at 100. 5.69 x 28567 = 162,546
        Assert.Equal("163k", panel!.RowValues[0]);
        // Gold at Levski: 93 + 5 = 98 %. 3.63 % of 57.65 = 2.09 SCU x 28629 x 0.98
        var goldScu = panel.Summary!.Rows[2].Scu;
        Assert.Equal(SellValue.Format(SellValue.Estimate(goldScu, 28629m, 98)), panel.RowValues[2]);
    }

    [Fact]
    public void RowValues_UseTheRefineryYield()
    {
        _book = PriceBook.FromUexJson(PricesJson, FetchedAt);
        _settings.StationModifierOverrides[RefineryMethods.DefaultStation] =
            new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["Bexalite"] = -43 };
        _panel.Reading = RockB();

        var panel = Twice(Pipeline()).Panel;

        // 93 - 43 = 50 %. 5.69 x 0.5 x 28567 = 81,273
        Assert.Equal("81k", panel!.RowValues[0]);
    }

    [Fact]
    public void ThrowingYields_IsTreatedAsNoData_NotReaderError()
    {
        _book = PriceBook.FromUexJson(PricesJson, FetchedAt);
        _yieldsThrow = new InvalidOperationException("yields broke");
        _panel.Reading = RockB();

        var state = Twice(Pipeline());

        Assert.Equal(EngineStatus.Active, state.Status);
        Assert.Equal("151k", state.Panel!.RowValues[0]);
    }

    [Fact]
    public void ValidPanel_WithoutPriceBook_HasNoValueText()
    {
        _book = null;
        _panel.Reading = RockB();

        var panel = Twice(Pipeline()).Panel;

        Assert.NotNull(panel?.Summary);
        Assert.Equal(5, panel.RowValues.Count);
        Assert.All(panel.RowValues, Assert.Null);
    }

    [Fact]
    public void ValidPanel_WithSellValueOff_HasNoValueText()
    {
        _book = PriceBook.FromUexJson(PricesJson, FetchedAt);
        _settings.ShowSellValue = false;
        _panel.Reading = RockB();

        var panel = Twice(Pipeline()).Panel;

        Assert.All(panel!.RowValues, Assert.Null);
    }

    [Fact]
    public void OreWithoutPrice_HasNoValueText()
    {
        _book = PriceBook.FromUexJson("""{"status":"ok","data":[{"name":"Gold","price_sell":28629}]}""", FetchedAt);
        _panel.Reading = RockB();

        var panel = Twice(Pipeline()).Panel;

        Assert.Null(panel!.RowValues[0]);
        Assert.NotNull(panel.RowValues[2]);
    }

    [Fact]
    public void InvalidPanel_HasNoSummary_NoAlerts_NoLogRow()
    {
        _settings.QualityThreshold = 500;
        _book = PriceBook.FromUexJson(PricesJson, FetchedAt);
        _panel.Reading = RockB(totalScu: null);

        var state = Pipeline().Tick();

        Assert.NotNull(state.Panel);
        Assert.False(state.Panel.Validation.IsValid);
        Assert.Null(state.Panel.Summary);
        Assert.Equal(5, state.Panel.RowValues.Count);
        Assert.All(state.Panel.RowValues, Assert.Null);
        Assert.Empty(state.NewAlerts);
        Assert.Equal(0, PanelRows());
        Assert.Equal(1, state.Health.PanelsFound);
        Assert.Equal(0, state.Health.PanelsValid);
    }

    [Fact]
    public void ValidPanel_RaisesQualityAlerts()
    {
        _settings.QualityThreshold = 590;
        _panel.Reading = RockB();

        var state = Twice(Pipeline());

        Assert.Equal([new Alert(AlertKind.QualityHit, "Bexalite, 597", "Bexalite, 597")], state.NewAlerts);
    }

    [Fact]
    public void SamePanel_OverFiveTicks_IsLoggedOnce()
    {
        _panel.Reading = RockB();
        var pipeline = Pipeline();

        for (var i = 0; i < 5; i++)
            pipeline.Tick();

        Assert.Equal(5, PanelRows()); // one row per composition row, written once
    }

    [Fact]
    public void ValidInvalidValid_SameRock_SecondValidPanelAlertsNothing_AndIsNotLoggedAgain()
    {
        _settings.QualityThreshold = 590;
        var pipeline = Pipeline();

        _panel.Reading = RockB();
        var first = Twice(pipeline);
        _panel.Reading = RockB(totalScu: null);
        var invalid = pipeline.Tick();
        _panel.Reading = RockB();
        var second = Twice(pipeline);

        Assert.Single(first.NewAlerts);
        Assert.Empty(invalid.NewAlerts);
        Assert.Empty(second.NewAlerts);
        Assert.Equal(5, PanelRows());
    }

    [Fact]
    public void SameRock_WhosePanelMovesOnScreen_IsNotLoggedAgain()
    {
        var pipeline = Pipeline();

        _panel.Reading = RockB();
        pipeline.Tick();
        pipeline.Tick();
        _panel.Reading = RockB() with { Bounds = new PixelRect(101, 99, 400, 501) }; // HUD sway, 1 px rounding
        pipeline.Tick();
        pipeline.Tick();

        Assert.Equal(5, PanelRows());
    }

    [Fact]
    public void DifferentPanel_IsLoggedAgain()
    {
        var pipeline = Pipeline();

        _panel.Reading = RockB();
        Twice(pipeline);
        _panel.Reading = RockB() with { MassKg = 9999 };
        Twice(pipeline);

        Assert.Equal(10, PanelRows());
    }

    // ---- AlertEngine gap carried from Task 6 ----

    [Fact]
    public void AlertEngine_TargetTagWithNullNumber_FiresNothing()
    {
        var engine = new AlertEngine(() => new Settings());
        var result = new PingResult(PingState.Match, NearCentre, null, [], null);

        var alerts = engine.OnPings([(result, new TagView(TagKind.Target, "Savrilium"))]);

        Assert.Empty(alerts);
    }

    // ---- Fakes ----

    // Shared by all tests: the fake readers never look at the pixels.
    private static readonly Frame Uhd = new(3840, 2160, new byte[3840 * 2160 * 4]);

    private static Frame OfHeight(int height) => new(3840, height, new byte[3840 * height * 4]);

    private sealed class FakeFrames : IFrameSource
    {
        public Frame? Next { get; set; } = Uhd;
        public Exception? Throw { get; set; }
        public int Calls { get; private set; }

        public Frame? Capture()
        {
            Calls++;
            if (Throw is not null)
                throw Throw;
            return Next;
        }
    }

    private sealed class FakePings : IPingReader
    {
        public IReadOnlyList<PingReading> Readings { get; set; } = [];
        public Exception? Throw { get; set; }
        public int Calls { get; private set; }

        public IReadOnlyList<PingReading> Read(Frame f)
        {
            Calls++;
            if (Throw is not null)
                throw Throw;
            return Readings;
        }
    }

    private sealed class FakePacedPanel : IPacedPanelReader
    {
        public PanelReading? Reading { get; set; }
        public bool Rest { get; set; }
        public int Calls { get; private set; }
        public bool MayRest { get; set; } = true;
        public bool LastLookRested { get; private set; }

        public PanelReading? Read(Frame f)
        {
            Calls++;
            LastLookRested = Rest && MayRest;
            return LastLookRested ? null : Reading;
        }
    }

    private sealed class FakePanel : IPanelReader
    {
        public PanelReading? Reading { get; set; }
        public Exception? Throw { get; set; }
        public int Calls { get; private set; }

        public PanelReading? Read(Frame f)
        {
            Calls++;
            if (Throw is not null)
                throw Throw;
            return Reading;
        }
    }

    private sealed class FakeFocus : IForegroundProbe
    {
        private bool _foreground = true;
        public Exception? Throw { get; set; }
        public bool GameIsRunning { get; set; } = true;

        public bool GameIsForeground
        {
            get => Throw is null ? _foreground : throw Throw;
            set => _foreground = value;
        }
    }
}
