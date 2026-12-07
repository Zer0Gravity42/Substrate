using System.Runtime.InteropServices;

namespace Mining.App.Services;

/// <summary>The number of monitors and the Windows display scale, for the stats summary. Never throws.</summary>
public static class DisplayInfo
{
    private const int SmCMonitors = 80;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    /// <summary>Monitors on the desktop, or -1 when Windows will not say.</summary>
    public static int Monitors()
    {
        try
        {
            var n = GetSystemMetrics(SmCMonitors);
            return n > 0 ? n : -1;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return -1;
        }
    }

    /// <summary>The display scale as a factor (1.5 for 150 %), or 1 when Windows will not say.</summary>
    public static double Scale()
    {
        try
        {
            var dpi = GetDpiForSystem();
            return dpi > 0 ? dpi / 96.0 : 1;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return 1;
        }
    }
}
