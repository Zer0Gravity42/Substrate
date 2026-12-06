using Mining.Core.Pipeline;
using static Mining.Reader.Capture.NativeMethods;

namespace Mining.Reader.Capture;

/// <summary>True when the foreground window belongs to a process with the given name. Never throws.</summary>
public sealed class Win32ForegroundProbe : IForegroundProbe
{
    public Win32ForegroundProbe(string processName = "StarCitizen")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(processName);
        ProcessName = processName;
    }

    public string ProcessName { get; }

    /// <summary>A process with <see cref="ProcessName"/> exists (looked up at most once a second).</summary>
    public bool GameIsRunning
    {
        get
        {
            try
            {
                return GameProcess.Ids(ProcessName).Count > 0;
            }
            catch (Exception)
            {
                return true; // unknown: say "not focused" rather than claim it is not running
            }
        }
    }

    public bool GameIsForeground
    {
        get
        {
            try
            {
                var hwnd = GetForegroundWindow();
                if (hwnd == 0) return false;
                GetWindowThreadProcessId(hwnd, out var pid);
                return pid != 0 && GameProcess.Ids(ProcessName).Contains(pid);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
