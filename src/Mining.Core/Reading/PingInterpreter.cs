using Mining.Core.Ores;

namespace Mining.Core.Reading;

public static class PingInterpreter
{
    /// <summary>
    /// Ship readings stay Ship whatever their number; Unclear readings (and Number readings without a number) are Unclear, and
    /// so is a number above <see cref="OreCatalog.MaxSignature"/> (a misread). Then, in this order:
    /// ore candidates (one is Match, several are Complex); else ground kinds (Salvage when every kind that fits is salvage, else
    /// Ground, with the kinds listed); else NoMatch. A number that fits an ore is never read as ground.
    /// </summary>
    public static PingResult Interpret(PingReading reading, OreCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentNullException.ThrowIfNull(catalog);

        if (reading.Kind == PingReadKind.Ship)
            return Result(PingState.Ship, reading, []);

        if (reading.Kind != PingReadKind.Number || reading.Number is not int number || number > catalog.MaxSignature)
            return Result(PingState.Unclear, reading, []);

        var candidates = SignatureMatcher.Match(catalog, number);
        if (candidates.Count > 0)
            return Result(candidates.Count == 1 ? PingState.Match : PingState.Complex, reading, candidates);

        var ground = GroundMatcher.Match(catalog, number);
        if (ground.Count > 0)
            return Result(ground.All(g => g.Kind.IsSalvage) ? PingState.Salvage : PingState.Ground, reading, [], ground);

        return Result(PingState.NoMatch, reading, []);
    }

    private static PingResult Result(PingState state, PingReading reading, IReadOnlyList<SignatureCandidate> candidates, IReadOnlyList<GroundCandidate>? ground = null) =>
        new(state, reading.Bounds, reading.Number, candidates, reading.Raw, ground)
        {
            ReadConfidence = reading.Confidence,
            LineAlone = reading.Reason == PingReasons.LineModelAlone,
            BothAgreed = reading.Reason == PingReasons.BothReaders,
        };
}
