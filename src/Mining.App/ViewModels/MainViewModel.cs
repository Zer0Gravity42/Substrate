using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Windows.Input;
using Mining.App.Services;
using Mining.Core.Alerts;
using Mining.Core.Analysis;
using Mining.Core.Config;
using Mining.Core.Health;
using Mining.Core.Logging;
using Mining.Core.Ores;
using Mining.Core.Overlay;
using Mining.Core.Pipeline;
using Mining.Core.Pricing;
using Mining.Core.Reading;
using Mining.Core.Training;

namespace Mining.App.ViewModels;

/// <summary>
/// The app window's state. Every settings change mutates the object <c>get</c> returns and calls
/// <c>save</c>; invalid input is rejected with a notice and never reaches <c>save</c>, and a
/// <c>save</c> that throws becomes a notice. Use from the UI thread only.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    public const int MaxNotices = 8;
    public const int MaxLogLines = 200;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly Func<Settings> _get;
    private readonly Action<Settings> _save;
    private readonly OreCatalog _catalog;
    private readonly List<string> _readerWarnings = [];

    private OverlayState? _latest;
    private PanelView? _lastPanel;
    private DateTimeOffset _lastPanelAt;
    private string _oreSearch = "";
    private string _maxMassText;
    private PriceBook? _prices;
    private MarketBook? _market;
    private StationModifiers? _yields;
    private string? _logUnavailable;
    private string _readerTemplateText = "";
    private string _readerStatusText = Services.ReaderStartup.StartingText;
    private string? _ocrWarning;
    private int _logCount = -1;

    public MainViewModel(Func<Settings> get, Action<Settings> save, OreCatalog catalog)
    {
        _get = get ?? throw new ArgumentNullException(nameof(get));
        _save = save ?? throw new ArgumentNullException(nameof(save));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

        var s = _get();
        Ores = _catalog.Ores
            .OrderByDescending(o => o.Rarity).ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
            .Select(o => new OreChoice(o.Name, s.TargetOres.Contains(o.Name), OnOreToggled, o.Rarity))
            .ToList();
        _maxMassText = MassText(s.MaxMassKg);
        ExportLogCommand = new RelayCommand(ExportLog);
        OpenAutoFolderCommand = new RelayCommand(OpenAutoFolder);
        MakeAutoZipCommand = new RelayCommand(MakeAutoZip);
        SaveUploadCodeCommand = new RelayCommand(SaveUploadCodeFromDraft);
        SendUploadNowCommand = new RelayCommand(() => SendUploadNow?.Invoke());
        TestTargetSoundCommand = new RelayCommand(() => TestSound(new Alert(AlertKind.TargetFound, "Test: target found", null)));
        TestQualitySoundCommand = new RelayCommand(() => TestSound(new Alert(AlertKind.QualityHit, "Test: quality hit", "Iron, 874")));
        TestCanMineSoundCommand = new RelayCommand(() => TestSound(new Alert(AlertKind.CanMine, "Test: can mine", null)));
        TestCannotMineSoundCommand = new RelayCommand(() => TestSound(new Alert(AlertKind.CannotMine, "Test: cannot mine", null)));
        BaseYieldRows = RefineryMethods.TopYield
            .Select(m => new BaseYieldRow(m, Num(RefineryMethods.DefaultBaseYields[m]),
                s.MethodBaseYields.TryGetValue(m, out var v) ? Num(v) : "", AcceptBaseYield))
            .ToList();
        ModifierRows = BuildModifierRows();
        EnsureFleet();
    }

    // ---------------------------------------------------------------- wiring set by the app

    /// <summary>Used for the price-book age and panel times.</summary>
    public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.Now;

    public PriceBook? Prices
    {
        get => _prices;
        set
        {
            _prices = value;
            Raise(nameof(Prices), nameof(PriceAgeText));
            RaiseOreFinder();
        }
    }

    /// <summary>The player-market listings (UEX marketplace), or null when none were ever fetched.</summary>
    public MarketBook? Market
    {
        get => _market;
        set
        {
            if (ReferenceEquals(_market, value))
                return;
            _market = value;
            Raise(nameof(Market), nameof(MarketAgeText));
        }
    }

    public StationModifiers? Yields
    {
        get => _yields;
        set
        {
            _yields = value;
            ModifierRows = BuildModifierRows();
            Raise(nameof(Yields), nameof(Stations), nameof(ModifierRows), nameof(YieldAgeText));
        }
    }

    /// <summary>Session log entries, read when a new state arrives.</summary>
    public Func<IReadOnlyList<LogEntry>>? LogEntriesSource { get; set; }

    /// <summary>The open session log file, or null when there is none.</summary>
    public string? LogFilePath { get; set; }

    /// <summary>Asks where to export; null cancels. Set by the window (a save dialog).</summary>
    public Func<string?>? ChooseExportPath { get; set; }

    /// <summary>Shows a folder, or a file selected in its folder, in Explorer. Set by the window.</summary>
    public Action<string>? RevealRequested { get; set; }

    /// <summary>Why the session log is unavailable, or null.</summary>
    public string? LogUnavailable
    {
        get => _logUnavailable;
        set
        {
            _logUnavailable = value;
            Raise(nameof(LogUnavailable), nameof(WarningText));
        }
    }

    /// <summary>Which characters each reader has templates for.</summary>
    public string ReaderTemplateText
    {
        get => _readerTemplateText;
        set
        {
            _readerTemplateText = value ?? "";
            Raise();
        }
    }

    /// <summary>
    /// The ping reader's status, one fact per line: mode (two-reader, or v1 and why), fonts found, text recognition
    /// available, trained digits, template counts. "Starting" while the readers load.
    /// </summary>
    public string ReaderStatusText
    {
        get => _readerStatusText;
        set
        {
            _readerStatusText = value ?? "";
            Raise();
        }
    }

    /// <summary>Text recognition's warning right now (a timeout pause, a failed read), shown on its own warning line; null when fine.</summary>
    public string? OcrWarning
    {
        get => _ocrWarning;
        set
        {
            if (_ocrWarning == value) return;
            _ocrWarning = value;
            Raise(nameof(OcrWarning), nameof(WarningText));
        }
    }

    /// <summary>Adds a line to the persistent warning area (reader limits, hotkey failures, replay mode); never scrolls away.</summary>
    public void AddReaderWarning(string warning)
    {
        if (string.IsNullOrWhiteSpace(warning) || _readerWarnings.Contains(warning))
            return;
        _readerWarnings.Add(warning);
        Raise(nameof(WarningText));
    }

    /// <summary>
    /// One line, updated in place, about unread-tag examples saved this session (Backup B); empty
    /// until the first. Kept out of <see cref="Notices"/> so it cannot push other messages out.
    /// </summary>
    public string CaptureText { get; private set; } = "";

    private int _captures;

    public void RecordTagCapture(bool full)
    {
        _captures++;
        var noun = _captures == 1 ? "example" : "examples";
        CaptureText = $"{_captures.ToString(Inv)} unread-tag {noun} saved, last at {Clock().ToString("HH:mm", Inv)} "
            + $"(unknown-tags folder; at most {Services.UnknownTagCapture.MaxSaves} saves = {Services.UnknownTagCapture.MaxFiles} files, one per 30 s, no repeats)"
            + (full ? "; folder full, no more saves" : "");
        Raise(nameof(CaptureText));
    }

    /// <summary>Messages for the status area, newest first.</summary>
    public ObservableCollection<string> Notices { get; } = [];

    public void Notify(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;
        Notices.Insert(0, $"{Clock().ToString("HH:mm:ss", Inv)}  {message}");
        while (Notices.Count > MaxNotices)
            Notices.RemoveAt(Notices.Count - 1);
    }


    // ---------------------------------------------------------------- scan page

    /// <summary>The latest signature read (kept after it leaves the screen), with when.</summary>
    private ScanSummary? _lastScan;
    private DateTimeOffset _lastScanAt;

    private void RememberScan(OverlayState state)
    {
        if (state.Status != EngineStatus.Active)
            return;
        var ping = state.Pings.FirstOrDefault(p => p.Result.Number is > 0 && p.Result.State is not (PingState.Ship or PingState.Unclear or PingState.Salvage or PingState.Ground));
        if (ping is null)
            return;
        var targets = new HashSet<string>(_get().TargetOres ?? [], StringComparer.OrdinalIgnoreCase);
        if (ScanSummary.From(ping.Result, _catalog, targets) is { } scan)
        {
            _lastScan = scan;
            _lastScanAt = Clock();
        }
    }

    public bool HasScan => _lastScan is not null;

    public string ScanSignatureText => _lastScan?.Signature.ToString("N0", Inv) ?? "—";

    public string ScanAgeText => _lastScan is null ? "Point the scanner at a rock" : $"read {Age(_lastScanAt)} ago";

    public IReadOnlyList<ScanMatchRow> ScanMatches => _lastScan?.Matches.Select(ScanMatchRow.From).ToList() ?? [];

    /// <summary>The likeliest ore (the rarest match), shown large beside the signature.</summary>
    public string ScanOreName => _lastScan?.Matches.FirstOrDefault()?.Ore.Name ?? "";

    public string ScanOreCountText => _lastScan?.Matches.FirstOrDefault() is { } m ? "×" + m.Count.ToString(Inv) : "";

    public string ScanOreMoreText => _lastScan is { Matches.Count: > 1 } s ? $"+{(s.Matches.Count - 1).ToString(Inv)} more possible" : "";

    public string ScanMatchNote => _lastScan is null ? "" : _lastScan.Matches.Count == 0 ? "No ore makes this signature" : "";

    public string ChartTitle => _lastScan?.ChartOre is { } ore ? $"CLUSTER CHART · {ore.Name.ToUpperInvariant()}" : "CLUSTER CHART";

    public IReadOnlyList<ClusterStepRow> ClusterSteps => _lastScan?.Cluster.Select(ClusterStepRow.From).ToList() ?? [];

    /// <summary>The target ores as chips, rarest first.</summary>
    public IReadOnlyList<TargetChip> TargetChips =>
        (_get().TargetOres ?? []).Select(n => _catalog.Find(n)).OfType<Ore>()
            .OrderByDescending(o => o.Rarity).ThenBy(o => o.Signature)
            .Select(o => new TargetChip(o.Name, o.Rarity)).ToList();

    public bool HasTargets => TargetChips.Count > 0;
    // ---------------------------------------------------------------- reading state

    public OverlayState? Latest
    {
        get => _latest;
        set
        {
            _latest = value;
            if (value?.Panel is { } panel)
            {
                _lastPanel = panel;
                _lastPanelAt = Clock();
                if (_followScan)
                {
                    TakeRockFromScan();
                    RaiseLoadout();
                }
            }
            if (value is not null)
                RememberScan(value);
            RefreshLog();
            Raise(nameof(Latest), nameof(StatusText), nameof(HealthText), nameof(HealthDetail), nameof(HealthLevel), nameof(WarningText),
                nameof(PingLines), nameof(PanelLines), nameof(PriceAgeText), nameof(YieldAgeText), nameof(MarketAgeText),
                nameof(HasScan), nameof(ScanSignatureText), nameof(ScanAgeText), nameof(ScanMatches), nameof(ScanMatchNote), nameof(ScanOreName), nameof(ScanOreCountText), nameof(ScanOreMoreText), nameof(ChartTitle),
                nameof(ClusterSteps), nameof(HasRockInfo), nameof(ShowFarScan), nameof(DepositMassText), nameof(DepositResistanceText),
                nameof(DepositInstabilityText), nameof(DepositScuText), nameof(DepositNote), nameof(DepositRows));
        }
    }

    public string StatusText => _latest is not { } s
        ? "Starting"
        : s.Status switch
        {
            EngineStatus.Active => "Reading",
            EngineStatus.GameNotFocused when s.StatusDetail == ReadingPipeline.GameNotRunningText => "Game not running",
            EngineStatus.GameNotFocused => "Game not focused",
            EngineStatus.CannotCapture => "Can't capture the screen: is the game in borderless windowed mode?",
            EngineStatus.ReaderError => $"Can't read the screen: {s.StatusDetail}",
            EngineStatus.ResolutionTooLow => TooLow(s.StatusDetail),
            _ => s.Status.ToString(),
        };

    private static string TooLow(string? detail)
    {
        const string phrase = "Resolution too low to read reliably";
        if (string.IsNullOrWhiteSpace(detail))
            return phrase;
        return detail.StartsWith(phrase, StringComparison.OrdinalIgnoreCase) ? detail : $"{phrase}: {detail}";
    }

    /// <summary>The indicator colour; null (grey) before any reading and while there are too few reads to judge.</summary>
    public HealthLevel? HealthLevel => _latest?.Health is { } h && !TooFew(h) ? h.Level : null;

    private static bool TooFew(HealthSnapshot h) => h.PingsRead < ReaderHealth.MinPings && h.PanelsFound < ReaderHealth.MinPanels;

    /// <summary>The status bar's line: how the reading goes, with the panels and signatures read this session.</summary>
    public string HealthText
    {
        get
        {
            if (_latest?.Health is not { } h)
                return "No readings yet";
            var level = HealthDetail.Split(':')[0];
            var noun = h.PingsRead == 1 ? "signature" : "signatures";
            return string.Create(Inv, $"{level} · {h.PanelsFound} panels · {h.PingsRead} {noun}");
        }
    }

    /// <summary>Every count behind the status line, for its tooltip.</summary>
    public string HealthDetail
    {
        get
        {
            if (_latest?.Health is not { } h)
                return "No readings yet";
            // Below both minimums ReaderHealth always says Green; do not call that "reading well".
            var tooFew = TooFew(h);
            var level = h.Level switch
            {
                Core.Health.HealthLevel.Green when tooFew => "Too few reads to judge yet",
                Core.Health.HealthLevel.Green => "Reading well",
                Core.Health.HealthLevel.Amber => "Reading with some trouble",
                _ => "Reading poorly",
            };
            var text = string.Create(Inv,
                $"{level}: {h.PanelsFound} panels, {h.PanelsValid} valid; {h.PingsRead} pings, {h.PingsUnclear} unclear; {h.MeanLatencyMs:0} ms per read");
            if (h.ScaleLadderHits > 0)
                text += string.Create(Inv, $"; {h.ScaleLadderHits} scale retries");
            return text;
        }
    }

    /// <summary>Reader warnings (which never change the health level), plus session-log problems; empty when all is well.</summary>
    public string WarningText
    {
        get
        {
            // Every warning on its own line: the health snapshot keeps only the latest one (ReaderHealth.RecordWarning),
            // so the reader warnings from start-up and text recognition's live warning are listed here themselves.
            var lines = new List<string>(_readerWarnings);
            if (_ocrWarning is { } ocr && !lines.Contains(ocr))
                lines.Add(ocr);
            lines.AddRange(_hotkeyWarnings);
            if (_latest?.Health.Warning is { } w && !lines.Any(l => l.Contains(w, StringComparison.OrdinalIgnoreCase)))
                lines.Add(w);
            if (_logUnavailable is { } log)
                lines.Add(log);
            if (_latest?.LogFaulted == true)
                lines.Add("Session log write failed; retrying every 30 s");
            return string.Join("\n", lines);
        }
    }

    /// <summary>Every ping of the latest reading, nearest the centre first, with every candidate.</summary>
    public IReadOnlyList<string> PingLines =>
        _latest is { Status: EngineStatus.Active } s ? s.Pings.Select(PingLine).ToList() : [];

    private string PingLine(PingView p)
    {
        var r = p.Result;
        if (r.State == PingState.Ship)
            return "Ship";

        var number = r.Number?.ToString("N0", Inv) ?? "?";
        var text = r.State switch
        {
            PingState.Match when r.Candidates.Count > 0 => $"{number}: {Candidate(r.Candidates[0])}",
            PingState.Complex => $"{number}: Complex: {string.Join(" | ", r.Candidates.Select(Candidate))}",
            PingState.NoMatch => $"{number}: No match",
            PingState.Salvage => $"{number}: {Mining.Core.Ores.GroundMatcher.Describe(r.Ground)}",
            PingState.Ground => $"{number}: {Mining.Core.Ores.GroundMatcher.Describe(r.Ground)}",
            PingState.Unclear => "Reading… (unclear)",
            _ => $"{number}: {p.Tag.Text}",
        };
        if (p.Tag.Kind is TagKind.Target or TagKind.ComplexTarget)
            text += "  [target]";
        if (_get().ShowRawRead && !string.IsNullOrEmpty(r.Raw))
            text += $"  raw \"{r.Raw}\"";
        return text;
    }

    private static string Candidate(SignatureCandidate c) => $"{c.Ore.Name} x{c.Count.ToString(Inv)}";

    /// <summary>The latest panel seen (kept after it leaves the screen), in full.</summary>
    public IReadOnlyList<string> PanelLines
    {
        get
        {
            if (_lastPanel is not { } p)
                return ["No scan panel read yet"];
            var r = p.Reading;
            var lines = new List<string>
            {
                $"Panel read at {_lastPanelAt.ToString("HH:mm:ss", Inv)}",
                $"Mass {Opt(r.MassKg, "N0", " kg")}  ·  Resistance {Opt(r.ResistancePct, "0.##", "%")}  ·  Instability {Opt(r.Instability, "0.##", "")}  ·  Badge {r.Badge}",
                $"Total {Opt(r.TotalScu, "0.##", " SCU")}  ·  weakest glyph {r.MinConfidence.ToString("0.00", Inv)}",
            };
            if (p.Pending)
                lines.Add("Reading… (waiting for a second, agreeing read)");
            else if (!p.Validation.IsValid)
                lines.Add($"Can't read clearly: {p.Validation.Reason}");

            if (p.Summary is { } summary)
            {
                for (var i = 0; i < summary.Rows.Count; i++)
                {
                    var row = summary.Rows[i];
                    var market = p.MarketAt(i);
                    var inGame = i < p.RowValues.Count && p.RowValues[i] is { } v && market is not { ReplacesInGame: true } ? $"  ·  {v} aUEC" : "";
                    var marketText = market is null ? "" : $"  ·  market {market.Text} aUEC";
                    var top = ReferenceEquals(row, summary.Top) ? "  (top)" : "";
                    lines.Add($"{row.Percent.ToString("0.##", Inv)}%  {row.OreName}  Q{row.Quality.ToString(Inv)}  ·  {row.Scu.ToString("0.##", Inv)} SCU{inGame}{marketText}{top}");
                    if (market is not null)
                        lines.AddRange(MarketLines(row, market));
                }
            }
            else
            {
                foreach (var row in r.Rows ?? [])
                    lines.Add($"{row.Percent.ToString("0.##", Inv)}%  {row.OreText}  Q{row.Quality.ToString(Inv)}");
            }
            return lines;
        }
    }

    /// <summary>The listings behind a row's market figure, indented under the row.</summary>
    private static IEnumerable<string> MarketLines(ScuRow row, MarketFigure market)
    {
        var range = row.Quality > 0
            ? $"Q{Math.Max(0, row.Quality - MarketBook.QualityWindow).ToString(Inv)}-{Math.Min(1000, row.Quality + MarketBook.QualityWindow).ToString(Inv)}"
            : "any quality";
        yield return $"      market: median {SellValue.Format(market.PerScu)}/SCU of {market.Listings.Count.ToString(Inv)} UEX sell listings, {range}"
            + (market.ReplacesInGame ? " (market only)" : "; rough, player asking prices");
        foreach (var l in market.Listings)
        {
            var quality = l.Quality is int q ? $"Q{q.ToString(Inv)}" : "Q?";
            yield return $"        {SellValue.Format(l.PricePerScu)}/SCU  {quality}  {l.Title}";
        }
    }

    private static string Opt(double? v, string format, string unit) => v is { } x ? x.ToString(format, Inv) + unit : "?";

    // ---------------------------------------------------------------- session log

    public IReadOnlyList<string> LogLines { get; private set; } = [];

    public ICommand ExportLogCommand { get; }

    private void RefreshLog()
    {
        IReadOnlyList<LogEntry> entries;
        try
        {
            entries = LogEntriesSource?.Invoke() ?? [];
        }
        catch (Exception)
        {
            return;
        }
        if (entries.Count == _logCount)
            return;
        _logCount = entries.Count;
        LogLines = entries.Reverse().Take(MaxLogLines).Select(LogLine).ToList();
        Raise(nameof(LogLines));
    }

    private static string LogLine(LogEntry e)
    {
        var sb = new StringBuilder();
        sb.Append(e.Time.ToString("HH:mm:ss", Inv)).Append("  ").Append(e.Kind);
        if (e.Kind == "ping")
        {
            sb.Append("  ").Append(e.Signature?.ToString("N0", Inv) ?? "?").Append("  ").Append(e.State);
            if (e.Ore is { } ore)
                sb.Append("  ").Append(ore).Append(e.Count is { } c ? $" x{c.ToString(Inv)}" : "");
        }
        else
        {
            sb.Append("  ").Append(e.Ore ?? "?");
            if (e.Percent is { } pct) sb.Append("  ").Append(pct.ToString("0.##", Inv)).Append('%');
            if (e.Quality is { } q) sb.Append("  Q").Append(q.ToString(Inv));
            if (e.Scu is { } scu) sb.Append("  ").Append(scu.ToString("0.##", Inv)).Append(" SCU");
            if (e.Context is { } ctx) sb.Append("  (after ").Append(ctx).Append(')');
        }
        return sb.ToString();
    }

    private void ExportLog()
    {
        if (LogFilePath is not { } source || !File.Exists(source))
        {
            Notify("Session log unavailable: nothing to export");
            return;
        }
        try
        {
            if (ChooseExportPath?.Invoke() is not { } target)
                return;
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                input.CopyTo(output);
            Notify($"Exported the session log to {target}");
        }
        catch (Exception ex)
        {
            Notify($"Export failed: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- settings

    public IReadOnlyList<OreChoice> Ores { get; }

    public string OreSearch
    {
        get => _oreSearch;
        set
        {
            _oreSearch = value ?? "";
            Raise(nameof(OreSearch), nameof(VisibleOres));
        }
    }

    public IReadOnlyList<OreChoice> VisibleOres =>
        string.IsNullOrWhiteSpace(_oreSearch)
            ? Ores
            : Ores.Where(o => o.Name.Contains(_oreSearch.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

    public string TargetSummary
    {
        get
        {
            var targets = Ores.Where(o => o.IsTarget).Select(o => o.Name).ToList();
            return targets.Count == 0 ? "No target ores" : "Targets: " + string.Join(", ", targets);
        }
    }

    private void OnOreToggled(OreChoice ore, bool isTarget)
    {
        Change(s =>
        {
            if (isTarget)
                s.TargetOres.Add(ore.Name);
            else
                s.TargetOres.RemoveWhere(n => string.Equals(n, ore.Name, StringComparison.OrdinalIgnoreCase));
        });
        Raise(nameof(TargetSummary), nameof(TargetChips), nameof(HasTargets), nameof(OreCard));
    }

    public int QualityThreshold
    {
        get => _get().QualityThreshold;
        set
        {
            Change(s => s.QualityThreshold = Math.Clamp(value, 0, 1000));
            Raise();
        }
    }

    public bool SoundsOn
    {
        get => _get().SoundsOn;
        set
        {
            Change(s => s.SoundsOn = value);
            Raise();
        }
    }

    /// <summary>The mute hotkey (default Alt+Shift+M).</summary>
    public void ToggleMute()
    {
        SoundsOn = !SoundsOn;
        Notify(SoundsOn ? "Sounds on" : "Sounds muted");
    }

    public bool SpeakQuality
    {
        get => _get().SpeakQuality;
        set
        {
            Change(s => s.SpeakQuality = value);
            Raise();
        }
    }

    /// <summary>Master alert volume as 0..100 % of the allowed range (0..<see cref="Settings.MaxSoundVolume"/>).</summary>
    public double SoundVolumePercent
    {
        get => _get().SoundVolume / Settings.MaxSoundVolume * 100.0;
        set
        {
            if (double.IsNaN(value))
                Notify("Sound volume must be a number; not changed");
            else
                Change(s => s.SoundVolume = Math.Clamp(value, 0.0, 100.0) / 100.0 * Settings.MaxSoundVolume);
            Raise();
        }
    }

    /// <summary>A test button was pressed: play this alert (the app wires it to the alert player).</summary>
    public event Action<Alert>? TestSoundRequested;

    public ICommand TestTargetSoundCommand { get; }
    public ICommand TestQualitySoundCommand { get; }
    public ICommand TestCanMineSoundCommand { get; }
    public ICommand TestCannotMineSoundCommand { get; }

    private void TestSound(Alert alert)
    {
        if (!SoundsOn)
            Notify($"Sounds are muted (tick Sounds or press {MuteHotkeyText} to hear the test)");
        TestSoundRequested?.Invoke(alert);
    }

    // ---------------------------------------------------------------- hotkeys

    /// <summary>A hotkey changed and was saved; the app re-registers both hotkey paths.</summary>
    public event Action? HotkeysChanged;

    /// <summary>The edit-overlay hotkey as text, e.g. "Ctrl+Alt+E". Invalid or duplicate input is refused with a notice.</summary>
    public string EditModeHotkeyText
    {
        get => _get().EditModeHotkey;
        set => ChangeHotkey(HotkeyAction.EditMode, value);
    }

    public string ThatWasWrongHotkeyText
    {
        get => _get().ThatWasWrongHotkey;
        set => ChangeHotkey(HotkeyAction.ThatWasWrong, value);
    }

    public string MuteHotkeyText
    {
        get => _get().MuteHotkey;
        set => ChangeHotkey(HotkeyAction.Mute, value);
    }

    public string TrainingCaptureHotkeyText
    {
        get => _get().TrainingCaptureHotkey;
        set => ChangeHotkey(HotkeyAction.TrainingCapture, value);
    }

    public string HotkeyHintText => HotkeySettings.HintText(_get());

    public string SoundsLabel => $"Sounds ({MuteHotkeyText} mutes)";

    private IReadOnlyList<string> _hotkeyWarnings = [];

    /// <summary>The hotkey lines of the warning area; replaced (not added to) each time the hotkeys are registered.</summary>
    public IReadOnlyList<string> HotkeyWarnings
    {
        get => _hotkeyWarnings;
        set
        {
            _hotkeyWarnings = value ?? [];
            Raise(nameof(HotkeyWarnings), nameof(WarningText));
        }
    }

    private void ChangeHotkey(HotkeyAction action, string? text)
    {
        var s = _get();
        var before = HotkeySettings.Get(s, action);
        var probe = Services.SettingsCopy.Clone(s);
        var error = HotkeySettings.TryChange(probe, action, text);
        if (error is not null)
        {
            Notify($"{Capital(HotkeySettings.Label(action))} hotkey: {error}; not changed");
        }
        else if (HotkeySettings.Get(probe, action) != before)
        {
            Change(x => HotkeySettings.TryChange(x, action, text));
            HotkeysChanged?.Invoke();
        }
        Raise(nameof(EditModeHotkeyText), nameof(ThatWasWrongHotkeyText), nameof(MuteHotkeyText), nameof(TrainingCaptureHotkeyText),
            nameof(HotkeyHintText), nameof(SoundsLabel), nameof(TrainingNameText));
    }

    // ---------------------------------------------------------------- training captures

    public IReadOnlyList<string> TrainingManufacturers => TrainingCapture.Manufacturers;

    /// <summary>argo, gatac, misc or drake (the HUD manufacturer, not the ship); anything else is ignored.</summary>
    public string TrainingManufacturer
    {
        get => _get().TrainingManufacturer;
        set
        {
            if (TrainingCapture.IsManufacturer(value) && value != TrainingManufacturer)
                Change(s => s.TrainingManufacturer = value);
            Raise(nameof(TrainingManufacturer), nameof(TrainingNameText));
        }
    }

    /// <summary>The game's FOV, a whole number from 50 to 140; anything else is refused with a notice.</summary>
    public string TrainingFovText
    {
        get => _get().TrainingFov.ToString(Inv);
        set
        {
            var text = (value ?? "").Trim();
            if (int.TryParse(text, NumberStyles.None, Inv, out var fov) && TrainingCapture.IsValidFov(fov))
            {
                if (fov != _get().TrainingFov)
                    Change(s => s.TrainingFov = fov);
            }
            else
            {
                Notify($"FOV \"{text}\" is not a whole number from {TrainingCapture.MinFov} to {TrainingCapture.MaxFov}; not changed");
            }
            Raise(nameof(TrainingFovText), nameof(TrainingNameText));
        }
    }

    /// <summary>Where training captures go: a full path, not inside a git repository; anything else is refused with a notice.</summary>
    public string TrainingFolder
    {
        get => _get().TrainingFolder;
        set
        {
            var text = (value ?? "").Trim();
            if (text.Length == 0)
                text = TrainingCapture.DefaultFolder;
            if (TrainingCapture.FolderProblem(text) is { } problem)
                Notify($"Training folder: {problem}; not changed");
            else if (!string.Equals(text, TrainingFolder, StringComparison.Ordinal))
                Change(s => s.TrainingFolder = text);
            Raise(nameof(TrainingFolder), nameof(TrainingNameText));
        }
    }

    /// <summary>Where the capture's manufacturer comes from: the ship on the Loadout page when its name says one, else the choice here.</summary>
    public string TrainingManufacturerNote
    {
        get
        {
            var s = _get();
            return TrainingCapture.ManufacturerOfShip(s.LoadoutShip) is { } m
                ? $"Taken from your ship on the Loadout page ({s.LoadoutShip}): {m}. The choice above is used only when no ship names one."
                : "The ship on the Loadout page names no manufacturer, so the choice above is used.";
        }
    }

    /// <summary>What the next training capture is called and where it goes.</summary>
    public string TrainingNameText
    {
        get
        {
            var s = _get();
            var prefix = TrainingCapture.Prefix(TrainingCapture.ManufacturerFor(s.LoadoutShip, s.TrainingManufacturer), s.TrainingFov);
            return $"{HotkeySettings.ComboFor(s, HotkeyAction.TrainingCapture)} saves the last frame read as {prefix}-NNNN.png (+ .json) in {s.TrainingFolder}; "
                + "never overwrites. Full frames (may show chat names): keep them out of the repo.";
        }
    }

    /// <summary>The last training capture's result, one line updated in place; empty until the first press.</summary>
    public string TrainingStatusText { get; private set; } = "";

    public void ShowTrainingResult(TrainingCaptureResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        TrainingStatusText = $"Training capture: {result.Text}";
        Notify(TrainingStatusText);
        Raise(nameof(TrainingStatusText));
    }

    /// <summary>Saves training frames by itself when the reader has trouble with one (Settings, Training captures).</summary>
    public bool AutoTrainingCapture
    {
        get => _get().AutoTrainingCapture;
        set { Change(s => s.AutoTrainingCapture = value); Raise(); }
    }

    private int _autoCaptures;

    /// <summary>The automatic captures this session, one line updated in place (no notice each time); empty until the first.</summary>
    public string AutoCaptureText { get; private set; } = "";

    /// <summary>An automatic capture finished (UI thread): counted when saved; a failure is said once in the line.</summary>
    public void RecordAutoCapture(TrainingCaptureResult result, string why, bool full)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Ok) _autoCaptures++;
        var noun = _autoCaptures == 1 ? "hard frame" : "hard frames";
        AutoCaptureText = result.Ok
            ? $"Auto capture: {_autoCaptures.ToString(Inv)} {noun} saved this session, last at {Clock().ToString("HH:mm", Inv)} ({why})"
              + (full ? "; the session's limit is reached" : "")
            : $"Auto capture: {result.Text}";
        Raise(nameof(AutoCaptureText));
    }

    public ICommand OpenAutoFolderCommand { get; }

    public ICommand MakeAutoZipCommand { get; }

    /// <summary>What the last zip of automatic captures did, one line; empty until the first.</summary>
    public string AutoZipText { get; private set; } = "";

    private void OpenAutoFolder()
    {
        var auto = AutoCaptureExport.AutoFolder(_get().TrainingFolder);
        try
        {
            Directory.CreateDirectory(auto);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notify($"Could not open {auto}: {ex.Message}");
            return;
        }
        RevealRequested?.Invoke(auto);
    }

    private void MakeAutoZip()
    {
        var zip = AutoCaptureExport.Zip(_get().TrainingFolder, Clock().LocalDateTime);
        AutoZipText = zip.Ok
            ? $"Zipped {zip.Frames.ToString(Inv)} {(zip.Frames == 1 ? "frame" : "frames")} to {Path.GetFileName(zip.Path)}. Look through them first: they are full screenshots and can show chat names."
            : $"Zip not made: {zip.Reason}";
        Raise(nameof(AutoZipText));
        if (zip.Path is { } path)
            RevealRequested?.Invoke(path);
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>Blank = off; otherwise a whole number of kg above 0.</summary>
    public string MaxMassText
    {
        get => _maxMassText;
        set
        {
            var text = (value ?? "").Trim();
            if (text.Length == 0)
            {
                Change(s => s.MaxMassKg = null);
                _maxMassText = "";
            }
            else if (int.TryParse(text, NumberStyles.Integer | NumberStyles.AllowThousands, Inv, out var kg) && kg > 0)
            {
                Change(s => s.MaxMassKg = kg);
                _maxMassText = MassText(kg);
            }
            else
            {
                Notify($"Max mass \"{text}\" is not a whole number of kg above 0; not changed");
                _maxMassText = MassText(_get().MaxMassKg);
            }
            Raise();
        }
    }

    private static string MassText(int? kg) => kg?.ToString(Inv) ?? "";

    public bool ShowSellValue
    {
        get => _get().ShowSellValue;
        set
        {
            Change(s => s.ShowSellValue = value);
            Raise();
        }
    }

    public string PriceAgeText => _prices is not { } book
        ? "No prices yet (UEX not reached and nothing cached)"
        : $"Prices from UEX, {Age(book.FetchedAt)} old";

    /// <summary>The price modes offered in the app window, in <see cref="Core.Pricing.PriceMode"/> order.</summary>
    public IReadOnlyList<string> PriceModes { get; } =
    [
        "In-game price only",
        "In-game, plus market when 2x higher",
        "Market price when known",
    ];

    /// <summary>Index into <see cref="PriceModes"/>: the setting <see cref="Settings.PriceMode"/>.</summary>
    public int PriceModeIndex
    {
        get => (int)_get().PriceMode;
        set
        {
            if (value < 0 || value >= PriceModes.Count || value == PriceModeIndex)
                return;
            Change(s => s.PriceMode = (PriceMode)value);
            Raise();
        }
    }

    public string MarketAgeText => _market is not { } m
        ? "No player-market listings yet (UEX not reached and nothing cached)"
        : $"Player-market listings from UEX{(m.FetchedAt is { } at ? $", {Age(at)} old" : "")}; median of 3 or more, rough";

    public string YieldAgeText => _yields is not { } y
        ? "No UEX refinery data yet: modifiers count as 0 unless you set them"
        : $"Refinery data from UEX, {Age(y.FetchedAt)} old";

    private string Age(DateTimeOffset at)
    {
        var age = Clock() - at;
        if (age < TimeSpan.FromMinutes(1))
            return "under a minute";
        if (age < TimeSpan.FromHours(1))
            return $"{(int)age.TotalMinutes} min";
        if (age < TimeSpan.FromDays(2))
            return $"{(int)age.TotalHours} h {age.Minutes} min";
        return $"{(int)age.TotalDays} days";
    }

    public bool ShowRawRead
    {
        get => _get().ShowRawRead;
        set
        {
            Change(s => s.ShowRawRead = value);
            Raise(nameof(ShowRawRead), nameof(PingLines));
        }
    }

    /// <summary>0.3..1.0; NaN or infinity is rejected.</summary>
    public double Opacity
    {
        get => _get().OverlayOpacity;
        set
        {
            if (!double.IsFinite(value))
                Notify("Opacity must be a number; not changed");
            else
                Change(s => s.OverlayOpacity = Math.Clamp(value, Settings.MinOpacity, Settings.MaxOpacity));
            Raise();
        }
    }


    /// <summary>The app window's themes, by name (Graphite Gold first, the default).</summary>
    public IReadOnlyList<string> ThemeNames { get; } = Mining.App.Themes.ThemeManager.All.Select(t => t.Name).ToList();

    /// <summary>The chosen theme's place in <see cref="ThemeNames"/>; choosing one repaints the window and saves it.</summary>
    public int ThemeIndex
    {
        get
        {
            var id = Mining.App.Themes.ThemeManager.Find(_get().Theme).Id;
            return Mining.App.Themes.ThemeManager.All.ToList().FindIndex(t => t.Id == id);
        }
        set
        {
            var all = Mining.App.Themes.ThemeManager.All;
            if (value < 0 || value >= all.Count)
                return;
            var id = all[value].Id;
            Change(s => s.Theme = id);
            Mining.App.Themes.ThemeManager.Apply(id);
            Raise();
        }
    }
    /// <summary>The overlay's panel group follows the game's panel as the HUD sways with the ship.</summary>
    public bool FollowPanelDrift
    {
        get => _get().FollowPanelDrift;
        set { Change(s => s.FollowPanelDrift = value); Raise(); }
    }

    public bool ShowTopLine
    {
        get => _get().ShowTopLine;
        set { Change(s => s.ShowTopLine = value); Raise(); }
    }

    public bool ShowRarityColour
    {
        get => _get().ShowRarityColour;
        set { Change(s => s.ShowRarityColour = value); Raise(); }
    }

    public bool ShowQualityRing
    {
        get => _get().ShowQualityRing;
        set { Change(s => s.ShowQualityRing = value); Raise(); }
    }

    public bool ShowCannotMinePill
    {
        get => _get().ShowCannotMinePill;
        set { Change(s => s.ShowCannotMinePill = value); Raise(); }
    }

    public bool ShowBreakPill
    {
        get => _get().ShowBreakPill;
        set { Change(s => s.ShowBreakPill = value); Raise(); }
    }

    // ---------------------------------------------------------------- refinery

    public IReadOnlyList<string> Stations
    {
        get
        {
            var list = new List<string> { RefineryMethods.DefaultStation };
            void Add(string? s)
            {
                if (!string.IsNullOrWhiteSpace(s) && !list.Contains(s, StringComparer.OrdinalIgnoreCase))
                    list.Add(s);
            }
            Add(_get().RefineryStation);
            foreach (var s in _yields?.Stations ?? [])
                Add(s);
            return list;
        }
    }

    public string SelectedStation
    {
        get => string.IsNullOrWhiteSpace(_get().RefineryStation) ? RefineryMethods.DefaultStation : _get().RefineryStation.Trim();
        set
        {
            if (string.IsNullOrWhiteSpace(value) || string.Equals(value, SelectedStation, StringComparison.Ordinal))
                return;
            Change(s => s.RefineryStation = value);
            ModifierRows = BuildModifierRows();
            Raise(nameof(SelectedStation), nameof(ModifierRows), nameof(RefineryNote), nameof(Stations));
        }
    }

    public string RefineryNote => $"value at {SelectedStation}, best of Dinyx/Pyrometric/Ferron, no fees";

    public IReadOnlyList<ModifierRow> ModifierRows { get; private set; }

    public IReadOnlyList<BaseYieldRow> BaseYieldRows { get; }

    private List<ModifierRow> BuildModifierRows()
    {
        var station = SelectedStation;
        _get().StationModifierOverrides.TryGetValue(station, out var overrides);
        return _catalog.Ores
            .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
            .Select(o => new ModifierRow(
                o.Name,
                _yields?.ModifierFor(station, o.Name) is { } uex ? Signed(uex) : "-",
                overrides is not null && overrides.TryGetValue(o.Name, out var mine) ? Num(mine) : "",
                AcceptModifier))
            .ToList();
    }

    private bool AcceptModifier(ModifierRow row, string text)
    {
        var station = SelectedStation;
        if (text.Length == 0)
        {
            Change(s =>
            {
                if (s.StationModifierOverrides.TryGetValue(station, out var ores))
                {
                    ores.Remove(row.Ore);
                    if (ores.Count == 0)
                        s.StationModifierOverrides.Remove(station);
                }
            });
            return true;
        }
        if (!TryNumber(text, -100, 100, out var points))
        {
            Notify($"Modifier for {row.Ore} must be a number of points from -100 to 100; not changed");
            return false;
        }
        Change(s =>
        {
            if (!s.StationModifierOverrides.TryGetValue(station, out var ores))
            {
                ores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                s.StationModifierOverrides[station] = ores;
            }
            ores[row.Ore] = points;
        });
        return true;
    }

    private bool AcceptBaseYield(BaseYieldRow row, string text)
    {
        if (text.Length == 0)
        {
            Change(s => s.MethodBaseYields.Remove(row.Method));
            return true;
        }
        if (!TryNumber(text, 0, 100, out var percent))
        {
            Notify($"Base yield for {row.Method} must be a percentage from 0 to 100; not changed");
            return false;
        }
        Change(s => s.MethodBaseYields[row.Method] = percent);
        return true;
    }

    private static bool TryNumber(string text, double min, double max, out double value) =>
        double.TryParse(text.TrimEnd('%').Trim(), NumberStyles.Float, Inv, out value)
        && double.IsFinite(value) && value >= min && value <= max;

    private static string Num(double v) => v.ToString("0.##", Inv);

    /// <summary>A figure with its sign: "+25", "−30" (a true minus, not a hyphen), "0".</summary>
    internal static string Signed(double v) => v > 0 ? "+" + Num(v) : v < 0 ? "−" + Num(-v) : Num(v);

    // ---------------------------------------------------------------- saving

    private void Change(Action<Settings> mutate)
    {
        var s = _get();
        mutate(s);
        try
        {
            _save(s);
        }
        catch (Exception ex)
        {
            Notify($"Settings not saved: {ex.Message}");
        }
    }
}
