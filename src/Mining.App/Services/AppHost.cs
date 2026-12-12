using System.Net.Http;
using System.Windows.Threading;
using Mining.App.Overlay;
using Mining.App.ViewModels;
using Mining.Core.Alerts;
using Mining.Core.Config;
using Mining.Core.Health;
using Mining.Core.Logging;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Pricing;
using Mining.Core.Overlay;
using Mining.Core.Reading;
using Mining.Core.Refining;
using Mining.Reader.Capture;
using Mining.Reader.Hud;
using Mining.Reader.Refinery;

namespace Mining.App.Services;

/// <summary>
/// Wires the app together: settings, prices, session log, readers, the pipeline and the read loop
/// (about 5 ticks a second, never queued, off the UI thread), plus hotkeys once the window exists.
/// Every step that can fail degrades to a message in the app window instead of a crash.
/// </summary>
public sealed class AppHost : IDisposable
{
    /// <summary>
    /// 200 ms. A 100 ms tick was measured (universal reader Task 6a, Release, 4K, Star Citizen running) and not adopted:
    /// the ping read alone is fast enough (two-reader, typical frame, 4 reader threads: 43 ms median, 58 ms p90), but a
    /// whole read is the capture (43-52 ms) + the ping read + the panel read (19 ms), about 105 ms median and 135 ms p90.
    /// At 100 ms the single-flight loop would run back to back (busy beside the game) for about 40 ms less time to
    /// display (333 against 372 ms median, timed replay).
    /// </summary>
    public static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(200);
    public static readonly TimeSpan PriceRefreshInterval = TimeSpan.FromMinutes(30);

    /// <summary>How often the game's log is checked for new blueprints while the app runs (only what was added is read).</summary>
    public static readonly TimeSpan GameLogPollInterval = TimeSpan.FromSeconds(5);

    private readonly Dispatcher _dispatcher;
    private readonly AppPaths _paths;
    private readonly SettingsHub _settings;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly PriceService _prices;
    private readonly StationModifierService _yields;
    private readonly LastFrameSource? _frames;
    private readonly SessionLog? _log;
    private readonly ReadLoop? _loop;
    private readonly ReadingRecorder? _recorder;
    private readonly HudColourTracker? _hud;
    private readonly MisreadSaver _misreads;
    private readonly TrainingCaptureSaver _training = new(() => DateTime.UtcNow, TrainingCaptureSaver.AppVersion(typeof(AppHost).Assembly));
    private RecordingPingReader? _recordedPings;
    private readonly ReaderStartup? _readers;
    private readonly DispatcherTimer _tickTimer;
    private readonly DispatcherTimer _priceTimer;
    private readonly DispatcherTimer _logTimer;
    private Mining.Core.Ores.OwnedBlueprintBook? _owned;
    private readonly Mining.Core.Logging.GameLogLocation _location = new();
    private readonly Mining.Core.Logging.GameLogShipWatcher _shipWatcher = new();
    /// <summary>The class of the ship the log last named as the player's own (null until it does); read on the read thread, set on the UI thread.</summary>
    private volatile string? _logShipClass;
    /// <summary>The ship the log last had the player boarding or acting in, as the crew channel or the ship class names it (null until it does).</summary>
    private volatile string? _logSeatShip;
    /// <summary>The player is in that ship: the crew channel was joined or a route picked, and not since left, released or the main menu.</summary>
    private volatile bool _logInSeat;
    private string? _liveFolder;
    private bool _logScanBusy;
    private int _logPolls;
    private readonly CancellationTokenSource _stop = new();
    private Hotkeys? _hotkeys;
    private KeyboardListener? _listener;
    private string? _listenerProblem;
    private bool _listenerStopped; // the listener started, then its loop failed (_listenerProblem says why)
    private IReadOnlyList<HotkeyFailure> _hotkeyFailures = [];
    private readonly HotkeyRouter _hotkeyRouter = new();
    private readonly ReaderCapture? _capture;
    private WgcFrameSource? _wgc;
    private readonly Mining.Core.Training.AutoCaptureGate _autoCapture = new(); // read thread only
    private readonly UploadService _upload; // its own task; never the read thread
    private readonly RefineryLookGate _refineryGate = new(); // read thread only
    private RefineryTerminalReader? _refineryReader; // read thread only
    private static readonly RefineryTerminalReader RefineryBarsOnly = new();
    private readonly Mining.Core.Training.RefineryCaptureGate _refineryCapture = new(); // read thread only
    // Frames saved while the delivered notice is looked for (no bars on screen): the collect screen, which has no panels.
    private readonly Mining.Core.Training.RefineryCaptureGate _noticeCapture = new(); // read thread only
    private readonly Mining.Core.Training.AutoFolderBudget _autoFolder = new(); // read thread only
    private readonly int? _uiHeight;
    /// <summary>The player's mining counts (live only; null in replay). Counted on the read thread, saved now and then and at exit.</summary>
    private readonly Mining.Core.Stats.MiningStats? _stats;
    private readonly DispatcherTimer? _statsTimer;
    private readonly StatsService? _statsService; // its own task; never the read thread
    private readonly AccountService? _account; // the optional Discord link; null in a replay
    private Mining.Core.Account.DiscordPresence? _presence; // the optional Discord profile card; null in a replay
    private DispatcherTimer? _presenceTimer;
    private DateTime? _gameSince;
    private int _presenceBusy;
    /// <summary>The game build from the head of Game.log, and the star system the log last named (null until it does).</summary>
    private volatile string? _gameBuild;
    private volatile string? _logSystem;

    /// <summary>The place Game.log last named (tells clusters with the same ping number apart), and the player's career.</summary>
    private volatile string? _logPlace;
    private readonly Mining.Core.Career.CareerTracker _career;

    /// <summary>True when the game's log was written to in the last ten minutes, that is, the game is running and the log is this session's.</summary>
    private static bool LogIsLive() =>
        Mining.Core.Ores.OwnedBlueprintBook.FindLiveFolder() is { } live
        && DateTime.UtcNow - File.GetLastWriteTimeUtc(Path.Combine(live, "Game.log")) < TimeSpan.FromMinutes(10);
    private int _frameWidth;
    private int _frameHeight;

