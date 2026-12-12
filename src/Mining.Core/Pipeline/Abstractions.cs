using Mining.Core.Reading;

namespace Mining.Core.Pipeline;

/// <summary>One captured image of the game, 32-bit BGRA, top-down rows.</summary>
public sealed record Frame(int Width, int Height, byte[] Bgra);

public interface IFrameSource
{
    /// <summary>Null when nothing is capturable right now.</summary>
    Frame? Capture();
}

public interface IPingReader
{
    IReadOnlyList<PingReading> Read(Frame f);
}

public interface IPanelReader
{
    /// <summary>Null when no scan panel is on screen.</summary>
    PanelReading? Read(Frame f);
}

/// <summary>
/// A panel reader with its own rest between searches (it glances at the last panel's place meanwhile). The pipeline says
/// when it may rest (<see cref="RockLookSchedule.MayRest"/>); a look it rested is not a look, so not a miss.
/// </summary>
public interface IPacedPanelReader : IPanelReader
{
    /// <summary>Whether the next look may rest instead of searching. True until the pipeline says otherwise.</summary>
    bool MayRest { get; set; }

    /// <summary>The last <see cref="IPanelReader.Read"/> rested: it made no look.</summary>
    bool LastLookRested { get; }
}

public interface IForegroundProbe
{
    bool GameIsForeground { get; }

    /// <summary>Whether the game's process exists at all (asked only when it is not in front); true if unknown.</summary>
    bool GameIsRunning => true;
}
