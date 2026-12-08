using System.Globalization;
using Mining.Core.Logging;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Core.Training;

/// <summary>What an automatic training capture is of: a rock's close-up scan panel, or scan pings.</summary>
public enum AutoCaptureKind { Closeup, Pings }

/// <summary>A decision to save the frame of a tick: what it shows, why it was hard, and the key it was deduplicated by.</summary>
public sealed record AutoCaptureDecision(AutoCaptureKind Kind, string Why, string Key, bool Routine = false);

/// <summary>
/// When to save a training frame without a key press. Hard frames come first: a look the steadier corrected, one the rock
/// checks held back, labels with no figures (see <see cref="ReadDoubt"/>), or a ping it could not read. While the app is
/// early, frames read cleanly are saved too (the "routine" ones: a close-up panel, or pings on screen), so what the reader
/// gets right is tracked as well as what it gets wrong. Each kind has its own spacing (<see cref="MinInterval"/>) and its own
/// session budget (<see cref="MaxPerSession"/> hard, <see cref="MaxRoutinePerSession"/> routine; 4K frames are about
/// 10 MB each). Each rock is saved once per kind of trouble, and a routine panel or ping layout again only after
/// <see cref="UnreadRepeat"/>. A panel with no rock to key it by, or pings, are keyed by where they stand. Not
/// thread-safe: the read thread owns it.
/// </summary>
public sealed class AutoCaptureGate
{
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan UnreadRepeat = TimeSpan.FromMinutes(2);
    public const int MaxPerSession = 60;

    /// <summary>Routine (cleanly read) saves a session may make, on top of <see cref="MaxPerSession"/> hard ones.</summary>
    public const int MaxRoutinePerSession = 90;

    /// <summary>Why a ping frame was saved.</summary>
    public const string UnclearPing = "unclear ping";

    /// <summary>Why a cleanly read close-up panel was saved.</summary>
    public const string CloseUp = "close-up";

    /// <summary>Why a frame with pings on screen was saved when none was unclear.</summary>
    public const string PingsSeen = "pings";

    private readonly HashSet<string> _seen = [];
    private DateTimeOffset? _lastHard;
    private DateTimeOffset? _lastRoutine;
    private int _hard;
    private int _routine;

    /// <summary>Saves decided this session.</summary>
    public int Saved => _hard + _routine;

    public bool Full => _hard >= MaxPerSession && _routine >= MaxRoutinePerSession;

    /// <summary>Whether to save this tick's frame, and why; null for no.</summary>
    public AutoCaptureDecision? Decide(DateTimeOffset now, OverlayState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Status != EngineStatus.Active || Full) return null;
        var decision = KeyOf(state, now);
        if (decision is null) return null;
        if (decision.Routine ? _routine >= MaxRoutinePerSession : _hard >= MaxPerSession) return null;
        var last = decision.Routine ? _lastRoutine : _lastHard;
        if (last is { } l && now - l < MinInterval && now >= l) return null;
        if (!_seen.Add(decision.Key)) return null;
        if (decision.Routine) { _lastRoutine = now; _routine++; }
        else { _lastHard = now; _hard++; }
        return decision;
    }

    /// <summary>The trouble a tick shows, keyed for the dedupe; null when the reader had none.</summary>
    public static AutoCaptureDecision? KeyOf(OverlayState state, DateTimeOffset now)
    {
        var inv = CultureInfo.InvariantCulture;
        var slot = now.ToUnixTimeSeconds() / (long)UnreadRepeat.TotalSeconds;
        if (state.Doubt is { } doubt)
        {
            var rock = state.Panel?.Reading is { } shown ? PanelKeys.Rock(shown) : null;
            var b = doubt.Look.Bounds;
            var key = rock is not null ? $"panel|{doubt.Reason}|{rock}" : string.Create(inv, $"panel|{doubt.Reason}|{b.X / 32},{b.Y / 32}|{slot}");
            return new AutoCaptureDecision(AutoCaptureKind.Closeup, doubt.Reason, key);
        }
        var pings = state.Pings ?? [];
        var unclear = pings.Where(p => p.Result.State == PingState.Unclear).ToList();
        if (unclear.Count > 0)
            return new AutoCaptureDecision(AutoCaptureKind.Pings, UnclearPing, string.Create(inv, $"pings|{string.Join(";", Where(unclear))}|{slot}"));
        // Nothing went wrong: a cleanly read close-up panel, or pings on screen, are saved too (routine).
        if (state.Panel?.Reading is { } panel)
        {
            var b = panel.Bounds;
            var key = PanelKeys.Rock(panel) is { } rock ? $"panel|{CloseUp}|{rock}|{slot}" : string.Create(inv, $"panel|{CloseUp}|{b.X / 32},{b.Y / 32}|{slot}");
            return new AutoCaptureDecision(AutoCaptureKind.Closeup, CloseUp, key, Routine: true);
        }
        if (pings.Count == 0) return null;
        return new AutoCaptureDecision(AutoCaptureKind.Pings, PingsSeen, string.Create(inv, $"pings|{PingsSeen}|{string.Join(";", Where(pings))}|{slot}"), Routine: true);
    }

    private static IEnumerable<string> Where(IEnumerable<PingView> pings) =>
        pings.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Result.Bounds.X / 64},{p.Result.Bounds.Y / 64}")).Order(StringComparer.Ordinal);
}

/// <summary>Which ship's HUD a frame shows, and how that was decided.</summary>
public sealed record ShipGuess(string Manufacturer, string Source);

/// <summary>
/// The manufacturer for an automatic capture's name: the seat whose labels the reader found (A is the Gatac Hyun, every
/// other seat an Argo); else the player's ship in Game.log; else the Loadout page's ship; else the Training captures setting.
/// </summary>
public static class ShipForCapture
{
    public static ShipGuess Decide(char seat, string? logShipClass, string? loadoutShip, string? settingsChoice)
    {
        if (seat != '\0') return new ShipGuess(seat == 'A' ? "gatac" : "argo", "seat");
        if (OfLogClass(logShipClass) is { } fromLog) return new ShipGuess(fromLog, "game log");
        if (TrainingCapture.ManufacturerOfShip(loadoutShip) is { } fromLoadout) return new ShipGuess(fromLoadout, "loadout");
        return new ShipGuess(TrainingCapture.ManufacturerFor(null, settingsChoice), "setting");
    }

    /// <summary>The HUD manufacturer of a Game.log ship class (GATC_Hyun: gatac, ARGO_MOLE: argo), or null.</summary>
    public static string? OfLogClass(string? cls)
    {
        if (GameLogShip.IsHyun(cls)) return "gatac";
        var code = cls?.Split('_', 2)[0].ToUpperInvariant();
        return code switch { "ARGO" => "argo", "MISC" => "misc", "DRAK" => "drake", "GATC" => "gatac", _ => null };
    }
}