    public AppHost(AppOptions options, AppPaths paths, Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(options);
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        IsReplay = options.ReplayFolder is not null;
        _uiHeight = IsReplay ? options.UiHeight : null;

        var catalog = OreCatalog.Default;
        // Replay may use its own settings file (--settings) so a test run never touches the user's.
        var store = new SettingsStore(IsReplay && options.SettingsFile is { } file ? file : paths.Settings);
        _settings = new SettingsHub(store.Load(), store.Save);
        ViewModel = new MainViewModel(() => _settings.Live, _settings.Save, catalog);
        _upload = new UploadService(_http, _settings.Snapshot);
        _upload.StatusChanged += () => Post(() => ViewModel.UploadStatusText = _upload.Status);
        ViewModel.SendUploadNow = _upload.SendNow;
        _upload.Start();
        // An online save found at Discord sign-in is merged into the career files now, before anything loads them.
        var restored = IsReplay ? Mining.Core.Account.CloudRestore.Outcome.None : Mining.Core.Account.CloudRestore.ApplyPending(paths.CareerFiles);
        if (!IsReplay)
        {
            _stats = Mining.Core.Stats.MiningStats.Load(paths.Stats, catalog);
            _stats.StartSession(DateTime.UtcNow);
            _stats.Changed += () => Post(ViewModel.RefreshYourStats);
            ViewModel.Stats = _stats;
            // Sharing (off unless the player agreed): its own task, the same Worker address as frame sending.
            var version = TrainingCaptureSaver.AppVersion(typeof(AppHost).Assembly) ?? "";
            var windows = Environment.OSVersion.Version.ToString();
            var monitors = DisplayInfo.Monitors();
            var scale = DisplayInfo.Scale();
            ViewModel.StatsAppVersion = version;
            ViewModel.StatsMonitors = monitors;
            ViewModel.StatsDisplayScale = scale;
            // One small ping per live start (random ID, version, UTC day), only while sharing is on. It runs in the background with a
            // short timeout and never retries, so it cannot slow the start-up.
            _ = Task.Run(() => Mining.Core.Stats.BootPing.SendAsync(new Mining.Core.Stats.BootUploader(_http, UploadService.Worker),
                () => Mining.Core.Stats.StatsPolicy.Decide(_settings.Snapshot()) == Mining.Core.Stats.SharingState.On,
                _settings.Snapshot().StatsInstallId, version, DateTime.UtcNow, CancellationToken.None));
            var share = _statsService = new StatsService(_settings.Snapshot, _stats, paths.StatsOutbox,
                new Mining.Core.Stats.StatsUploader(_http, UploadService.Worker),
                s => Mining.Core.Stats.StatsEnvironment.From(s, version, windows, monitors, scale) with
                {
                    CareerRank = ViewModel.Career?.Rank ?? 0,
                    CareerAchievements = ViewModel.Career?.Earned,
                    DiscordLinked = _account?.SignedIn == true,
                    DiscordPresence = s.DiscordPresence,
                });
            share.StatusChanged += () => Post(() => ViewModel.ShareStatusText = share.Status);
            ViewModel.ShareStatsSwitchedOff += share.SharingOff;
            ViewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.ShareStats) && ViewModel.ShareStats) share.Wake();
            };
            share.Start();
            _statsTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMinutes(1) };
            _statsTimer.Tick += (_, _) =>
            {
                var now = DateTime.UtcNow;
                _stats.Checkpoint(now);
                if (_capture?.GameWindow is not null)
                {
                    // The game window is found: a game minute, a minute in the ship the log names, and how frames are being taken.
                    _stats.GameMinute(now);
                    if (_logShipClass is { } shipClass) _stats.ShipMinute(shipClass, now);
                    _stats.CaptureUsed(_capture.Route switch
                    {
                        Mining.Reader.Capture.CaptureRoute.GameWindow => "wgc",
                        Mining.Reader.Capture.CaptureRoute.ScreenCopy => "gdi",
                        _ => null,
                    });
                }
                _stats.SaveIfChanged();
                if (_account is { SignedIn: true } linked) _ = Task.Run(() => linked.SaveIfDueAsync(CancellationToken.None));
            };
        }
        var ledger = new Mining.Core.Refining.RefineryLedger(IsReplay ? null : paths.RefineryLedger);
        ledger.Load();
        ViewModel.RefineryLedger = ledger;
        // The career: permanent counts in career.json (memory only for a replay), worked out with the ledger.
        var careerStore = new Mining.Core.Career.CareerStore(IsReplay ? null : paths.Career);
        careerStore.Load();
        _career = new Mining.Core.Career.CareerTracker(careerStore);
        if (_stats is { } scanned) _career.BackfillRocks(scanned.Lifetime.RocksScanned);
        ViewModel.CareerTracker = _career;
        var orders = new Mining.Core.Refining.RefineryBook(IsReplay ? null : paths.RefineryOrders);
        orders.Load();
        ViewModel.RefineryOrders = orders;
        var owned = new Mining.Core.Ores.OwnedBlueprintBook(IsReplay ? null : paths.OwnedBlueprints);
        owned.Load();
        ViewModel.OwnedBlueprints = owned;
        if (!IsReplay)
        {
            // Reads only the "Received Blueprint" lines of the game's own log, off the UI thread; the page updates when done.
            ViewModel.ScanOwned = () => Mining.Core.Ores.OwnedBlueprintBook.FindLiveFolder() is { } live ? owned.Scan(live) : null;
            _owned = owned;
            _logScanBusy = true;
            // The same first look finds the last system the log names; it only fills the picker when you have not set one.
            _ = Task.Run(() =>
            {
                var live = Mining.Core.Ores.OwnedBlueprintBook.FindLiveFolder();
                owned.Scan(live ?? "");
                if (live is not null && Mining.Core.Logging.GameLogBuild.ReadInfo(live) is { } info)
                {
                    _gameBuild = info.Build;
                    Post(() => ViewModel.GameSeen(info));
                }
                return live is null ? null : _location.Poll(live);
            }).ContinueWith(t => Post(() =>
            {
                _logScanBusy = false;
                ViewModel.OwnedBlueprints = owned;
                if (t.IsCompletedSuccessfully && t.Result is { } logged) (_logSystem, _logPlace) = (logged.System, Mining.Core.Career.CareerReads.PlaceOf(logged));
                // The log wins over a saved system when the game is running (its log was written in the last ten minutes);
                // with the game closed, the log is an old session's and only fills an empty picker.
                if (t.IsCompletedSuccessfully && t.Result is { } where && (!ViewModel.HasLocation || LogIsLive())) ViewModel.LocationFromLog(where);
                TakeRefineryCompletions();
            }), TaskScheduler.Default);
        }
        if (options.Error is { } argError)
            ViewModel.Notify(argError);
        if (store.LoadProblem is { } settingsProblem)
            ViewModel.AddReaderWarning(settingsProblem);
        if (ledger.LoadProblem is { } ledgerProblem)
            ViewModel.AddReaderWarning(ledgerProblem);
        if (careerStore.LoadProblem is { } careerProblem)
            ViewModel.AddReaderWarning(careerProblem);
        if (!IsReplay)
        {
            // Discord sign-in is optional: signed out, this does nothing and nothing leaves the PC because of it.
            var account = _account = new AccountService(new Mining.Core.Account.AccountStore(paths.Account, new Mining.Core.Account.DpapiProtector()),
                new Mining.Core.Account.AccountApi(_http, UploadService.Worker), paths.CareerFiles, paths.Root, _http,
                Mining.Core.Account.DiscordSettings.ClientId, OpenInBrowser, () => _settings.Snapshot().StatsInstallId);
            account.Changed += () => Post(ViewModel.AccountChanged);
            account.Event = name => _stats?.AccountEvent(name);
            ViewModel.Account = account;
            if (account.LoadProblem is { } accountProblem) ViewModel.AddReaderWarning(accountProblem);
            if (restored == Mining.Core.Account.CloudRestore.Outcome.Applied)
                ViewModel.Notify("Your online career was added to this PC. The old files were kept as .before-restore.");
            else if (restored == Mining.Core.Account.CloudRestore.Outcome.Bad)
                ViewModel.AddReaderWarning("The online career saved for this PC could not be read, so it was set aside.");
            else if (restored == Mining.Core.Account.CloudRestore.Outcome.Failed)
                ViewModel.AddReaderWarning("Your online career couldn't be added: a career file was in use. It will try again next start.");
            if (account.SignedIn) _ = Task.Run(() => account.LoadAvatarAsync(CancellationToken.None));
            StartPresence(dispatcher);
        }
        if (_career.SaveProblem is { } careerSaveProblem)
            ViewModel.AddReaderWarning(careerSaveProblem);

        _prices = new PriceService(_http, paths.PriceCache, () => DateTimeOffset.Now, paths.MarketCache, catalog);
        _prices.Fetched += ok => _stats?.PriceLookup(ok);
        _yields = new StationModifierService(_http, paths.YieldCache, () => DateTimeOffset.Now);
        ViewModel.Prices = _prices.Cached;
        ViewModel.Market = _prices.MarketCached;
        ViewModel.Sell = _prices.SellCached;
        ViewModel.Yields = _yields.Cached;
        _misreads = new MisreadSaver(paths.Misreads, () => DateTime.Now);

        _tickTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TickInterval };
        _priceTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = PriceRefreshInterval };
        _logTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = GameLogPollInterval };

        try
        {
            var health = new ReaderHealth();
            Func<Frame, int>? uiHeight = options.UiHeight is int fixedHeight ? _ => fixedHeight : null;
            // The readers' models load on a pool thread: the window shows at once with the status "starting", and the first
            // read waits for them on the read thread.
            var setupOptions = new ReaderSetupOptions(PanelTemplatesFolder: ReaderSetup.DefaultPanelTemplatesFolder(paths),
                GatacHud: () => Mining.Core.Logging.GameLogShip.HyunHud(_logShipClass, Mining.Core.Training.TrainingCapture.ManufacturerOfShip(_settings.LoadoutShip) == "gatac"));
            var readers = _readers = new ReaderStartup(() => ReaderSetup.Load(paths, health, catalog, uiHeight, setupOptions));
            ViewModel.ReaderStatusText = ReaderStartup.StartingText;
            readers.Loaded.ContinueWith(t => Post(() => OnReadersLoaded(t)), TaskScheduler.Default);

            // Backup B collects live examples only: replay frames are fixtures already, and saving them
            // would use up the 50-file cap.
            IPingReader pingReader = readers.PingReader;
            if (!IsReplay)
            {
                var tagCapture = new UnknownTagCapture(paths.UnknownTags, () => DateTime.Now);
                var capturing = new CapturingPingReader(readers.PingReader, tagCapture);
                // One counter line updated in place: captures must not push other messages out.
                capturing.Captured += _ => { var full = tagCapture.IsFull; Post(() => ViewModel.RecordTagCapture(full)); };
                pingReader = new TracingPingReader(capturing, new ReadTrace(paths.Reads, () => DateTime.Now));
            }
            // Outermost: remembers the ping reader's own output (with reasons) for the training capture's sidecar.
            pingReader = _recordedPings = new RecordingPingReader(pingReader);

            var (source, probe) = IsReplay ? Replay(options.ReplayFolder!) : (LiveCapture(), new Win32ForegroundProbe());
            _capture = source as ReaderCapture; // where the game is, for placing the overlay (live only)
            _frames = new LastFrameSource(source);
            _log = OpenLog(IsReplay ? paths.ReplaySessions : paths.Sessions);
            if (_log is not null)
            {
                ViewModel.LogFilePath = _log.FilePath;
                ViewModel.LogEntriesSource = () => _log.Entries;
            }

            var replay = IsReplay;
            Settings TickSettings()
            {
                var s = _settings.Snapshot();
                if (replay)
                    s.MinReadableHeight = 0; // fixture crops are small; never saved
                return s;
            }

            if (_log is not null)
            {
                var pipeline = new ReadingPipeline(_frames, pingReader, readers.PanelReader, probe, catalog, TickSettings,
                    () => _prices.Cached, () => _yields.Cached, new AlertEngine(TickSettings, catalog), _log, health, () => DateTime.Now,
                    () => _prices.MarketCached, OreQualities.Default, new RockLookSchedule(),
                    () => Mining.Core.Logging.ShipPanels.Wanted(_logSeatShip, _logInSeat));
                // Replay loops the folder: alert sounds play on the first pass only.
                Func<OverlayState> read = source is ReplayFrameSource replaySource
                    ? () => ReplayAlerts.FirstPassOnly(pipeline.Tick(), replaySource.LastPass)
                    : pipeline.Tick;
                _recorder = new ReadingRecorder(_frames, read);
                var recorder = _recorder;
                // The ship the log names (else the loadout's ship) gives a known HUD colour; other ships are sampled.
                var hud = _hud = new HudColourTracker(new ShipChangeDetector(ShipChangeDetector.DefaultRegion, uiHeight),
                    () => _logSeatShip ?? Mining.Core.Loadout.Fleet.Active(_settings.Snapshot())?.ShipType ?? _settings.Snapshot().LoadoutShip);
                OverlayState Tick()
                {
                    var state = recorder.Tick();
                    // On the read thread, after the read: the HUD colour from this frame's game tags (never throws).
                    if (recorder.Last is { } pair && ReferenceEquals(pair.State, state))
                        hud.Observe(pair.Frame, GameTags(state));
                    if (!replay && recorder.Last is { } caught && ReferenceEquals(caught.State, state))
                        AutoCapture(caught, state);
                    if (!replay && recorder.Last is { } seen && ReferenceEquals(seen.State, state))
                        LookForRefinery(seen, state);
                    if (!replay)
                        CountStats(state, recorder.Last is { } counted && ReferenceEquals(counted.State, state) ? counted.Frame : null);
                    if (!replay)
                        CountCareer(state);
                    return state;
                }
                _loop = new ReadLoop(Tick, state => Post(() => OnState(state)),
                    ex => Post(() => ViewModel.Notify($"Read failed: {ex.Message}")));
            }
        }
        catch (Exception ex)
        {
            ViewModel.Notify($"Screen reading could not start: {ex.Message}");
        }

        if (IsReplay)
            ViewModel.AddReaderWarning($"Replay mode: cycling the screenshots in {options.ReplayFolder}; UI height "
                + (options.UiHeight is int h
                    ? $"{h} px (--ui-height own uses each screenshot's own height)"
                    : "= each screenshot's own height (--ui-height own)")
                + "; each screenshot is read twice (two agreeing reads), alert sounds play on the first pass only"
                + "; unread-tag capture is off in replay"
                + (options.OverlayDebug ? "; overlay in a debug window over each screenshot" : "; no overlay (add --overlay-debug to see it)"));
    }

    public MainViewModel ViewModel { get; }

    public bool IsReplay { get; }

    /// <summary>Copies a piece of the game's client area (client pixels) from the screen; null in replay (no game window).</summary>
    public Func<Mining.Core.Reading.PixelRect, Mining.Core.Pipeline.Frame?>? CaptureRegion => _capture is { } capture ? capture.CaptureRegion : null;

    /// <summary>Excludes (true) or shows (false) the overlay in screen captures; set once the overlay exists (see <see cref="ReaderCapture"/>).</summary>
    public Func<bool, bool>? OverlayCaptureExclusion { get; set; }

    /// <summary>On the UI thread, once the readers have loaded (or failed to): their status, templates and warnings.</summary>
    private void OnReadersLoaded(Task<ReaderSetup> loaded)
    {
        if (!loaded.IsCompletedSuccessfully)
        {
            var why = loaded.Exception?.GetBaseException().Message ?? "cancelled";
            ViewModel.ReaderStatusText = $"Ping reader: could not start ({why})";
            ViewModel.Notify($"Screen reading could not start: {why}");
            return;
        }
        var setup = loaded.Result;
        ViewModel.ReaderStatusText = string.Join("\n", setup.StatusLines);
        ViewModel.ReaderTemplateText = setup.Description;
        foreach (var warning in setup.Warnings)
            ViewModel.AddReaderWarning(warning);
    }

    /// <summary>The settings the app window edits (UI thread only); the overlay draws with them.</summary>
    public Settings Settings => _settings.Live;

    /// <summary>
    /// Every reading, on the UI thread, with what the overlay needs to place it: the frame size, the UI
    /// scale (UI height / 2160) and, live, where the game window is.
    /// </summary>
    public event Action<OverlayState, OverlayFrameInfo>? OverlayUpdated;

    /// <summary>A reading's new alerts (never empty), on the UI thread. The alert player subscribes here.</summary>
    public event Action<IReadOnlyList<Alert>>? AlertsRaised;

    private UiStallWatch? _stalls;

    /// <summary>Notes something for the UI-stall log (UI thread).</summary>
    public void MarkStall(string what) => _stalls?.Mark(what);

    /// <summary>Appends the panel follower's timing to follow-timing.txt in the app's folder (never throws).</summary>
    public void LogFollowTiming(string line) => AppendLine("follow-timing.txt", line);

    private void AppendLine(string file, string line)
    {
        try
        {
            File.AppendAllText(Path.Combine(_paths.Root, file), line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A timing line is a diagnostic; losing one is fine.
        }
    }

    /// <summary>Starts reading and price refreshes, and registers the hotkeys on the window handle.</summary>
    public void Start(nint windowHandle)
    {
        _stalls = new UiStallWatch(System.Windows.Threading.Dispatcher.CurrentDispatcher, Path.Combine(_paths.Root, "ui-stalls.txt"));
        _tickTimer.Tick += (_, _) =>
        {
            _loop?.Pump();
        };
        _tickTimer.Start();
        _priceTimer.Tick += async (_, _) => await RefreshPricesAsync();
        _priceTimer.Start();
        _statsTimer?.Start();
        if (_owned is not null)
        {
            _logTimer.Tick += (_, _) => PollGameLog();
            _logTimer.Start();
        }
        _ = RefreshPricesAsync();

        try
        {
            _hotkeys = new Hotkeys(windowHandle);
            // Raised while WM_HOTKEY is handled: its message time is the press's time.
            _hotkeys.Pressed += action => OnHotkey(action, HotkeySource.Registered, Hotkeys.CurrentMessageTime());
        }
        catch (Exception ex)
        {
            ViewModel.AddReaderWarning($"Hotkeys unavailable ({ex.Message}); mute with the Sounds checkbox instead");
        }

        // Second path: sees the keys while the game has focus (it reads the keyboard itself, so
        // RegisterHotKey's messages do not arrive): raw input on its own thread with its own message loop, never this
        // (UI) one; its actions arrive here, on the UI thread.
        try
        {
            _listener = new KeyboardListener(_dispatcher);
            _listener.Pressed += (action, at) => OnHotkey(action, HotkeySource.Listener, at);
            _listener.Stopped += reason =>
            {
                _listenerProblem = reason;
                _listenerStopped = true;
                ViewModel.HotkeyWarnings = Hotkeys.WarningLines(_hotkeyFailures, _listenerProblem, _listenerStopped);
            };
            if (_listener.ListenerThreadId == Environment.CurrentManagedThreadId) // self-check: never true by construction
                ViewModel.AddReaderWarning("Keyboard listener runs on the UI thread: hotkeys may be dropped while the game is busy");
        }
        catch (Exception ex)
        {
            _listenerProblem = ex.Message;
        }

        ApplyHotkeys();
        ViewModel.HotkeysChanged += ApplyHotkeys;
        ViewModel.Notify(HotkeySettings.HintText(_settings.Live));
    }

    /// <summary>Registers the configured hotkeys on both paths at once and refreshes their warnings.</summary>
    private void ApplyHotkeys()
    {
        var bindings = HotkeySettings.Bindings(_settings.Live);
        IReadOnlyList<HotkeyFailure> failures = [];
        try
        {
            if (_hotkeys is not null)
                failures = _hotkeys.Register(bindings);
        }
        catch (Exception ex)
        {
            ViewModel.Notify($"Hotkeys could not be registered: {ex.Message}");
        }
        try
        {
            _listener?.SetBindings(bindings);
        }
        catch (Exception ex)
        {
            ViewModel.Notify($"Keyboard listener could not take the new hotkeys: {ex.Message}");
        }
        _hotkeyFailures = failures;
        ViewModel.HotkeyWarnings = Hotkeys.WarningLines(failures, _listenerProblem, _listenerStopped);
    }

    /// <summary>Forward the window's messages here (WM_HOTKEY).</summary>
    public bool HandleWindowMessage(int msg, nint wParam) => _hotkeys?.HandleMessage(msg, wParam) ?? false;

    /// <param name="pressedAt">The press's own time (TickCount64 clock), not when its report reached this thread.</param>
    private void OnHotkey(HotkeyAction action, HotkeySource source, long pressedAt)
    {
        // One press seen by both paths runs once.
        if (!_hotkeyRouter.Accept(action, source, pressedAt))
            return;
        _stats?.HotkeyUsed(action.ToString());
        switch (action)
        {
            case HotkeyAction.ThatWasWrong:
                SaveMisread();
                break;
            case HotkeyAction.Mute:
                ViewModel.ToggleMute();
                break;
            case HotkeyAction.TrainingCapture:
                SaveTrainingCapture();
                break;
        }
    }

    private void SaveMisread()
    {
        // The frame and the reading of the same tick, so the PNG and the JSON agree.
        if (_recorder?.Last is not { } pair)
        {
            ViewModel.Notify("That was wrong: nothing captured yet, nothing saved");
            return;
        }
        Task.Run(() => _misreads.Save(pair.Frame, pair.State)).ContinueWith(t =>
        {
            var message = t.IsFaulted
                ? $"That was wrong: could not save ({t.Exception!.GetBaseException().Message})"
                : $"That was wrong: saved to {t.Result}";
            Post(() => ViewModel.Notify(message));
        }, TaskScheduler.Default);
    }

    /// <summary>
    /// The training-capture hotkey: the frame the read loop last read and its reading, saved off the UI thread (the
    /// read loop is never touched), named from the settings at the press; the result goes to the status line.
    /// </summary>
    private void SaveTrainingCapture()
    {
        if (IsReplay)
        {
            ViewModel.ShowTrainingResult(TrainingCaptureResult.NotSaved("replay mode (the frames are screenshots already; capture from the live game)"));
            return;
        }
        var last = _recorder?.Last;
        var latest = ViewModel.Latest;
        var why = TrainingCaptureSaver.WhyNot(last, latest);
        if (why is not null || last is null)
        {
            ViewModel.ShowTrainingResult(TrainingCaptureResult.NotSaved(why ?? "no frame yet"));
            return;
        }
        var s = _settings.Live;
        var request = new TrainingCaptureRequest(last, latest, _recordedPings?.ReadingsFor(last.Frame), s.TrainingFolder, Mining.Core.Training.TrainingCapture.ManufacturerFor(s.LoadoutShip, s.TrainingManufacturer),
            s.TrainingFov, OverlayMath.UiScaleFor(last.Frame.Height), _capture?.GameWindow?.MonitorDeviceName);
        Task.Run(() => _training.Capture(request)).ContinueWith(t =>
        {
            var result = t.IsFaulted
                ? TrainingCaptureResult.NotSaved(t.Exception!.GetBaseException().Message)
                : t.Result;
            Post(() => ViewModel.ShowTrainingResult(result));
        }, TaskScheduler.Default);
    }

    /// <summary>
    /// On the read thread, after a tick that captured <paramref name="caught"/>: when the player turned automatic capture on
    /// and the reader had trouble with this frame, the gate decides whether it is worth saving (spaced out, each rock once
    /// per trouble, capped per session). The PNG is written off the read thread. The ship comes from the seat whose labels
    /// were found, else Game.log, else the Loadout page, else the setting. Never throws.
    /// </summary>
    private void AutoCapture(CapturedReading caught, OverlayState state)
    {
        try
        {
            if (!_settings.AutoTrainingCapture || _autoCapture.Full) return;
            var s = _settings.Snapshot();
            if (_autoFolder.Exceeded(Mining.Core.Training.AutoCaptureExport.AutoFolder(s.TrainingFolder), DateTimeOffset.Now)) return;
            if (_autoCapture.Decide(DateTimeOffset.Now, state) is not { } decision) return;
            var ship = Mining.Core.Training.ShipForCapture.Decide(state.Doubt?.Look.Seat ?? '\0', _logShipClass, s.LoadoutShip, s.TrainingManufacturer);
            var request = new TrainingCaptureRequest(caught, state, _recordedPings?.ReadingsFor(caught.Frame),
                Path.Combine(s.TrainingFolder, "auto"), ship.Manufacturer, s.TrainingFov, OverlayMath.UiScaleFor(caught.Frame.Height),
                _capture?.GameWindow?.MonitorDeviceName, ship.Source, decision.Why);
            var full = _autoCapture.Full;
            Task.Run(() => _training.Capture(request)).ContinueWith(t =>
            {
                var result = t.IsFaulted ? TrainingCaptureResult.NotSaved(t.Exception!.GetBaseException().Message) : t.Result;
                Post(() => ViewModel.RecordAutoCapture(result, decision.Why, full));
            }, TaskScheduler.Default);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A failed capture must never stop the reader.
        }
    }

    /// <summary>
    /// On the read thread, after a tick: counts the read for the player's stats (distinct rocks, pings, and while sharing is
    /// on the reader's own counts). The break verdict comes from the saved loadout, the build and system from Game.log.
    /// Never throws.
    /// </summary>
    private void CountStats(OverlayState state, Frame? frame)
    {
        if (_stats is not { } stats) return;
        try
        {
            var s = _settings.Snapshot();
            var gear = Mining.Core.Loadout.GearCatalog.Default;
            if (frame is not null)
            {
                _statsWidth = frame.Width;
                _statsHeight = frame.Height;
            }
            var seat = state.Panel?.Reading.Seat ?? state.Doubt?.Look.Seat ?? '\0';
            var hud = Mining.Core.Training.ShipForCapture.Decide(seat, _logShipClass, s.LoadoutShip, s.TrainingManufacturer).Manufacturer;
            var mode = _readers?.Setup is { } setup ? "one" : "starting";
            var context = new Mining.Core.Stats.StatsContext(_gameBuild, _logSystem, gear.FindShip(s.LoadoutShip)?.Name, hud, s.TrainingFov,
                _statsWidth, _statsHeight, mode, s.BreakMode == Mining.Core.Loadout.BreakMode.Crew ? "crew" : "solo",
                Mining.Core.Stats.StatsLoadout.From(s), reading => Mining.Core.Loadout.RockRig.Verdict(reading, s, gear)?.Verdict);
            stats.Observe(state, context, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Counting must never stop the reader.
        }
    }

    /// <summary>On the read thread, after a tick: new clusters and rocks for the career; the page is redrawn when one counted. Never throws.</summary>
    private void CountCareer(OverlayState state)
    {
        try
        {
            if (Mining.Core.Career.CareerReads.Observe(_career, state, _logSystem, _logPlace, DateTime.UtcNow))
                Post(ViewModel.RefreshCareer);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Counting must never stop the reader.
        }
    }

    private int _statsWidth; // read thread only
    private int _statsHeight;

    private void OnState(OverlayState state)
    {
        _stalls?.Mark("read");
        ViewModel.Latest = state;
        if (!ReferenceEquals(ViewModel.Prices, _prices.Cached))
            ViewModel.Prices = _prices.Cached;
        if (!ReferenceEquals(ViewModel.Market, _prices.MarketCached))
            ViewModel.Market = _prices.MarketCached;
        foreach (var alert in state.NewAlerts)
            ViewModel.Notify($"Alert: {alert.Text}");
        if (state.NewAlerts.Count > 0 && AlertsRaised is { } alerts)
        {
            try
            {
                alerts(state.NewAlerts);
            }
            catch (Exception ex)
            {
                ViewModel.Notify($"Alert sound failed: {ex.Message}");
            }
        }
        UpdateOverlay(state);
    }

    private void UpdateOverlay(OverlayState state)
    {
        if (OverlayUpdated is not { } handler)
            return;
        // The frame this state was read from (the recorder pairs them); a tick that captured nothing keeps the last size.
        var frame = _recorder?.Last is { } pair && ReferenceEquals(pair.State, state) ? pair.Frame : null;
        if (frame is not null)
        {
            _frameWidth = frame.Width;
            _frameHeight = frame.Height;
        }
        var uiScale = OverlayMath.UiScaleFor(_uiHeight ?? _frameHeight);
        try
        {
            var hud = OverlayPalette.ToColor(_hud?.Current ?? KnownShipColours.Default);
            handler(state, new OverlayFrameInfo(_frameWidth, _frameHeight, uiScale, _capture?.GameWindow, frame, hud));
        }
        catch (Exception ex)
        {
            ViewModel.Notify($"Overlay failed to draw: {ex.Message}");
        }
    }

    /// <summary>
    /// The game tags the HUD colour may be sampled from, in frame pixels, nearest the centre first: only
    /// Resource and Complex reads (a recognised rock tag in its HUD-coloured box). Unsure, NoMatch,
    /// Salvage and Target pings, ship groups and nothing are left out: a false-positive rect over a
    /// saturated sky must never set the colour.
    /// </summary>
    public static IEnumerable<PixelRect> GameTags(OverlayState state) =>
        (state.Pings ?? []).Where(p => p.Tag.Kind is TagKind.Resource or TagKind.Complex).Select(p => p.Result.Bounds);

    private async Task RefreshPricesAsync()
    {
        _stalls?.Mark("prices refresh");
        try
        {
            var book = await _prices.RefreshAsync(_stop.Token);
            var yields = await _yields.RefreshAsync(_stop.Token);
            // Separate fetch, same failure rules: a failed listings fetch keeps the old listings (or none)
            // and never touches the in-game prices.
            var market = await _prices.RefreshMarketAsync(_stop.Token);
            ViewModel.Sell = await _prices.RefreshSellAsync(_stop.Token);
            ViewModel.Prices = book;
            ViewModel.Market = market;
            if (!ReferenceEquals(ViewModel.Yields, yields))
                ViewModel.Yields = yields;
        }
        catch (Exception ex)
        {
            ViewModel.Notify($"Price refresh failed: {ex.Message}");
        }
    }

    private (IFrameSource, IForegroundProbe) Replay(string folder)
    {
        string[] pngs = [];
        try
        {
            if (Directory.Exists(folder))
                pngs = Directory.EnumerateFiles(folder, "*.png").Order(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ViewModel.Notify($"Replay folder unreadable: {ex.Message}");
        }
        if (pngs.Length == 0)
        {
            ViewModel.Notify($"Replay: no PNG screenshots in {folder}");
            return (new NoFrames(), new AlwaysForeground());
        }
        return (new ReplayFrameSource(pngs), new AlwaysForeground());
    }

    /// <summary>The session log, falling back to the temp folder; null (and a message) when neither opens.</summary>
    private SessionLog? OpenLog(string folder)
    {
        try
        {
            return new SessionLog(folder, () => DateTime.Now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var fallback = Path.Combine(Path.GetTempPath(), "MiningOverlay", "sessions");
            try
            {
                var log = new SessionLog(fallback, () => DateTime.Now);
                ViewModel.LogUnavailable = $"Session log unavailable in {folder} ({ex.Message}); writing to {fallback} instead";
                return log;
            }
            catch (Exception ex2) when (ex2 is IOException or UnauthorizedAccessException)
            {
                ViewModel.LogUnavailable = $"Session log unavailable ({ex.Message}; {ex2.Message}); screen reading is off";
                return null;
            }
        }
    }

    /// <summary>Looks for blueprints the game has logged since the last look. Reads only the new end of Game.log, off the UI thread.</summary>
    private void PollGameLog()
    {
        if (_owned is not { } owned || _logScanBusy) return;
        // Not installed (or on a drive not looked at yet): try again about once a minute rather than every poll.
        // looked for again now and then, not only until found: a channel folder can be renamed or another one played (LIVE, PTU...)
        if (_logPolls++ % 12 == 0) _liveFolder = Mining.Core.Ores.OwnedBlueprintBook.FindLiveFolder();
        if (_liveFolder is not { } live) return;
        if (ViewModel.LiveFolder != live) ViewModel.LiveFolder = live; // the Settings page's game line
        _logScanBusy = true;
        Task.Run(() => (Count: owned.Scan(live, currentOnly: true), Added: owned.LastAdded, Where: _location.Poll(live), Ship: _shipWatcher.Poll(live), Info: Mining.Core.Logging.GameLogBuild.ReadInfo(live))).ContinueWith(t => Post(() =>
        {
            _logScanBusy = false;
            if (t.IsCompletedSuccessfully && t.Result.Count > 0) ViewModel.BlueprintsReceived(t.Result.Added);
            if (t.IsCompletedSuccessfully && t.Result.Where is { } where)
            {
                _logSystem = where.System;
                _logPlace = Mining.Core.Career.CareerReads.PlaceOf(where);
                ViewModel.LocationFromLog(where);
            }
            if (t.IsCompletedSuccessfully && t.Result.Info is { } info)
            {
                // read each look, so a new game session's build replaces the last one's
                if (info.Build is { } build) _gameBuild = build;
                ViewModel.GameSeen(info);
            }
            if (t.IsCompletedSuccessfully)
            {
                var seat = _shipWatcher.Seat;
                _logSeatShip = seat.Ship;
                _logInSeat = seat.InSeat;
                // The Loadout follows the ship the log names (once per change of ship, so a pick by hand stands).
                if (seat.Ship is { } ship)
                    Post(() => ViewModel.ShipFromLog(ship));
            }
            if (t.IsCompletedSuccessfully && t.Result.Ship is { } own)
            {
                if (!own.Leaving) _logShipClass = own.Class;
            }
            TakeRefineryCompletions();
        }), TaskScheduler.Default);
    }

    /// <summary>
    /// On the read thread, after a tick that captured <paramref name="frame"/>: looks for a refinery terminal when the
    /// gate says so (not while mining, about once a second, twice while a terminal is up) and the player turned it on;
    /// the header-bar look is cheap, the fields are read only when bars were found. The reading goes to the order book on
    /// the UI thread. Never throws.
    /// </summary>
    private void LookForRefinery(CapturedReading seen, OverlayState state)
    {
        try
        {
            var frame = seen.Frame;
            var now = DateTimeOffset.Now;
            if (state.Panel is not null || state.Pings.Count > 0) _refineryGate.MiningHudSeen(now);
            var settings = _settings.Snapshot();
            var reading = settings.ReadRefineryTerminal;
            // Automatic capture saves a frame whenever a terminal is on screen (the terminal reader is checked against these).
            var capturing = settings.AutoTrainingCapture && !_refineryCapture.Full
                && !_autoFolder.Exceeded(Mining.Core.Training.AutoCaptureExport.AutoFolder(settings.TrainingFolder), now);
            if (!_refineryGate.Due(now) || !(reading || capturing)) return;
            // Fields are read with the line model once the readers have loaded; until then bars are only found.
            if (_refineryReader is null && _readers?.Setup is { } loaded) _refineryReader = new RefineryTerminalReader(loaded.TerminalLineRead);
            var reader = _refineryReader ?? RefineryBarsOnly;
            var bars = reader.FindBars(frame);
            _refineryGate.Looked(now, bars.Count > 0);
            if (bars.Count > 0 && capturing && _refineryCapture.Due(now)) CaptureRefinery(seen, state, bars);
            if (!reading) return;
            var anyDone = ViewModel.AnyRefineryOrderDone;
            if (bars.Count == 0 && !_refineryGate.WantNotice(now, anyDone)) return;
            if (bars.Count == 0 && capturing && _noticeCapture.Due(now)) CaptureRefinery(seen, state, bars);
            var read = reader.Read(frame, bars, lookForNotice: anyDone);
            if (read.Panels.Count == 0 && !read.Delivered) return;
            Post(() =>
            {
                ViewModel.TakeRefineryReading(read, now);
                WriteRefineryNotes();
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A failed look must never stop the scan reader; the next look tries again.
        }
    }

    /// <summary>
    /// On the read thread: saves the frame of a tick that shows the refinery terminal, with the other automatic captures
    /// (the training folder's auto folder). The PNG is written off the read thread. Never throws.
    /// </summary>
    private void CaptureRefinery(CapturedReading caught, OverlayState state, IReadOnlyList<Mining.Core.Refining.RefineryBar> bars)
    {
        try
        {
            var s = _settings.Snapshot();
            var ship = Mining.Core.Training.ShipForCapture.Decide('\0', _logShipClass, s.LoadoutShip, s.TrainingManufacturer);
            var why = Mining.Core.Training.RefineryCaptureGate.Why;
            var request = new TrainingCaptureRequest(caught, state, _recordedPings?.ReadingsFor(caught.Frame),
                Path.Combine(s.TrainingFolder, "auto"), ship.Manufacturer, s.TrainingFov, OverlayMath.UiScaleFor(caught.Frame.Height),
                _capture?.GameWindow?.MonitorDeviceName, ship.Source, why, bars);
            var full = _refineryCapture.Full;
            Task.Run(() => _training.Capture(request)).ContinueWith(t =>
            {
                var result = t.IsFaulted ? TrainingCaptureResult.NotSaved(t.Exception!.GetBaseException().Message) : t.Result;
                Post(() => ViewModel.RecordAutoCapture(result, why, full));
            }, TaskScheduler.Default);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A failed capture must never stop the reader.
        }
    }

    /// <summary>On the UI thread: the game log's completion notices to the order book.</summary>
    private void TakeRefineryCompletions()
    {
        // The places flown to go into the shared route (only kept while sharing is on; replay runs have none).
        if (_location.TakeRoute() is { Count: > 0 } route && !IsReplay)
            _stats?.RouteSteps(route);
        var completions = _location.TakeRefineryCompletions();
        if (completions.Count == 0) return;
        ViewModel.RefineryCompletedInLog(completions);
        WriteRefineryNotes();
    }

    /// <summary>Appends what the order tracker made of the last readings to the refinery notes file (live only).</summary>
    private void WriteRefineryNotes()
    {
        var notes = ViewModel.TakeRefineryNotes();
        if (notes.Count == 0 || IsReplay) return;
        try
        {
            var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            File.AppendAllLines(_paths.RefineryNotes, notes.Select(n => $"{stamp}  {n}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Notes are for checking the reader; losing some is fine.
        }
    }

    private void Post(Action action)
    {
        try
        {
            _dispatcher.BeginInvoke(action);
        }
        catch (Exception)
        {
            // Shutting down.
        }
    }

    public void Dispose()
    {
        _upload.Dispose();
        // A normal close sends what is new: first count this session's minutes, then one short try (3 seconds at most). What
        // does not go waits in the outbox for the next start.
        _stats?.Checkpoint(DateTime.UtcNow);
        _statsService?.FlushOnClose(TimeSpan.FromSeconds(3));
        _statsService?.Dispose();
        _tickTimer.Stop();
        _priceTimer.Stop();
        _logTimer.Stop();
        _stop.Cancel();
        _listener?.Dispose();
        _hotkeys?.Dispose();
        try
        {
            _loop?.Current?.Wait(TimeSpan.FromSeconds(3));
        }
        catch (Exception)
        {
        }
        // After the read loop has stopped: text recognition's worker thread ends (readers still loading are disposed once loaded).
        _readers?.Dispose();
        _log?.Dispose();
        _statsTimer?.Stop();
        if (_stats is { } stats)
        {
            stats.Checkpoint(DateTime.UtcNow);
            stats.SaveIfChanged();
        }
        _presenceTimer?.Stop();
        if (_presence is { } card)
        {
            try { Task.Run(() => card.StopAsync(CancellationToken.None)).Wait(TimeSpan.FromSeconds(2)); }
            catch (Exception) { /* closing */ }
        }
        // Signed in to Discord: one short try to save the career online (only when it changed).
        if (_account is { SignedIn: true } account)
        {
            try
            {
                using var close = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                Task.Run(() => account.SaveNowAsync(close.Token)).Wait(TimeSpan.FromSeconds(4));
            }
            catch (Exception)
            {
                // Closing: what was not saved goes next time.
            }
        }
        _wgc?.Dispose();
        _http.Dispose();
    }

    // The Discord profile card (Rich Presence): off unless the player switched it on. It talks only to the Discord app on this PC.
    private void StartPresence(Dispatcher dispatcher)
    {
        var presence = _presence = new Mining.Core.Account.DiscordPresence(Mining.Core.Account.DiscordSettings.ClientId,
            () => new Mining.Core.Account.DiscordPipe(), () => DateTime.UtcNow, Environment.ProcessId);
        ViewModel.DiscordPresenceAvailable = presence.Available;
        _presenceTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(20) };
        _presenceTimer.Tick += (_, _) => PresenceTick();
        _presenceTimer.Start();
        ViewModel.DiscordPresenceChanged += () =>
        {
            if (ViewModel.DiscordPresence) PresenceTick();
            else _ = Task.Run(async () => { await presence.StopAsync(CancellationToken.None); Post(() => ViewModel.DiscordPresenceStatus = presence.Status); });
        };
    }

    private void PresenceTick()
    {
        if (_presence is not { } presence || Interlocked.CompareExchange(ref _presenceBusy, 1, 0) != 0) return;
        var enabled = ViewModel.DiscordPresence && presence.Available;
        var running = _capture?.GameWindow is not null;
        _gameSince = running ? _gameSince ?? DateTime.UtcNow : null;
        var career = ViewModel.Career;
        var state = new Mining.Core.Account.PresenceState(running, ViewModel.HasLocation ? ViewModel.LocationSystem : null,
            career?.Rank ?? 1, career?.RankTitle ?? "", _gameSince);
        _ = Task.Run(async () =>
        {
            try { await presence.UpdateAsync(enabled, state, CancellationToken.None); }
            finally
            {
                Interlocked.Exchange(ref _presenceBusy, 0);
                Post(() => ViewModel.DiscordPresenceStatus = presence.Status);
            }
        });
    }

    /// <summary>Opens a web page in the player's own browser.</summary>
    private static void OpenInBrowser(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    /// <summary>
    /// The live frame source: the game window through Windows.Graphics.Capture, with the screen copy as the fallback.
    /// The overlay is shown in captures only while the game window supplies the frames (see <see cref="ReaderCapture"/>).
    /// </summary>
    private IFrameSource LiveCapture()
    {
        var window = _wgc = new WgcFrameSource();
        return new ReaderCapture(window, new GdiFrameSource(), excluded => OverlayCaptureExclusion?.Invoke(excluded) ?? true,
            () => _settings.Snapshot().CaptureScreenCopy);
    }
}
