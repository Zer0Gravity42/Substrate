using System.Diagnostics;
using static Mining.Reader.Capture.NativeMethods;

namespace Mining.Reader.Capture;

/// <summary>Finds the game's processes and its main top-level window.</summary>
internal static class GameProcess
{
    /// <summary>How long a process-id lookup is reused, so the probe and the capture do not both list processes every tick.</summary>
    public static readonly TimeSpan IdCacheLifetime = TimeSpan.FromSeconds(1);

    private static readonly Lock CacheGate = new();
    private static readonly Dictionary<string, (long At, IReadOnlySet<uint> Ids)> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Ids of all running processes with this name (no ".exe"); empty on any failure. A result is
    /// reused for <see cref="IdCacheLifetime"/>, so a game that starts or exits is seen up to 1 s late.
    /// </summary>
    public static IReadOnlySet<uint> Ids(string processName)
    {
        var now = Environment.TickCount64;
        lock (CacheGate)
        {
            if (Cache.TryGetValue(processName, out var hit) && now - hit.At < (long)IdCacheLifetime.TotalMilliseconds)
                return hit.Ids;
        }

        var ids = Lookup(processName);
        lock (CacheGate)
            Cache[processName] = (now, ids);
        return ids;
    }

    private static HashSet<uint> Lookup(string processName)
    {
        var ids = new HashSet<uint>();
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(processName);
        }
        catch (Exception)
        {
            return ids;
        }

        foreach (var p in processes)
        {
            try
            {
                ids.Add((uint)p.Id);
            }
            catch (Exception)
            {
                // Exited between the listing and the read.
            }
            finally
            {
                p.Dispose();
            }
        }
        return ids;
    }

    /// <summary>
    /// The process's visible, unowned top-level window with the largest client area (a non-minimised
    /// one is preferred), or 0 when it has none. Call from a per-monitor DPI aware thread so the
    /// client sizes compared are physical.
    /// </summary>
    public static nint MainWindow(IReadOnlySet<uint> ids)
    {
        if (ids.Count == 0) return 0;

        nint best = 0;
        long bestArea = -1;
        var bestIconic = true;
        EnumWindowsProc callback = (hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (!ids.Contains(pid) || !IsWindowVisible(hwnd) || GetWindow(hwnd, GW_OWNER) != 0)
                return true;

            var iconic = IsIconic(hwnd);
            long area = GetClientRect(hwnd, out var r) ? (long)(r.Right - r.Left) * (r.Bottom - r.Top) : 0;
            // A restored window beats a minimised one; then the bigger client area wins.
            if ((bestIconic && !iconic) || (iconic == bestIconic && area > bestArea))
            {
                best = hwnd;
                bestArea = area;
                bestIconic = iconic;
            }
            return true;
        };
        EnumWindows(callback, 0);
        GC.KeepAlive(callback);
        return best;
    }
}

/// <summary>
/// Makes the current thread per-monitor DPI aware (v2) for its lifetime, so window rectangles and
/// screen DCs are in physical pixels whatever the Windows scaling, then restores the previous mode.
/// </summary>
internal readonly struct PerMonitorDpiScope : IDisposable
{
    private readonly nint _previous;

    private PerMonitorDpiScope(nint previous) => _previous = previous;

    public static PerMonitorDpiScope Enter()
    {
        try
        {
            return new PerMonitorDpiScope(SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2));
        }
        catch (Exception)
        {
            // Older Windows without the API: the process manifest is all we have.
            return default;
        }
    }

    public void Dispose()
    {
        if (_previous == 0) return;
        try
        {
            SetThreadDpiAwarenessContext(_previous);
        }
        catch (Exception)
        {
        }
    }
}
