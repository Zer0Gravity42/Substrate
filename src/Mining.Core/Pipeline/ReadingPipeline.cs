using Mining.Core.Alerts;
using Mining.Core.Analysis;
using Mining.Core.Config;
using Mining.Core.Health;
using Mining.Core.Logging;
using Mining.Core.Ores;
using Mining.Core.Overlay;
using Mining.Core.Pricing;
using Mining.Core.Reading;

namespace Mining.Core.Pipeline;

/// <summary>
/// One pass of capture, read, interpret, alert and log per <see cref="Tick"/>. Health counts every
/// non-ship ping and every panel seen on each tick. A ping number or a valid panel is shown, alerted and
/// logged only when the next read agrees (<see cref="ReadConfirmer"/>); until then it shows as "Reading…".
/// The session log gets each distinct reading once
/// (a ping number until it has been off screen for <see cref="AlertEngine.ForgetAfter"/>, a valid panel until
/// a different rock is read; see <see cref="PanelKeys.Rock"/>).
/// A failed log write (I/O, access or disposed) sets <see cref="OverlayState.LogFaulted"/>, keeps the tick
/// Active and pauses all log writes for <see cref="LogRetryDelay"/>; the next successful write clears it.
/// Not thread-safe: call Tick from one thread.
/// </summary>
public sealed class ReadingPipeline
{
    public const string GameNotFocusedText = "Star Citizen is not the active window";

    /// <summary>The <see cref="EngineStatus.GameNotFocused"/> detail when there is no game process at all.</summary>
    public const string GameNotRunningText = "Star Citizen is not running";
    public const string CannotCaptureText = "Cannot capture the screen";

    public static readonly TimeSpan LogRetryDelay = TimeSpan.FromSeconds(30);

    private static readonly IReadOnlyList<PingView> NoPings = Array.Empty<PingView>();
    private static readonly IReadOnlyList<Alert> NoAlerts = Array.Empty<Alert>();
    private static readonly IReadOnlySet<string> NoTargets = new HashSet<string>();

    private readonly IFrameSource _frames;
    private readonly IPingReader _pings;
    private readonly IPanelReader _panel;
    private readonly IForegroundProbe _focus;
    private readonly OreCatalog _catalog;
    private readonly Func<Settings> _settings;
    private readonly Func<PriceBook?> _prices;
    private readonly Func<StationModifiers?> _yields;
    private readonly Func<MarketBook?> _market;
    private readonly AlertEngine _alerts;
    private readonly SessionLog _log;
    private readonly ReaderHealth _health;
    private readonly Func<DateTime> _clock;
    private readonly ReadConfirmer _confirm = new();
    private readonly PanelSteadier _steady = new();
    private readonly RockHold _hold;
    private readonly RockViewHold _view = new();
    private readonly RockLookSchedule? _schedule; // null: a full panel look on every tick (tests, the harness)
    private readonly Func<bool>? _panelsWanted; // null: a rock panel is always looked for
    private PanelView? _shown; // the panel shown after the last full look

    private readonly PresenceMemory<int> _loggedPingNumbers = new(AlertEngine.ForgetAfter);
    private string? _loggedPanelKey;
    private bool _logFaulted;
    private DateTime? _logRetryAt;

