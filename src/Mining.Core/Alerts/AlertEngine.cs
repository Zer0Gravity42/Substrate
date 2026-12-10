using System.Globalization;
using Mining.Core.Analysis;
using Mining.Core.Config;
using Mining.Core.Loadout;
using Mining.Core.Ores;
using Mining.Core.Overlay;
using Mining.Core.Reading;

namespace Mining.Core.Alerts;

/// <summary>
/// Turns per-tick readings into one-shot alerts. A ping number, and a panel rock (<see cref="PanelKeys.Rock"/>:
/// mass, total SCU and rows, not its position), is remembered until it has been absent for
/// <see cref="ForgetAfter"/>, so a one-read dropout ("Reading…", a missed header glyph) never replays
/// a sound. Settings are read through the supplied function on every call. Not thread-safe.
/// </summary>
public sealed class AlertEngine
{
    public const string CannotMineText = "Cannot mine this";
    public const string CanMineText = "Can mine this";

    /// <summary>How long a ping number or rock must be absent before it may alert again.</summary>
    public static readonly TimeSpan ForgetAfter = TimeSpan.FromSeconds(3);

    private static readonly IReadOnlyList<Alert> None = Array.Empty<Alert>();

    private readonly Func<Settings> _settings;
    private readonly OreCatalog _catalog;
    private readonly Func<DateTime> _clock;

    private readonly PresenceMemory<int> _alertedNumbers = new(ForgetAfter);
    private readonly Dictionary<string, RockMemory> _rocks = new();

    private sealed class RockMemory
    {
        public DateTime LastSeen;
        public readonly HashSet<int> AlertedRows = new();
        public bool CannotMineFired;
        public bool CanMineFired;
    }

    /// <param name="clock">For the forget delay; defaults to <see cref="DateTime.UtcNow"/>.</param>
    public AlertEngine(Func<Settings> settings, OreCatalog? catalog = null, Func<DateTime>? clock = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _catalog = catalog ?? OreCatalog.Default;
        _clock = clock ?? (() => DateTime.UtcNow);
    }

    /// <summary>Call every tick, with an empty list when there are no tags.</summary>
    public IReadOnlyList<Alert> OnPings(IReadOnlyList<(PingResult Result, TagView Tag)> pings)
    {
        ArgumentNullException.ThrowIfNull(pings);
        var now = _clock();

        foreach (var (result, _) in pings)
        {
            if (result?.Number is int n)
                _alertedNumbers.Refresh(n, now);
        }
        _alertedNumbers.Prune(now);

        List<Alert>? alerts = null;
        foreach (var (result, tag) in pings)
        {
            if (result?.Number is not int number || tag is null)
                continue;
            // Salvage markers and ship groups are never ore, whatever tag or number they carry.
            if (result.State is PingState.Salvage or PingState.Ground or PingState.Ship)
                continue;
            if (tag.Kind is not (TagKind.Target or TagKind.ComplexTarget))
                continue;
            if (!_alertedNumbers.Add(number, now))
                continue;

            (alerts ??= new()).Add(new Alert(AlertKind.TargetFound, tag.Text, null));
        }
        return alerts ?? None;
    }

    /// <summary>
    /// Call every tick; all null when no panel is on screen. An invalid (or unvalidated) panel produces no
    /// alerts. A rock is forgotten once no valid panel has shown it for <see cref="ForgetAfter"/>.
    /// The summary is accepted for callers' convenience but is not used for decisions.
    /// </summary>
    public IReadOnlyList<Alert> OnPanel(PanelReading? panel, PanelValidation? validation, PanelSummary? summary)
    {
        var now = _clock();
        foreach (var stale in _rocks.Where(r => now - r.Value.LastSeen >= ForgetAfter).Select(r => r.Key).ToList())
            _rocks.Remove(stale);

        if (panel is null || validation is not { IsValid: true })
            return None;

        var key = PanelKeys.Rock(panel);
        if (!_rocks.TryGetValue(key, out var rock))
            _rocks[key] = rock = new RockMemory();
        rock.LastSeen = now;

        var settings = _settings() ?? throw new InvalidOperationException("Settings provider returned null.");
        var alerts = new List<Alert>();

        // The maths decides, never the game's badge: the saved rig says this rock cannot be broken. No rig, no cannot-mine alert.
        var verdict = RockRig.Verdict(panel, settings, GearCatalog.Default)?.Verdict;
        var cannotMine = verdict == BreakVerdict.No;
        if (cannotMine && !rock.CannotMineFired)
        {
            rock.CannotMineFired = true;
            alerts.Add(new Alert(AlertKind.CannotMine, CannotMineText, null));
        }

        var rows = panel.Rows ?? [];
        var resolved = new ResolvedName[rows.Count];
        for (var i = 0; i < rows.Count; i++)
            resolved[i] = _catalog.ResolvePanelName(rows[i].OreText);

        // Can mine: the maths says the saved rig breaks it. The game's badge is never read for this.
        if (verdict == BreakVerdict.Yes && !rock.CanMineFired)
        {
            var hasTarget = false;
            for (var i = 0; i < rows.Count && !hasTarget; i++)
                hasTarget = resolved[i].Ore is { } ore && ContainsIgnoreCase(settings.TargetOres, ore.Name);
            if (hasTarget)
            {
                rock.CanMineFired = true;
                alerts.Add(new Alert(AlertKind.CanMine, CanMineText, null));
            }
        }

        for (var i = 0; i < rows.Count; i++)
        {
            if (resolved[i].IsInert || rock.AlertedRows.Contains(i))
                continue;

            var row = rows[i];
            var name = resolved[i].Ore?.Name ?? row.OreText.Trim();
            if (row.Quality < settings.QualityThresholdFor(name))
                continue;

            rock.AlertedRows.Add(i);
            var text = $"{name}, {row.Quality.ToString(CultureInfo.InvariantCulture)}";
            alerts.Add(new Alert(AlertKind.QualityHit, text, text));
        }

        return alerts.Count == 0 ? None : alerts;
    }

    private static bool ContainsIgnoreCase(IEnumerable<string>? names, string oreName)
    {
        if (names is null)
            return false;
        foreach (var name in names)
        {
            if (string.Equals(name, oreName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}

/// <summary>
/// Keys remembered until they have been absent for a hold time: <see cref="Refresh"/> marks a remembered
/// key as seen now, <see cref="Prune"/> forgets keys last seen at least the hold time ago. Not thread-safe.
/// </summary>
public sealed class PresenceMemory<TKey>(TimeSpan hold) where TKey : notnull
{
    private readonly Dictionary<TKey, DateTime> _lastSeen = new();

    public TimeSpan Hold { get; } = hold;

    public bool Contains(TKey key) => _lastSeen.ContainsKey(key);

    /// <summary>Marks a remembered key as seen at <paramref name="now"/>; does nothing for a key not remembered.</summary>
    public void Refresh(TKey key, DateTime now)
    {
        if (_lastSeen.ContainsKey(key))
            _lastSeen[key] = now;
    }

    /// <summary>Remembers a key; false when it was already remembered.</summary>
    public bool Add(TKey key, DateTime now) => _lastSeen.TryAdd(key, now);

    /// <summary>Forgets every key not seen for at least <see cref="Hold"/>.</summary>
    public void Prune(DateTime now)
    {
        List<TKey>? stale = null;
        foreach (var (key, seen) in _lastSeen)
        {
            if (now - seen >= Hold)
                (stale ??= new()).Add(key);
        }
        foreach (var key in stale ?? [])
            _lastSeen.Remove(key);
    }
}
