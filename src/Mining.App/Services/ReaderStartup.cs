using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Services;

/// <summary>
/// Loads the readers (<see cref="ReaderSetup.Load"/>: templates, the font digit set, about 0.5 s, and Windows text
/// recognition) on a pool thread, so the app window never waits for them. <see cref="PingReader"/> and
/// <see cref="PanelReader"/> stand in for the loaded readers at once: a read waits for the load (on the read thread,
/// never the UI thread), then reads with them. A load that fails reads nothing (no ping, no panel) and
/// <see cref="Loaded"/> carries the error for the app window. Dispose after the read loop has stopped; readers still
/// loading are disposed as soon as they are loaded.
/// </summary>
public sealed class ReaderStartup : IDisposable
{
    /// <summary>The reader status shown while the readers load.</summary>
    public const string StartingText = "Ping reader: starting (loading the templates, the fonts and Windows text recognition)…";

    private readonly object _gate = new();
    private bool _disposed;
    private bool _setupDisposed;

    public ReaderStartup(Func<ReaderSetup> load)
    {
        ArgumentNullException.ThrowIfNull(load);
        Loaded = Task.Run(load);
        PingReader = new DeferredPing(this);
        PanelReader = new DeferredPanel(this);
        Loaded.ContinueWith(t =>
        {
            lock (_gate)
                if (_disposed) DisposeSetup(t.Result); // shut down while still loading
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    }

    /// <summary>Completes with the readers (or the load's error).</summary>
    public Task<ReaderSetup> Loaded { get; }

    /// <summary>The readers once loaded, or null while loading or after a failed load.</summary>
    public ReaderSetup? Setup => Loaded.IsCompletedSuccessfully ? Loaded.Result : null;

    /// <summary>Text recognition's warning right now, or null (also while loading).</summary>
    public string? OcrWarning => Setup?.OcrWarning;

    public IPingReader PingReader { get; }

    public IPanelReader PanelReader { get; }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (Loaded.IsCompletedSuccessfully) DisposeSetup(Loaded.Result); // else the continuation does it once loaded
        }
    }

    /// <summary>Disposes the loaded readers once (caller holds the gate).</summary>
    private void DisposeSetup(ReaderSetup setup)
    {
        if (_setupDisposed) return;
        _setupDisposed = true;
        setup.Dispose();
    }

    /// <summary>The loaded readers, waiting for them; null when the load failed.</summary>
    private ReaderSetup? Wait()
    {
        try
        {
            return Loaded.GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            return null; // reported through Loaded
        }
    }

    private sealed class DeferredPing(ReaderStartup owner) : IPingReader
    {
        public IReadOnlyList<PingReading> Read(Frame f) => owner.Wait()?.PingReader.Read(f) ?? [];
    }

    private sealed class DeferredPanel(ReaderStartup owner) : IPanelReader
    {
        public PanelReading? Read(Frame f) => owner.Wait()?.PanelReader.Read(f);
    }
}