    public ReadingPipeline(IFrameSource frames, IPingReader pings, IPanelReader panel, IForegroundProbe focus, OreCatalog catalog,
        Func<Settings> settings, Func<PriceBook?> prices, Func<StationModifiers?> yields, AlertEngine alerts, SessionLog log, ReaderHealth health, Func<DateTime> clock,
        Func<MarketBook?>? market = null, OreQualities? qualities = null, RockLookSchedule? lookSchedule = null, Func<bool>? panelsWanted = null)
    {
        _schedule = lookSchedule;
        _panelsWanted = panelsWanted;
        _market = market ?? (() => null);
        // Qualities are checked against each ore's own values only where a table is given (the app gives its own).
        _hold = new RockHold(catalog, qualities);
        _frames = frames ?? throw new ArgumentNullException(nameof(frames));
        _pings = pings ?? throw new ArgumentNullException(nameof(pings));
        _panel = panel ?? throw new ArgumentNullException(nameof(panel));
        _focus = focus ?? throw new ArgumentNullException(nameof(focus));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _prices = prices ?? throw new ArgumentNullException(nameof(prices));
        _yields = yields ?? throw new ArgumentNullException(nameof(yields));
        _alerts = alerts ?? throw new ArgumentNullException(nameof(alerts));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _health = health ?? throw new ArgumentNullException(nameof(health));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>Never throws: any failure becomes <see cref="EngineStatus.ReaderError"/> with the message as detail.</summary>
    public OverlayState Tick()
    {
        try
        {
            return Read();
        }
        catch (Exception ex)
        {
            // A failed read counts as an unclear ping. Alert and log memory are left as they were,
            // so a one-tick failure does not re-fire alerts or re-log readings.
            _health.RecordPing(unclear: true);
            return Idle(EngineStatus.ReaderError, string.IsNullOrEmpty(ex.Message) ? ex.GetType().Name : ex.Message);
        }
    }

    private OverlayState Read()
    {
        if (!_focus.GameIsForeground)
            return Idle(EngineStatus.GameNotFocused, _focus.GameIsRunning ? GameNotFocusedText : GameNotRunningText);

        var started = _clock();
        var frame = _frames.Capture();
        if (frame is null)
            return Idle(EngineStatus.CannotCapture, CannotCaptureText);

        var settings = _settings() ?? throw new InvalidOperationException("Settings provider returned null.");
        if (!ResolutionGate.IsReadable(frame.Height, settings.MinReadableHeight))
            return Idle(EngineStatus.ResolutionTooLow, ResolutionGate.TooLowText(frame.Height, settings.MinReadableHeight));

        var readings = _pings.Read(frame) ?? [];
        var read = InterpretPings(readings, frame, settings);

        // The rock panel gets a full look on the schedule's ticks only (the reference's lookForRock); the pings every tick.
        // A tick with no look (skipped, or the reader rested) changes nothing about the rock: the panel stays as shown.
        var looking = _schedule?.Skip(started, _panelsWanted?.Invoke() ?? true) != true;
        PanelReading? looked = null;
        if (looking)
        {
            if (_panel is IPacedPanelReader paced && _schedule is not null)
                paced.MayRest = _schedule.MayRest;
            looked = _panel.Read(frame);
            looking = _panel is not IPacedPanelReader { LastLookRested: true };
        }

        PanelView? panel;
        PanelView? readPanel = null;
        ReadDoubt? doubt = null;
        if (looking)
        {
            // A panel from a reader that names its seat is settled over several looks first (the reference method).
            var steadied = looked is { Seat: not '\0' };
            var settled = steadied ? _steady.Add(looked) : looked;
            var panelReading = steadied ? _hold.Check(settled) : looked;
            // The look was hard for the reader (corrected, held back, or labels with no figures): a frame worth keeping for training.
            doubt = ReadDoubt.Of(looked, settled, panelReading);
            readPanel = panelReading is null ? null : BuildPanel(panelReading, settings);

            // The rock's panel stays on view while its labels are seen, and for a few empty looks after (the reference method).
            var labelsSeen = looked is not null;
            panel = _view.Apply(_confirm.Panel(readPanel, steadied, labelsSeen), labelsSeen, read.Count > 0);
            _shown = panel;

            var figuresRead = looked is not null && !ReadDoubt.NoFigureRead(looked);
            _schedule?.Looked(started, figuresRead, labelsSeen, settling: figuresRead && steadied && (settled is null || panelReading is null));
        }
        else
        {
            // A signature read while the view holds a rock whose last look found nothing: the player is scanning again.
            if (read.Count > 0 && _view.SignatureRead())
                _shown = null;
            panel = _shown;
        }
        RecordHealth(read, readPanel, started); // what the reader read, before the two-agreeing-reads rule

        // A number or a valid panel is shown, alerted and logged only when the next read agrees.
        var pings = _confirm.Pings(read, settings.TargetOres, started);

        var alerts = new List<Alert>();
        alerts.AddRange(_alerts.OnPings(pings.Select(p => (p.Result, p.Tag)).ToList()));
        alerts.AddRange(_alerts.OnPanel(panel?.Reading, panel?.Validation, panel?.Summary));

        LogPings(pings, started);
        LogPanel(panel, started);
        _health.RecordLatency(_clock() - started);

        return new OverlayState(EngineStatus.Active, null, pings, panel, _health.Snapshot(),
            alerts.Count == 0 ? NoAlerts : alerts, _logFaulted, doubt);
    }

    private OverlayState Idle(EngineStatus status, string? detail)
    {
        _shown = null;
        _confirm.Reset(); // nothing was read: the next read starts a new pair
        _steady.Reset();
        _view.Reset();
        return new(status, detail, NoPings, null, _health.Snapshot(), NoAlerts, _logFaulted);
    }

    private IReadOnlyList<PingView> InterpretPings(IReadOnlyList<PingReading> readings, Frame frame, Settings settings)
    {
        if (readings.Count == 0)
            return NoPings;

        var targets = (IReadOnlySet<string>?)settings.TargetOres ?? NoTargets;
        var centreX = frame.Width / 2.0;
        var centreY = frame.Height / 2.0;

        return readings
            .Where(r => r is not null)
            .Select(r =>
            {
                var result = PingInterpreter.Interpret(r, _catalog);
                return new PingView(result, TagDecider.Decide(result, targets));
            })
            .OrderBy(v => DistanceSquared(v.Result.Bounds, centreX, centreY))
            .ToList();
    }

    private static double DistanceSquared(PixelRect r, double x, double y)
    {
        var dx = r.X + r.Width / 2.0 - x;
        var dy = r.Y + r.Height / 2.0 - y;
        return dx * dx + dy * dy;
    }

    private PanelView BuildPanel(PanelReading reading, Settings settings)
    {
        var validation = PanelValidator.Validate(reading, _catalog);
        var rowCount = reading.Rows?.Count ?? 0;
        if (!validation.IsValid)
            return new PanelView(reading, validation, null, new string?[rowCount]);

        var summary = MostProfitable(ScuCalculator.Summarise(reading, _catalog), settings);
        var values = new string?[summary.Rows.Count];
        MarketFigure?[]? markets = null;
        var book = settings.ShowSellValue ? _prices() : null;
        var mode = settings.PriceMode;
        var market = settings.ShowSellValue && mode != PriceMode.InGame ? MarketListings() : null;
        if (book is not null || market is not null)
        {
            var yields = StationYields();
            for (var i = 0; i < values.Length; i++)
            {
                var row = summary.Rows[i];
                if (row.IsInert)
                    continue;
                var yieldPercent = RefineryYield.PercentFor(row.OreName, settings, yields);
                var inGame = book?.RefinedPricePerScu(row.OreName);
                var figure = market is null ? null : MarketFor(row, market, inGame, mode, yieldPercent);
                if (figure is not null)
                    (markets ??= new MarketFigure?[values.Length])[i] = figure;

                // The market figure replaces the in-game one only in MarketOnly, and only when it exists.
                if (figure is { ReplacesInGame: true })
                    values[i] = figure.Text;
                else if (inGame is decimal price)
                    values[i] = SellValue.Format(SellValue.Estimate(row.Scu, price, yieldPercent));
            }
        }
        return new PanelView(reading, validation, summary, values, markets);
    }

    /// <summary>
    /// Makes the summary's Top the row worth the most aUEC refined (its SCU × the yield × the in-game price per SCU), so it
    /// is the most profitable ore, not just the biggest. Rows with no price are left out; with no priced row at all the
    /// largest-SCU pick stands.
    /// </summary>
    private PanelSummary MostProfitable(PanelSummary summary, Settings settings)
    {
        var book = _prices();
        if (book is null)
            return summary;
        var yields = StationYields();
        ScuRow? best = null;
        var bestValue = 0m;
        foreach (var row in summary.Rows)
        {
            if (row.IsInert || book.RefinedPricePerScu(row.OreName) is not decimal price)
                continue;
            var value = SellValue.Estimate(row.Scu, price, RefineryYield.PercentFor(row.OreName, settings, yields));
            if (value > bestValue)
                (best, bestValue) = (row, value);
        }
        return best is null ? summary : summary with { Top = best };
    }

    /// <summary>
    /// The row's market figure, or null: no typical price (fewer than three listings in range, or a price
    /// spread over <see cref="MarketBook.MaxSpread"/>×); a typical price over
    /// <see cref="MarketBook.MaxInGameMultiple"/>× the in-game one (any mode; the cap cannot apply without an
    /// in-game price); or, when shown beside the in-game figure, no in-game price or a typical price under
    /// <see cref="MarketBook.ShowAtMultiple"/>× the in-game one.
    /// </summary>
    private static MarketFigure? MarketFor(ScuRow row, MarketBook market, decimal? inGame, PriceMode mode, double yieldPercent)
    {
        if (market.TypicalPerScu(row.OreName, row.Quality) is not decimal typical)
            return null;
        if (inGame is decimal cap && typical > MarketBook.MaxInGameMultiple * cap)
            return null; // far more likely a whole-lot price than a market
        var replaces = mode == PriceMode.MarketOnly;
        if (!replaces && (inGame is not decimal price || typical < MarketBook.ShowAtMultiple * price))
            return null;
        var value = SellValue.Estimate(row.Scu, typical, yieldPercent);
        return new MarketFigure(typical, value, SellValue.Format(value), market.ListingsFor(row.OreName, row.Quality), replaces);
    }

    /// <summary>The player-market listings, or null when there are none or the provider throws (the in-game figure then stands alone).</summary>
    private MarketBook? MarketListings()
    {
        try
        {
            return _market();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The station modifiers, or null when the provider has none or throws (yield then uses no modifier).</summary>
    private StationModifiers? StationYields()
    {
        try
        {
            return _yields();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void LogPings(IReadOnlyList<PingView> pings, DateTime now)
    {
        foreach (var ping in pings)
        {
            if (ping.Result.State != PingState.Ship && ping.Result.Number is int seen)
                _loggedPingNumbers.Refresh(seen, now);
        }
        _loggedPingNumbers.Prune(now);

        foreach (var ping in pings)
        {
            if (ping.Result.State == PingState.Ship || ping.Result.Number is not int number)
                continue;
            if (!_loggedPingNumbers.Contains(number) && TryWrite(() => _log.LogPing(ping.Result), now))
                _loggedPingNumbers.Add(number, now);
        }
    }

    private void LogPanel(PanelView? panel, DateTime now)
    {
        if (panel?.Summary is not { } summary)
            return;

        var key = PanelKeys.Rock(panel.Reading);
        if (key != _loggedPanelKey && TryWrite(() => _log.LogPanel(summary), now))
            _loggedPanelKey = key;
    }

    /// <summary>
    /// A failed log write (I/O, access, disposed) skips that row, leaves the last-logged memory unchanged
    /// so the reading is tried again later, sets LogFaulted and pauses all writes for <see cref="LogRetryDelay"/>.
    /// It never fails the tick, so alerts already raised reach the overlay. Other exceptions go to Tick's handler.
    /// </summary>
    private bool TryWrite(Action write, DateTime now)
    {
        if (_logRetryAt is { } retryAt && now < retryAt)
            return false;

        try
        {
            write();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            _logFaulted = true;
            _logRetryAt = now + LogRetryDelay;
            return false;
        }

        _logFaulted = false;
        _logRetryAt = null;
        return true;
    }

    private void RecordHealth(IReadOnlyList<PingView> pings, PanelView? panel, DateTime now)
    {
        foreach (var ping in pings)
        {
            if (ping.Result.State != PingState.Ship)
                _health.RecordPingTag(ping.Result.Bounds, unclear: ping.Result.State == PingState.Unclear, now);
        }
        if (panel is not null)
            _health.RecordPanel(panel.Validation.IsValid);
    }
}
