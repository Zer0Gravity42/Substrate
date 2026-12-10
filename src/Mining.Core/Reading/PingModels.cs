using Mining.Core.Ores;

namespace Mining.Core.Reading;

public enum PingReadKind { Number, Ship, Unclear }

/// <summary>Reasons a ping reading carries (<see cref="PingReading.Reason"/>).</summary>
public static class PingReasons
{
    /// <summary>On a number read by the line model alone (no template or text-recognition agreement): it needs three reads to show.</summary>
    public const string LineModelAlone = "line model alone";

    /// <summary>On a number the line model read the same as the reader that read it first: one read is enough to show it.</summary>
    public const string BothReaders = "both readers agree";
}

/// <summary>
/// One game tag found on screen. Ship = a heat tag and an electromagnetic tag side by side (Bounds covers the pair).
/// "Nothing on screen" is the absence of any reading.
/// </summary>
/// <param name="UnknownIcon">The tag's icon matched no icon template (for the unknown-tag capture, Backup B). Does not change how the reading is interpreted.</param>
/// <param name="Reason">Why an Unclear reading is unclear, when the reader knows (e.g. "possible untrained digit"); null otherwise. Does not change how the reading is interpreted.</param>
/// <param name="TextBounds">The tag's text (its digits, without the icon), when the reader knows it: where a second reader looks. Null for a Ship.</param>
public sealed record PingReading(PingReadKind Kind, PixelRect Bounds, int? Number = null, string? Raw = null, double Confidence = 1.0,
    bool UnknownIcon = false, string? Reason = null, PixelRect? TextBounds = null);

/// <summary>
/// Match: exactly one ore x count; Complex: several ores; Salvage: the number only fits salvage (wrecks and debris, 2,000 a
/// unit), never ore; Ground: it fits a ROC or hand deposit, possibly salvage too (the number alone cannot say which), never ore.
/// A number that fits an ore is always read as ore first. Ground is last in the list so the older values keep their numbers.
/// </summary>
public enum PingState { Ship, Unclear, NoMatch, Match, Complex, Salvage, Ground }

/// <param name="GroundKinds">The ground kinds a Salvage or Ground number fits (null or empty otherwise); read them through <see cref="Ground"/>.</param>
public sealed record PingResult(PingState State, PixelRect Bounds, int? Number, IReadOnlyList<SignatureCandidate> Candidates, string? Raw,
    IReadOnlyList<GroundCandidate>? GroundKinds = null)
{
    /// <summary>How sure the reader was of the tag's weakest glyph (0 to 1; 0 when not known).</summary>
    public double ReadConfidence { get; init; }

    /// <summary>The number was read by the line model alone (no template or text-recognition agreement): it needs three reads to show.</summary>
    public bool LineAlone { get; init; }

    /// <summary>Two readers read this number off the same row (<see cref="PingReasons.BothReaders"/>): one read shows it.</summary>
    public bool BothAgreed { get; init; }

    /// <summary>Every ground kind the number fits, in catalog order; empty when it fits none.</summary>
    public IReadOnlyList<GroundCandidate> Ground => GroundKinds ?? [];
}
