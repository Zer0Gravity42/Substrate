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

public interface IForegroundProbe
{
    bool GameIsForeground { get; }

    /// <summary>Whether the game's process exists at all (asked only when it is not in front); true if unknown.</summary>
    bool GameIsRunning => true;
}
