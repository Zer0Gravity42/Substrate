namespace Mining.Reader.Ping;

/// <summary>
/// Remembers which HUD-scale ladder step (1.0, x0.9, x1.1, x0.7) last read tags, so the next frame starts
/// there. Forgotten when the frame height changes (another display or resolution). Not thread-safe:
/// one tracker per reader, and a reader reads one frame at a time.
/// <para>
/// A step's digit heights are <see cref="PingTagFinder.MinDigitHeight"/> to <see cref="PingTagFinder.MaxDigitHeight"/>
/// divided by it: 9-16 px at 1.0, 10-17.8 at x0.9, 8.2-14.5 at x1.1 and 12.9-22.9 at x0.7. x0.7 is for the Argo HUD on
/// the user's FOV-85 frames (2026-12-03), whose tag digits are 17-19 px high at 4K (1.5x the reference 12), above every
/// other step; it comes last, so a frame the first three steps read never reaches it.
/// </para>
/// </summary>
public sealed class ScaleTracker
{
    public static readonly IReadOnlyList<double> Steps = [1.0, 0.9, 1.1, 0.7];

    private int _height = -1;

    public double Factor { get; private set; } = 1.0;

    /// <summary>Call once per frame before <see cref="Ladder"/>; resets to 1.0 when the height differs from the last frame's.</summary>
    public void Observe(int frameHeight)
    {
        if (frameHeight != _height) Factor = 1.0;
        _height = frameHeight;
    }

    public void Remember(double factor) => Factor = factor;

    /// <summary>The order to try: the remembered factor first, then the other steps.</summary>
    public IReadOnlyList<double> Ladder() => [Factor, .. Steps.Where(s => s != Factor)];
}
