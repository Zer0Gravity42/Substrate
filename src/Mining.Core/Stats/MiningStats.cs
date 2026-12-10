using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mining.Core.Alerts;
using Mining.Core.Health;
using Mining.Core.Loadout;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Core.Stats;

/// <summary>
/// Counts what the player mines, from the readings the app already makes: distinct rocks scanned, the break verdict for
/// each, pings by state, scans per ore, sessions, refinery orders. The lifetime counts stay in stats.json on this PC. While
/// sharing is on (<see cref="SetSharing"/>) the same events also fill a <see cref="ShareBuffer"/> for the next summary;
/// while it is off nothing is kept for sharing. Thread-safe: the read thread, the UI thread and the sender all use it.
/// </summary>
public sealed partial class MiningStats
{
    /// <summary>A rock's ping is the last matched far-scan signature within this time before its panel was read.</summary>
    public static readonly TimeSpan PingContext = TimeSpan.FromMinutes(1);

    /// <summary>Most session minutes one checkpoint can add (a PC that slept between two is not counted as played).</summary>
    public const int MaxMinutesPerCheckpoint = 60;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private readonly Lock _gate = new();
    private readonly string _path;
    private readonly OreCatalog _catalog;
    private readonly RockMemory _rocks = new();
    private readonly PresenceMemory<string> _pings = new(AlertEngine.ForgetAfter);
    private StatsFile _file;
    private (int Number, DateTime At)? _lastMatch;
    private HealthSnapshot? _lastHealth;
    private DateTime? _checkpoint;
    private double _minuteCarry;
    private bool _dirty;

    private MiningStats(string path, OreCatalog catalog, StatsFile file)
    {
        _path = path;
        _catalog = catalog;
        _file = file;
    }

