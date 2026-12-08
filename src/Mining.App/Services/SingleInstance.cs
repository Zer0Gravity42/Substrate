using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Mining.App.Services;

/// <summary>
/// One live copy of the app per Windows sign-in. Every copy reads the keyboard through raw input, so two copies both
/// answer each hotkey and both draw an overlay: two edit layouts on screen at once, or a "Reading" tag over a found one
/// (user reports, 2026-12-07). The claim is a named mutex that is never owned, so it goes away with the process, even
/// after a crash.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    /// <summary>The name live copies claim; replay copies claim nothing.</summary>
    public const string LiveName = @"Local\Substrate.Live";

    private readonly Mutex _mutex;

    private SingleInstance(Mutex mutex) => _mutex = mutex;

    /// <summary>The claim on <paramref name="name"/>, or null when another copy holds it.</summary>
    public static SingleInstance? TryClaim(string name)
    {
        var mutex = new Mutex(initiallyOwned: false, name, out var createdNew);
        if (createdNew)
            return new SingleInstance(mutex);
        mutex.Dispose();
        return null;
    }

    /// <summary>Brings the other copy's window forward; false when none was found.</summary>
    public static bool ShowOther()
    {
        using var self = Process.GetCurrentProcess();
        var shown = false;
        foreach (var other in Process.GetProcessesByName(self.ProcessName))
        {
            using (other)
            {
                if (shown || other.Id == self.Id || other.MainWindowHandle == 0)
                    continue;
                if (IsIconic(other.MainWindowHandle))
                    ShowWindow(other.MainWindowHandle, SwRestore);
                SetForegroundWindow(other.MainWindowHandle);
                shown = true;
            }
        }
        return shown;
    }

    public void Dispose() => _mutex.Dispose();

    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hwnd, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hwnd);
}
