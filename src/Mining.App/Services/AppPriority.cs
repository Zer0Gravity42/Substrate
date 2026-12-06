using Mining.Core.Pipeline;

namespace Mining.App.Services;

/// <summary>
/// The app's CPU priorities, set once at start-up (final review I4). The overlay runs beside Star Citizen, and its reads
/// use several threads in short bursts (universal reader Task 6a). The process stays at Normal priority: a below-normal
/// process starves the UI thread and the keyboard listener's own thread (<see cref="KeyboardListener"/>) under game load,
/// so hotkeys would answer late. Only the reader work runs below normal (<see cref="ReaderThreads"/>: the read loop's
/// tick, the ping reader's matching threads and finder worker, the panel reader's line threads, the text recognition
/// worker), so the game's threads still win any contest for a core with it. It is a plain, reversible setting, not a
/// safety rule: it changes when a read finishes, never what it reads. This is the only place the app sets it.
/// </summary>
public static class AppPriority
{
    /// <summary>The priority of the reader work.</summary>
    public const ThreadPriority ReaderPriority = ThreadPriority.BelowNormal;

    /// <summary>Lowers the reader work to <see cref="ReaderPriority"/>. The process and the calling (UI) thread are not changed.</summary>
    public static void Apply() => ReaderThreads.Priority = ReaderPriority;
}
