namespace Mining.Core.Config;

/// <summary>User adjustment of one overlay element on one monitor: scale and pixel offsets.</summary>
public sealed record ElementLayout(double Scale = 1.0, int OffsetX = 0, int OffsetY = 0)
{
    public const double MinScale = 0.75;
    // Raised from 2.0 and 200 (user, 2026-12-04: could not move an item further right, or make it bigger, on a 3840 px screen).
    public const double MaxScale = 3.0;
    public const int MaxOffset = 1200;

    /// <summary>Scale pulled into 0.75..3.0 (NaN becomes 1.0), offsets (reference pixels) into -1200..1200.</summary>
    public ElementLayout Clamped() => new(
        double.IsNaN(Scale) ? 1.0 : Math.Clamp(Scale, MinScale, MaxScale),
        Math.Clamp(OffsetX, -MaxOffset, MaxOffset),
        Math.Clamp(OffsetY, -MaxOffset, MaxOffset));
}

/// <summary>Element names used in layout keys.</summary>
public static class OverlayElements
{
    public const string FarTag = "farTag", CloseNotes = "closeNotes", TopLine = "topLine", BadgePill = "badgePill", BreakPill = "breakPill";
}
