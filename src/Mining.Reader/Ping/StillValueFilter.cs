using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Ping;

/// <summary>
/// The still-value rule, as the reference scan has it. A marker is anchored to a rock in 3D and the ship is never perfectly
/// still: even parked it sways, and the HUD with it, so a marker never stops moving by a pixel or two. A number read at the
/// same pixels (within <see cref="DriftPixels"/>) for <see cref="StillAfterSeconds"/> is therefore part of the cockpit,
/// such as the ship's own status pills, which pass every other test a marker passes and can read a real signature. That
/// spot is ignored for <see cref="IgnoreForSeconds"/>, then looked at again. Looks that miss the number do not start the
/// count again; another number there, or the same one moved, does. The reference counts scans (40, then 150, about 15 s
/// and 1 min at its pace); this counts the same times, since the read rate differs. Not thread-safe.
/// </summary>
public sealed class StillValueFilter(IPingReader inner, Func<DateTime>? now = null) : IPingReader
{
    /// <summary>How long a number may stand still before it is taken for part of the cockpit.</summary>
    public const int StillAfterSeconds = 15;

    /// <summary>How long a spot taken for part of the cockpit is ignored.</summary>
    public const int IgnoreForSeconds = 60;

    /// <summary>What still counts as the same pixels.</summary>
    public const int DriftPixels = 3;

    private const int TrackedMost = 16;

    private readonly Func<DateTime> _now = now ?? (() => DateTime.UtcNow);
    private readonly List<(int Value, PixelRect At, DateTime Since)> _still = [];
    private readonly List<(PixelRect At, DateTime Until)> _ignored = [];

    public IReadOnlyList<PingReading> Read(Frame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var reads = inner.Read(f);
        var t = _now();
        _ignored.RemoveAll(i => t >= i.Until);
        var kept = new List<PingReading>(reads.Count);
        foreach (var r in reads)
        {
            if (_ignored.Any(i => Overlaps(i.At, r.Bounds))) continue;
            if (r.Kind == PingReadKind.Number && r.Number is int n && !Still(n, r.Bounds, t)) continue;
            kept.Add(r);
        }
        return kept;
    }

    /// <summary>Tracks a number read at <paramref name="at"/>; false once it has stood still too long (its spot is then ignored).</summary>
    private bool Still(int value, PixelRect at, DateTime t)
    {
        var k = _still.FindIndex(s => ReadConfirmer.Near(s.At, at));
        if (k >= 0 && _still[k].Value == value && Math.Abs(_still[k].At.X - at.X) <= DriftPixels && Math.Abs(_still[k].At.Y - at.Y) <= DriftPixels)
        {
            if ((t - _still[k].Since).TotalSeconds < StillAfterSeconds) return true;
            _ignored.Add((_still[k].At, t.AddSeconds(IgnoreForSeconds)));
            _still.RemoveAt(k);
            return false;
        }
        if (k >= 0) _still.RemoveAt(k);
        _still.Add((value, at, t));
        if (_still.Count > TrackedMost) _still.RemoveAt(0);
        return true;
    }

    private static bool Overlaps(PixelRect a, PixelRect b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
}
