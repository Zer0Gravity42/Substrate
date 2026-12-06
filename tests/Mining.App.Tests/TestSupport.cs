using Mining.Core.Health;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Tests;

/// <summary>A fresh folder under the temp directory, deleted on dispose.</summary>
internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MiningAppTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

internal static class Make
{
    public static HealthSnapshot Health(HealthLevel level = HealthLevel.Green, int pings = 0, int unclear = 0, int panels = 0, int valid = 0, string? warning = null) =>
        new(pings, unclear, panels, valid, 12, level, Warning: warning);

    public static OverlayState State(EngineStatus status, string? detail = null, IReadOnlyList<PingView>? pings = null, PanelView? panel = null,
        HealthSnapshot? health = null, bool logFaulted = false) =>
        new(status, detail, pings ?? [], panel, health ?? Health(), [], logFaulted);

    /// <summary>A solid-colour frame with a lighter square at (x, y, size).</summary>
    public static Frame Frame(int width = 64, int height = 48)
    {
        var bgra = new byte[width * height * 4];
        for (var i = 0; i < bgra.Length; i += 4)
        {
            bgra[i] = 40;
            bgra[i + 1] = 30;
            bgra[i + 2] = 20;
            bgra[i + 3] = 255;
        }
        return new Frame(width, height, bgra);
    }

    public static PingReading Reading(PingReadKind kind, bool unknownIcon = false, int? number = null, string? raw = null, PixelRect? bounds = null) =>
        new(kind, bounds ?? new PixelRect(10, 10, 20, 8), number, raw ?? number?.ToString(), 0.9, unknownIcon);
}
