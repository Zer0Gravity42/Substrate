namespace Mining.Core.Pipeline;

/// <summary>
/// The CPU priority of the screen readers' own work (final review I4). The app keeps its process at Normal priority, so
/// the UI thread and the keyboard listener's thread are never starved (hotkeys stay prompt); only the reader work is lowered, so the game's threads win any contest for a core with it. The threads
/// lowered: the read loop's tick, the ping reader's matching threads and finder worker, the panel reader's line threads
/// and the text recognition worker. Pool threads are lowered only for the reader's own work and put back afterwards
/// (<see cref="Lowered"/>). It is set once at start-up (<see cref="Priority"/>, Normal until then, so tests and ReaderEval
/// run as before) and changes when a read finishes, never what it reads.
/// </summary>
public static class ReaderThreads
{
    private static volatile int _priority = (int)ThreadPriority.Normal;

    /// <summary>The priority reader work runs at. Normal (no change) until the app sets it.</summary>
    public static ThreadPriority Priority
    {
        get => (ThreadPriority)_priority;
        set => _priority = (int)value;
    }

    /// <summary>
    /// Runs the current thread at <see cref="Priority"/> until disposed, then puts its own priority back (pool threads
    /// are shared with other work). Changes nothing while <see cref="Priority"/> is Normal or the thread is already at it
    /// or lower.
    /// </summary>
    public static Scope Lowered()
    {
        var wanted = Priority;
        var thread = Thread.CurrentThread;
        var before = thread.Priority;
        if (wanted == ThreadPriority.Normal || wanted >= before) return default; // only ever lowers
        try
        {
            thread.Priority = wanted;
            return new Scope(thread, before);
        }
        catch (Exception ex) when (ex is ThreadStateException or System.Security.SecurityException)
        {
            return default;
        }
    }

    /// <summary>Puts a thread's priority back when disposed (see <see cref="Lowered"/>).</summary>
    public readonly struct Scope : IDisposable
    {
        private readonly Thread? _thread;
        private readonly ThreadPriority _before;

        internal Scope(Thread thread, ThreadPriority before)
        {
            _thread = thread;
            _before = before;
        }

        public void Dispose()
        {
            if (_thread is null) return;
            try
            {
                _thread.Priority = _before;
            }
            catch (ThreadStateException)
            {
                // The thread has ended: nothing to put back.
            }
        }
    }
}
