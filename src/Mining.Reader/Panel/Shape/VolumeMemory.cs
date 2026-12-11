namespace Mining.Reader.Panel.Shape;

/// <summary>
/// The volume of the rock last read, for the looks that cannot read it. The game draws the targeted ore's name and
/// distance marker over the panel's volume line, and the marker drifts: on one look the volume is covered, on the next it
/// reads. The mass, resistance and instability of one rock never change, so a look that reads those three exactly as before
/// takes the volume read earlier (within <see cref="Window"/>). One slot: a new read replaces the last. Not thread-safe.
/// </summary>
public sealed class VolumeMemory
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(30);

    private (double Mass, double Resistance, double Instability, double Scu, TimeSpan At)? _last;

    public void Remember(double? mass, double? resistance, double? instability, double? scu, TimeSpan now)
    {
        if (mass is { } m && resistance is { } r && instability is { } i && scu is { } s)
            _last = (m, r, i, s, now);
    }

    public double? Recall(double? mass, double? resistance, double? instability, TimeSpan now) =>
        _last is { } l && mass == l.Mass && resistance == l.Resistance && instability == l.Instability && now - l.At <= Window
            ? l.Scu
            : null;
}