    /// <summary>Reads stats.json, or starts from zero when it is missing, damaged or of an unknown version.</summary>
    public static MiningStats Load(string path, OreCatalog catalog)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(catalog);
        StatsFile? file = null;
        try
        {
            if (File.Exists(path)) file = JsonSerializer.Deserialize<StatsFile>(File.ReadAllText(path), Json);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            file = null;
        }
        if (file is null || file.Version != StatsFile.CurrentVersion || file.Lifetime is null) file = new StatsFile();
        file.Lifetime.PingsByState = new Dictionary<string, int>(file.Lifetime.PingsByState ?? [], StringComparer.Ordinal);
        file.Lifetime.ScansPerOre = new Dictionary<string, int>(file.Lifetime.ScansPerOre ?? [], StringComparer.Ordinal);
        if (file.Share is { } share) share.Pending ??= new ShareBuffer();
        return new MiningStats(path, catalog, file);
    }

    /// <summary>Raised (on the thread that counted) when a lifetime count changed; the app window refreshes its card.</summary>
    public event Action? Changed;

    /// <summary>A copy of the lifetime counts.</summary>
    public StatsCounters Lifetime
    {
        get { lock (_gate) return Copy(_file.Lifetime); }
    }

    /// <summary>True while sharing is on (a buffer is being kept). Cheap: no copy is made.</summary>
    public bool IsSharing
    {
        get { lock (_gate) return _file.Share is not null; }
    }

    /// <summary>A copy of the sharing state, or null while sharing is off.</summary>
    public ShareState? Share
    {
        get { lock (_gate) return _file.Share is null ? null : Copy(_file.Share); }
    }

    /// <summary>
    /// Sharing on starts a buffer for the next summary (keeping one already there); off drops it, and with it everything not yet
    /// made into a summary.
    /// </summary>
    public void SetSharing(bool on)
    {
        lock (_gate)
        {
            if (on && _file.Share is null) _file.Share = new ShareState();
            else if (!on && _file.Share is not null) _file.Share = null;
            else return;
            _dirty = true;
        }
    }

    /// <summary>
    /// Counts one read. Each distinct rock and each ping sighting counts once; only a confirmed, valid panel is a rock.
    /// While sharing is on the read also goes into the buffer (and the reader's own counts with it).
    /// </summary>
    public void Observe(OverlayState state, StatsContext context, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(context);
        var changed = false;
        lock (_gate)
        {
            var share = _file.Share?.Pending;
            CountHealth(state, context, share);
            if (state.Status != EngineStatus.Active) return;
            if (share is not null)
            {
                if (context.GameBuild is { Length: > 0 } build) share.GameBuild = build;
                if (context.FrameWidth > 0 && context.FrameHeight > 0) (share.ScreenWidth, share.ScreenHeight) = (context.FrameWidth, context.FrameHeight);
            }
            changed |= CountPings(state.Pings, share, nowUtc);
            changed |= CountRock(state, context, share, nowUtc);
            if (changed) _dirty = true;
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>The start of an app run.</summary>
    public void StartSession(DateTime nowUtc)
    {
        lock (_gate)
        {
            _file.Lifetime.Sessions++;
            if (_file.Share?.Pending is { } share)
            {
                share.Sessions++;
                if (UsageDayRow(share, Day(nowUtc)) is { } startedOn) startedOn.Sessions++;
                var day = Day(nowUtc);
                if (!share.OpenedDays.Contains(day))
                {
                    share.OpenedDays.Add(day);
                    share.OpenedDays.Sort(StringComparer.Ordinal);
                    if (share.OpenedDays.Count > ShareBuffer.MaxOpenedDays)
                        share.OpenedDays.RemoveRange(0, share.OpenedDays.Count - ShareBuffer.MaxOpenedDays);
                }
            }
            _checkpoint = nowUtc;
            _minuteCarry = 0;
            _dirty = true;
        }
        Changed?.Invoke();
    }

    /// <summary>Adds the whole minutes since the last checkpoint (at most <see cref="MaxMinutesPerCheckpoint"/>); call it now and then and at exit.</summary>
    public void Checkpoint(DateTime nowUtc)
    {
        long add;
        lock (_gate)
        {
            if (_checkpoint is not { } last) return;
            var minutes = Math.Clamp((nowUtc - last).TotalMinutes, 0, MaxMinutesPerCheckpoint) + _minuteCarry;
            add = (long)Math.Floor(minutes);
            _minuteCarry = minutes - add;
            _checkpoint = nowUtc;
            if (add <= 0) return;
            _file.Lifetime.SessionMinutes += add;
            if (_file.Share?.Pending is { } share)
            {
                share.SessionMinutes += add;
                if (UsageDayRow(share, Day(nowUtc)) is { } usage) usage.Minutes += (int)add;
            }
            _dirty = true;
        }
        Changed?.Invoke();
    }

    public void RefineryOrderAdded() => Count(c => c.RefineryOrdersAdded++, b => b.RefineryAdded++);

    public void RefineryOrderCompleted() => Count(c => c.RefineryOrdersCompleted++, b => b.RefineryCompleted++);

    /// <summary>Orders that finished, as ledger entries. The shared summary takes them in from the buffer (filled in a later step).</summary>
    public void RefineryFinished(IReadOnlyList<Refining.LedgerEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        Count(null, b =>
        {
            foreach (var e in entries)
            {
                if (b.RefineryRows.Count < ShareBuffer.MaxRefineryRows) b.RefineryRows.Add(e);
                else b.RefineryRowsLeftOut++;
                if (e.ScuOut is not > 0) continue;
                var material = OreName(e.Material, inert: false);
                var row = b.Resources.FirstOrDefault(r => r.Day == e.Day && r.Material == material);
                if (row is null)
                {
                    if (b.Resources.Count >= ShareBuffer.MaxResourceRows) continue;
                    b.Resources.Add(row = new ResourceDay { Day = e.Day, Material = material });
                }
                row.Scu += e.ScuOut.Value;
            }
        });
    }

    /// <summary>
    /// Places the player flew to (UTC day and a plain place name each, see <see cref="Logging.GameLogRoute"/>), in the order they
    /// happened. A place the same as the day's last is not counted again; a day keeps <see cref="ShareBuffer.MaxRoutePlaces"/>
    /// and the buffer <see cref="ShareBuffer.MaxRouteDays"/> days. Kept only while sharing is on.
    /// </summary>
    public void RouteSteps(IReadOnlyList<Logging.RouteStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        Count(null, b =>
        {
            foreach (var step in steps)
            {
                if (step is null || !DayShape().IsMatch(step.Day ?? "") || Logging.GameLogRoute.Place(step.Place) is not { } place) continue;
                if (!b.Routes.TryGetValue(step.Day!, out var places))
                {
                    if (b.Routes.Count >= ShareBuffer.MaxRouteDays)
                    {
                        var oldest = b.Routes.Keys.Order(StringComparer.Ordinal).First();
                        if (string.CompareOrdinal(step.Day, oldest) <= 0) continue; // older than everything kept
                        b.RoutePlacesLeftOut += b.Routes[oldest].Count;
                        b.Routes.Remove(oldest);
                    }
                    b.Routes[step.Day!] = places = [];
                }
                if (places.Count > 0 && places[^1] == place) continue;
                if (places.Count >= ShareBuffer.MaxRoutePlaces) b.RoutePlacesLeftOut++;
                else places.Add(place);
            }
        });
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex DayShape();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,63}$")]
    private static partial Regex ShipClass();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]{0,39}$")]
    private static partial Regex FeatureName();

    /// <summary>The buffer's row for <paramref name="day"/>, made when missing; null when the buffer is full of newer days.</summary>
    private static UsageDay? UsageDayRow(ShareBuffer b, string day)
    {
        var row = b.UsageDays.FirstOrDefault(u => u.Day == day);
        if (row is not null) return row;
        if (b.UsageDays.Count >= ShareBuffer.MaxUsageDays)
        {
            var oldest = b.UsageDays.MinBy(u => u.Day, StringComparer.Ordinal)!;
            if (string.CompareOrdinal(day, oldest.Day) <= 0) return null;
            b.UsageDays.Remove(oldest);
        }
        b.UsageDays.Add(row = new UsageDay { Day = day });
        return row;
    }

    /// <summary>One minute with the game window found (call it once a minute while it is). Shared only.</summary>
    public void GameMinute(DateTime nowUtc) => Count(null, b =>
    {
        if (UsageDayRow(b, Day(nowUtc)) is { } row) row.GameMinutes++;
    });

    /// <summary>One minute in the ship Game.log names as the player's own (its class id, letters, digits and underscores only). Shared only.</summary>
    public void ShipMinute(string? shipClass, DateTime nowUtc)
    {
        if (shipClass is null || !ShipClass().IsMatch(shipClass)) return;
        Count(null, b =>
        {
            var day = Day(nowUtc);
            var row = b.ShipMinutes.FirstOrDefault(r => r.Day == day && r.Ship == shipClass);
            if (row is null)
            {
                if (b.ShipMinutes.Count >= ShareBuffer.MaxShipRows) return;
                b.ShipMinutes.Add(row = new ShipDay { Day = day, Ship = shipClass });
            }
            row.Minutes++;
        });
    }

    /// <summary>A UEX price fetch finished: <paramref name="ok"/> false when it failed. Shared only.</summary>
    public void PriceLookup(bool ok) => Count(null, b =>
    {
        b.PriceLookups++;
        if (!ok) b.PriceFailures++;
    });

    /// <summary>A hotkey action was used (its name, such as "Mute"). Shared only.</summary>
    public void HotkeyUsed(string? action) => CountName(action, b => b.Hotkeys, ShareBuffer.MaxHotkeyNames);

    /// <summary>A setting was changed (its property name, never its value). Shared only.</summary>
    public void SettingChanged(string? name) => CountName(name, b => b.SettingsChanged, ShareBuffer.MaxSettingNames);

    private void CountName(string? name, Func<ShareBuffer, Dictionary<string, int>> pick, int max)
    {
        if (name is null || !FeatureName().IsMatch(name)) return;
        Count(null, b =>
        {
            var counts = pick(b);
            if (counts.ContainsKey(name) || counts.Count < max) counts[name] = counts.GetValueOrDefault(name) + 1;
        });
    }

    /// <summary>How frames are captured: "wgc" or "gdi" (anything else is ignored). Shared only.</summary>
    public void CaptureUsed(string? method)
    {
        if (method is not ("wgc" or "gdi")) return;
        Count(null, b => b.Capture = method);
    }

    /// <summary>
    /// The place for a future "rock finished" signal (a rock fractured or mined out). Nothing calls it yet: the app cannot see a
    /// rock break, and Game.log records no break event.
    /// </summary>
    public void RockFinished() => Count(c => c.RocksFinished++, null);

    /// <summary>A page of the app window was opened (shared only; the id is the page's own, such as "scan").</summary>
    public void PageUsed(string page)
    {
        if (string.IsNullOrWhiteSpace(page)) return;
        Count(null, b =>
        {
            if (b.Pages.ContainsKey(page) || b.Pages.Count < ShareBuffer.MaxPages) b.Pages[page] = b.Pages.GetValueOrDefault(page) + 1;
        });
    }

    /// <summary>A Discord link event by short name ("signIn", "saveOk", "saveFailed"): counted, with no account detail. Shared only.</summary>
    public void AccountEvent(string? name) => CountName(name, b => b.AccountEvents, ShareBuffer.MaxAccountEvents);

    public void UpdateNoticeShown() => Count(null, b => b.UpdateNoticeShown++);

    public void UpdateAccepted() => Count(null, b => b.UpdateAccepted++);

    /// <summary>An update failed to download or install, or the updater put the old version back.</summary>
    public void UpdateFailed() => Count(null, b => b.UpdateFailed++);

    /// <summary>An unexpected error the app caught: its type name and a hash of its stack, never the message or paths.</summary>
    public void RecordCrash(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        var type = ex.GetType().FullName ?? ex.GetType().Name;
        var stack = StackHash(ex);
        Count(null, b =>
        {
            var row = b.Crashes.FirstOrDefault(c => c.Type == type && c.Stack == stack);
            if (row is null)
            {
                if (b.Crashes.Count >= ShareBuffer.MaxCrashRows) return;
                b.Crashes.Add(row = new CrashCount { Type = type, Stack = stack });
            }
            row.N++;
        });
    }

    /// <summary>
    /// Takes what was gathered for sharing and starts a fresh buffer; null when sharing is off or nothing is new. Records
    /// <paramref name="nowUtc"/> as when the last summary was made.
    /// </summary>
    public ShareBuffer? TakePending(DateTime nowUtc)
    {
        lock (_gate)
        {
            if (_file.Share is not { } share || share.Pending.IsEmpty) return null;
            var taken = share.Pending;
            share.Pending = new ShareBuffer { GameBuild = taken.GameBuild, ScreenWidth = taken.ScreenWidth, ScreenHeight = taken.ScreenHeight, Capture = taken.Capture };
            share.LastSummaryUtc = nowUtc;
            _dirty = true;
            return taken;
        }
    }

    /// <summary>Writes stats.json through a temporary file, so a crash never leaves half a file. Throws on I/O failure.</summary>
    public void Save()
    {
        string text;
        lock (_gate)
        {
            text = JsonSerializer.Serialize(_file, Json);
            _dirty = false;
        }
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, _path, overwrite: true);
    }

    /// <summary>Saves when something changed since the last save; a failed write is tried again next time. Never throws.</summary>
    public void SaveIfChanged()
    {
        lock (_gate)
            if (!_dirty) return;
        try
        {
            Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lock (_gate) _dirty = true;
        }
    }

    /// <summary>A short hash of the stack's method names (no file paths or line numbers, which differ between PCs).</summary>
    public static string StackHash(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        var frames = (ex.StackTrace ?? "").Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("at ", StringComparison.Ordinal))
            .Select(l => InPath().Replace(l, ""));
        var text = ex.GetType().FullName + "\n" + string.Join("\n", frames);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
    }

    [GeneratedRegex(@"\s+in\s+.*$")]
    private static partial Regex InPath();

    private void Count(Action<StatsCounters>? lifetime, Action<ShareBuffer>? share)
    {
        var changed = false;
        lock (_gate)
        {
            if (lifetime is not null) { lifetime(_file.Lifetime); changed = true; }
            if (share is not null && _file.Share?.Pending is { } buffer) share(buffer);
            _dirty = true;
        }
        if (changed) Changed?.Invoke();
    }

    private void CountHealth(OverlayState state, StatsContext context, ShareBuffer? share)
    {
        var now = state.Health;
        var last = _lastHealth;
        _lastHealth = now;
        if (share is null || now is null) return;
        // A new reader (counts went down) starts again from zero.
        if (last is null || now.PingsRead < last.PingsRead || now.PanelsFound < last.PanelsFound) last = new HealthSnapshot(0, 0, 0, 0, 0, HealthLevel.Green);
        var pings = now.PingsRead - last.PingsRead;
        var unclearPings = Math.Max(0, now.PingsUnclear - last.PingsUnclear);
        var panels = now.PanelsFound - last.PanelsFound;
        var invalidPanels = Math.Max(0, panels - (now.PanelsValid - last.PanelsValid));
        var doubt = state.Doubt?.Reason;
        if (pings + panels == 0 && doubt is null) return;

        var row = share.Reader.FirstOrDefault(r => r.Hud == context.Hud && r.Fov == context.Fov && r.Height == context.FrameHeight && r.Mode == context.ReaderMode);
        if (row is null)
        {
            if (share.Reader.Count >= ShareBuffer.MaxReaderRows) return;
            share.Reader.Add(row = new ReaderCount { Hud = context.Hud, Fov = context.Fov, Height = context.FrameHeight, Mode = context.ReaderMode });
        }
        var unclear = unclearPings + invalidPanels;
        row.Attempted += pings + panels;
        row.Unclear += unclear;
        row.Succeeded += Math.Max(0, pings + panels - unclear);
        if (unclearPings > 0) row.Reasons["ping unclear"] = row.Reasons.GetValueOrDefault("ping unclear") + unclearPings;
        if (invalidPanels > 0) row.Reasons["panel invalid"] = row.Reasons.GetValueOrDefault("panel invalid") + invalidPanels;
        if (doubt is not null) row.Reasons[doubt] = row.Reasons.GetValueOrDefault(doubt) + 1;
    }

    private bool CountPings(IReadOnlyList<PingView> pings, ShareBuffer? share, DateTime now)
    {
        var keys = new List<(string Key, PingResult Ping)>();
        foreach (var view in pings ?? [])
        {
            var ping = view.Result;
            if (ping.State == PingState.Ship || StateName(ping.State) is null) continue;
            var key = ping.Number is int n ? "n:" + n.ToString(CultureInfo.InvariantCulture) : PlaceKey(ping.Bounds);
            keys.Add((key, ping));
            _pings.Refresh(key, now);
            if (ping.State == PingState.Match && ping.Number is int matched) _lastMatch = (matched, now);
        }
        _pings.Prune(now);

        var counted = false;
        foreach (var (key, ping) in keys)
        {
            if (!_pings.Add(key, now)) continue;
            var state = StateName(ping.State)!;
            _file.Lifetime.PingsByState[state] = _file.Lifetime.PingsByState.GetValueOrDefault(state) + 1;
            counted = true;
            if (share is null || ping.Number is not int signature) continue;

            var day = Day(now);
            string? ore = null;
            int? count = null;
            if (ping.State == PingState.Match && ping.Candidates.Count > 0)
            {
                ore = ping.Candidates[0].Ore.Name;
                count = ping.Candidates[0].Count;
            }
            var row = share.Pings.FirstOrDefault(p => p.Day == day && p.Signature == signature && p.State == state && p.Ore == ore && p.Count == count);
            if (row is null)
            {
                if (share.Pings.Count >= ShareBuffer.MaxPingRows) continue;
                share.Pings.Add(row = new PingCount { Day = day, Signature = signature, State = state, Ore = ore, Count = count });
            }
            row.N++;
        }
        return counted;
    }

    private bool CountRock(OverlayState state, StatsContext context, ShareBuffer? share, DateTime now)
    {
        if (state.Panel is not { Pending: false, Summary: { } summary, Validation.IsValid: true } panel) return false;
        var reading = panel.Reading;
        if (_rocks.Seen(RockMemory.KeyOf(reading, summary), now)) return false;

        var lifetime = _file.Lifetime;
        lifetime.RocksScanned++;
        var ores = summary.Rows.Select(r => new OreShare(OreName(r.OreName, r.IsInert), r.Percent, r.IsInert ? null : r.Quality)).ToList();
        foreach (var ore in ores.Select(o => o.Ore).Where(o => o is not ("Inert" or "Unknown")).Distinct(StringComparer.Ordinal))
            lifetime.ScansPerOre[ore] = lifetime.ScansPerOre.GetValueOrDefault(ore) + 1;

        BreakVerdict? verdict = null;
        try
        {
            verdict = context.Verdict?.Invoke(reading);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // No verdict for this rock; it still counts as scanned.
        }
        switch (verdict)
        {
            case BreakVerdict.Yes: lifetime.RocksCanBreak++; break;
            case BreakVerdict.No: lifetime.RocksCannotBreak++; break;
            case BreakVerdict.Unsure: lifetime.RocksBreakUnsure++; break;
        }

        if (share is null) return true;
        var day = Day(now);
        if (share.Rocks.Count >= ShareBuffer.MaxRocks)
        {
            share.RocksLeftOut++;
        }
        else
        {
            var ping = _lastMatch is { } m && now - m.At <= PingContext ? m.Number : (int?)null;
            share.Rocks.Add(new RockRecord(day, context.GameBuild, context.System, context.Ship, context.Hud, ores,
                reading.MassKg, reading.ResistancePct, reading.Instability, reading.TotalScu, reading.Badge.ToString(), ping,
                verdict switch { BreakVerdict.Yes => "can", BreakVerdict.No => "cannot", BreakVerdict.Unsure => "unsure", _ => null },
                context.BreakMode, state.Doubt is null));
        }
        if (context.Loadout is { } loadout)
        {
            var row = share.Loadouts.FirstOrDefault(l => l.Day == day && l.Ship == loadout.Ship && l.Gadget == loadout.Gadget
                && l.Heads.SequenceEqual(loadout.Heads) && l.Modules.SequenceEqual(loadout.Modules));
            if (row is null && share.Loadouts.Count < ShareBuffer.MaxLoadoutRows)
                share.Loadouts.Add(row = new LoadoutCount { Day = day, Ship = loadout.Ship, Heads = [.. loadout.Heads], Modules = [.. loadout.Modules], Gadget = loadout.Gadget });
            if (row is not null) row.N++;
        }
        return true;
    }

    /// <summary>A catalog ore name, "Inert", or "Unknown" for anything the catalog does not know (never raw screen text).</summary>
    private string OreName(string name, bool inert) => inert ? "Inert" : _catalog.Find(name)?.Name ?? "Unknown";

    private static string? StateName(PingState state) => state switch
    {
        PingState.Match => "match",
        PingState.Complex => "complex",
        PingState.NoMatch => "no_match",
        PingState.Unclear => "unclear",
        PingState.Salvage => "salvage",
        PingState.Ground => "ground",
        _ => null,
    };

    /// <summary>An unread ping has no number: it is keyed by where it stands, in 64-pixel cells.</summary>
    private static string PlaceKey(PixelRect r) =>
        string.Create(CultureInfo.InvariantCulture, $"at:{(r.X + r.Width / 2) / 64}:{(r.Y + r.Height / 2) / 64}");

    private static string Day(DateTime utc) => utc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Json), Json)!;
}
