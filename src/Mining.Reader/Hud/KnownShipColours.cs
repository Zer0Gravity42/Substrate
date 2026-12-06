namespace Mining.Reader.Hud;

/// <summary>
/// HUD colours known without sampling, as <see cref="HudColourSampler"/> reports them (the HUD's own
/// colour, un-blended from the game's tag box; the overlay draws it at 50 %).
/// </summary>
public static class KnownShipColours
{
    /// <summary>
    /// The Argo MOLE orange (v1's first ship, user decision 2026-12-03): the per-channel median of the
    /// sampler (un-blending at <see cref="HudColourSampler.GameAlpha"/>) on the four Argo tag fixtures
    /// (capture-20261203-035907, -035913, -035919, -035927): #D58037.
    /// </summary>
    public static Rgb Default { get; } = new(213, 128, 55);

    /// <summary>The Gatac Hyun indigo, 5C5CDC (the Task 16 placeholder).</summary>
    public static Rgb GatacHyun { get; } = new(0x5C, 0x5C, 0xDC);

    /// <summary>The colour for a ship label (case-insensitive: "Hyun" = indigo, "MOLE" or "Argo" = the Argo orange); null when unknown.</summary>
    public static Rgb? ByShipLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return null;
        if (label.Contains("hyun", StringComparison.OrdinalIgnoreCase)) return GatacHyun;
        if (label.Contains("mole", StringComparison.OrdinalIgnoreCase) || label.Contains("argo", StringComparison.OrdinalIgnoreCase)) return Default;
        return null;
    }
}
