using System.Globalization;
using Mining.Core.Logging;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Core.Training;

/// <summary>What an automatic training capture is of: a rock's close-up scan panel, or scan pings.</summary>
public enum AutoCaptureKind { Closeup, Pings }

/// <summary>A decision to save the frame of a tick: what it shows, why it was hard, and the key it was deduplicated by.</summary>
public sealed record AutoCaptureDecision(AutoCaptureKind Kind, string Why, string Key);

/// <summary>
/// When to save a training frame without a key press: only when the reader had trouble with it (a look the steadier
/// corrected, one the rock checks held back, labels with no figures, see <see cref="ReadDoubt"/>; or a ping it could not
/// read). Frames read cleanly are never saved: they teach the reader nothing. At most one save per
/// <see cref="MinInterval"/>, each rock once per kind of trouble, and no more than <see cref="MaxPerSession"/> saves (4K
/// frames are about 10 MB each). A panel with no rock to key it by, or unclear pings, are keyed by where they stand, a slot
/// that frees again after <see cref="UnreadRepeat"/>. Not thread-safe: the read thread owns it.
/// </summary>
public sealed class AutoCaptureGate
{
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan UnreadRepeat = TimeSpan.FromMinutes(2);
    public const int MaxPerSession = 60;

    /// <summary>Why a ping frame was saved.</summary>
    public const string UnclearPing = "unclear ping";

    private readonly HashSet<string> _seen = [];
    private DateTimeOffset? _last;

    /// <summary>Saves decided this session.</summary>
    public int Saved { get; private set; }

    public bool Full => Saved >= MaxPerSession;

    /// <summary>Whether to save this tick's frame, and why; null for no.</summary>
    public AutoCaptureDecision? Decide(DateTimeOffset now, OverlayState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Status != EngineStatus.Active || Full) return null;
        if (_last is { } last && now - last < MinInterval && now >= last) return null;
        var decision = KeyOf(state, now);
        if (decision is null || !_seen.Add(decision.Key)) return null;
        _last = now;
        Saved++;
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
        var unclear = (state.Pings ?? []).Where(p => p.Result.State == PingState.Unclear).ToList();
        if (unclear.Count == 0) return null;
        var where = unclear.Select(p => string.Create(inv, $"{p.Result.Bounds.X / 64},{p.Result.Bounds.Y / 64}")).Order(StringComparer.Ordinal);
        return new AutoCaptureDecision(AutoCaptureKind.Pings, UnclearPing, string.Create(inv, $"pings|{string.Join(";", where)}|{slot}"));
    }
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
