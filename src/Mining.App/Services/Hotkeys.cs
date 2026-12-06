using System.Runtime.InteropServices;

namespace Mining.App.Services;

public enum HotkeyAction
{
    /// <summary>Default Alt+Shift+E: overlay edit mode (Task 17).</summary>
    EditMode = 1,

    /// <summary>Default Alt+Shift+W: "that was wrong", save the frame and what was read.</summary>
    ThatWasWrong = 2,

    /// <summary>Default Alt+Shift+M: mute or unmute sounds.</summary>
    Mute = 3,

    /// <summary>Default Alt+Shift+T: save the last frame read as a numbered training sample.</summary>
    TrainingCapture = 4,
}

/// <summary>A combination that RegisterHotKey refused.</summary>
public sealed record HotkeyFailure(HotkeyBinding Binding, string Reason)
{
    public override string ToString() => $"{Binding.Text} ({HotkeySettings.Label(Binding.Action)}) {Reason}";
}

/// <summary>
/// Global hotkeys registered with RegisterHotKey on the main window's handle. The window forwards
/// its messages to <see cref="HandleMessage"/>. A key another program holds is reported by
/// <see cref="Register"/>, never thrown. While Star Citizen has focus these are not delivered (it reads
/// the keyboard itself); <see cref="KeyboardListener"/> covers that case.
/// </summary>
public sealed class Hotkeys : IDisposable
{
    public const int WmHotkey = 0x0312;

    private const uint ModNoRepeat = 0x4000;

    public static IReadOnlyList<HotkeyBinding> Defaults { get; } = HotkeySettings.Bindings(new Mining.Core.Config.Settings());

    private readonly nint _hwnd;
    private readonly List<int> _registered = [];

    public Hotkeys(nint hwnd) => _hwnd = hwnd;

    /// <summary>Raised on the window's thread when a registered hotkey is pressed.</summary>
    public event Action<HotkeyAction>? Pressed;

    public IReadOnlyList<HotkeyFailure> RegisterDefaults() => Register(Defaults);

    /// <summary>
    /// Unregisters what was registered before, then registers every binding; returns one failure per
    /// combination that could not be registered.
    /// </summary>
    public IReadOnlyList<HotkeyFailure> Register(IReadOnlyList<HotkeyBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        UnregisterAll();
        var failures = new List<HotkeyFailure>();
        foreach (var b in bindings)
        {
            try
            {
                if (RegisterHotKey(_hwnd, (int)b.Action, (uint)b.Combo.Modifiers | ModNoRepeat, b.Combo.VirtualKey))
                    _registered.Add((int)b.Action);
                else
                    failures.Add(new(b, $"is not available (another program may use it; Windows error {Marshal.GetLastPInvokeError()})"));
            }
            catch (Exception ex)
            {
                failures.Add(new(b, $"could not be registered: {ex.Message}"));
            }
        }
        return failures;
    }

    /// <summary>
    /// Lines for the app window's warning area: every combination RegisterHotKey refused, with the way
    /// around it, and whether the keyboard listener is running; empty when all is well.
    /// </summary>
    /// <param name="listenerProblem">Why the keyboard listener (<see cref="KeyboardListener"/>) is not running, or null when it is.</param>
    /// <param name="listenerStopped">True when it started but stopped later (its loop failed), false when it never started.</param>
    public static IReadOnlyList<string> WarningLines(IReadOnlyList<HotkeyFailure> failures, string? listenerProblem, bool listenerStopped = false)
    {
        ArgumentNullException.ThrowIfNull(failures);
        var lines = new List<string>();
        var listener = listenerProblem is null;
        if (!listener)
            lines.Add($"Keyboard listener {(listenerStopped ? "stopped" : "not running")} ({listenerProblem}): hotkeys do not work while the game has focus");
        foreach (var f in failures)
        {
            lines.Add(listener
                ? $"Hotkey {f}. The keyboard listener still catches it, but the other program reacts too: choose another combination under Hotkeys"
                : $"Hotkey {f}");
        }
        if (!listener)
        {
            if (failures.FirstOrDefault(f => f.Binding.Action == HotkeyAction.Mute) is { } mute)
                lines.Add($"Mute without {mute.Binding.Text}: untick the Sounds checkbox (Alerts section); it works the same");
            if (failures.FirstOrDefault(f => f.Binding.Action == HotkeyAction.ThatWasWrong) is { } wrong)
                lines.Add($"\"That was wrong\" saves are unavailable until {wrong.Binding.Text} is free or another combination is chosen");
            if (failures.FirstOrDefault(f => f.Binding.Action == HotkeyAction.TrainingCapture) is { } training)
                lines.Add($"Training captures are unavailable until {training.Binding.Text} is free or another combination is chosen");
        }
        return lines;
    }

    /// <summary>True when the message was a hotkey of ours.</summary>
    public bool HandleMessage(int msg, nint wParam)
    {
        if (msg != WmHotkey)
            return false;
        var id = (int)wParam;
        if (!Enum.IsDefined(typeof(HotkeyAction), id))
            return false;
        Pressed?.Invoke((HotkeyAction)id);
        return true;
    }

    private void UnregisterAll()
    {
        foreach (var id in _registered)
        {
            try
            {
                UnregisterHotKey(_hwnd, id);
            }
            catch (Exception)
            {
            }
        }
        _registered.Clear();
    }

    public void Dispose() => UnregisterAll();

    /// <summary>
    /// When the message this thread is handling was posted (GetMessageTime: for WM_HOTKEY, the press), on
    /// Environment.TickCount64's clock; now when there is none (<see cref="HotkeyTime"/>).
    /// </summary>
    public static long CurrentMessageTime() =>
        HotkeyTime.FromMessageTime(unchecked((uint)GetMessageTime()), Environment.TickCount64);

    [DllImport("user32.dll")]
    private static extern int GetMessageTime();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}
