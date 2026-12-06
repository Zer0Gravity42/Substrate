using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Mining.App.Services;

/// <summary>
/// The second hotkey path: Raw Input (RegisterRawInputDevices with RIDEV_INPUTSINK), which sees keys while Star Citizen
/// has focus, when RegisterHotKey's messages are not delivered. It only reads: Windows sends a copy of each keyboard event
/// to our window, so no key is ever swallowed, delayed or changed, our combinations included. Injected events (SendInput,
/// no device) are ignored, and only key codes are read to match the configured combinations; nothing is logged or
/// stored. Each event just updates <see cref="HotkeyKeyTracker"/> and posts the action to the UI thread.
/// <para>
/// Why not a low-level keyboard hook (user report, 2026-12-03): Windows silently removes a WH_KEYBOARD_LL hook whose
/// callback misses LowLevelHooksTimeout, and a managed callback waits out every garbage collection in this process (the
/// reader allocates large frames several times a second, under game load). In game the hook was removed again and again,
/// even right after re-installing it. Raw input has no timeout and is never removed: events wait in our queue until read.
/// </para>
/// <para>
/// Its own thread ("Keyboard input", Normal priority) creates a message-only window (HWND_MESSAGE), registers it for the
/// keyboard and runs nothing but a Win32 message loop (GetMessage/DispatchMessage), so the UI thread is never needed to
/// read a key. Only the action is posted to the UI thread (<see cref="Pressed"/> is raised there). The window's
/// procedure is DefWindowProc itself: no managed code runs inside a window procedure.
/// </para>
/// <para>
/// One per process: Windows keeps a single raw-input registration per device type per process, so a second
/// KeyboardListener (or any other RegisterRawInputDevices call for the keyboard, e.g. from a HID or gamepad library)
/// would take the keyboard's input away from this one, and disposing either would remove it for both. AppHost creates
/// exactly one; the tests that create listeners are in one test class, so they run one after another.
/// </para>
/// <para>
/// If Star Citizen runs as administrator and this app does not, Windows may not pass the game's keys to this app. The
/// Win32 plumbing is tested for its thread, registration and shutdown; the event parsing
/// (<see cref="RawKeyboard"/>) and the matching it uses are unit tested.
/// </para>
/// </summary>
public sealed class KeyboardListener : IDisposable
{
    private const int WmInput = 0x00FF, WmQuit = 0x0012;
    private const uint RidInput = 0x10000003;
    private const uint RidevRemove = 0x00000001, RidevInputSink = 0x00000100;
    private const ushort UsagePageGeneric = 0x01, UsageKeyboard = 0x06;
    private const int ErrorClassAlreadyExists = 1410;
    private const string ClassName = "MiningOverlay.KeyboardInput";
    private static readonly nint HwndMessage = -3;

    /// <summary>Room for one keyboard RAWINPUT (40 bytes on x64); only the keyboard is registered.</summary>
    private const int BufferSize = 64;

    private readonly Dispatcher _dispatcher;
    private readonly Lock _gate = new(); // the tracker is used by the listener thread and the UI thread (SetBindings, Reset)
    // GetAsyncKeyState confirms the held modifiers when a hotkey key goes down (a missed key-up must not fire a hotkey).
    private readonly HotkeyKeyTracker _tracker = new(vk => (GetAsyncKeyState((int)vk) & 0x8000) != 0);
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _started = new(false);
    private readonly byte[] _bytes = new byte[BufferSize]; // touched only on the listener thread
    private volatile uint _nativeThreadId;
    private volatile bool _registered;
    private string? _startError;
    private int _startErrorCode;
    private volatile bool _disposed;

    /// <summary>Fault injection for tests (internal): runs on the listener thread.</summary>
    internal sealed class TestHooks
    {
        /// <summary>After the window is created, before RegisterRawInputDevices.</summary>
        public Action? BeforeRegister { get; init; }

        /// <summary>For every message the loop takes, before it is handled.</summary>
        public Action? OnMessage { get; init; }

        /// <summary>How long the constructor waits for the registration.</summary>
        public TimeSpan StartTimeout { get; init; } = TimeSpan.FromSeconds(10);
    }

    private readonly TestHooks? _hooks;
    private volatile string? _stopReason;

    /// <summary>
    /// Starts the listener thread and registers for raw keyboard input there; returns once registered. Throws
    /// Win32Exception when Windows refuses or the thread does not start (it is then told to quit, so no registered
    /// window is left behind). <paramref name="dispatcher"/> is the UI thread's, where <see cref="Pressed"/> and
    /// <see cref="Stopped"/> are raised.
    /// </summary>
    public KeyboardListener(Dispatcher dispatcher)
        : this(dispatcher, null)
    {
    }

    internal KeyboardListener(Dispatcher dispatcher, TestHooks? hooks)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _hooks = hooks;
        _thread = new Thread(Run) { IsBackground = true, Name = "Keyboard input", Priority = ThreadPriority.Normal };
        _thread.Start();
        var timeout = hooks?.StartTimeout ?? TimeSpan.FromSeconds(10);
        if (!_started.Wait(timeout))
        {
            // The thread may still register later: tell it to quit (it checks _disposed after registering, and a
            // WM_QUIT reaches its loop once it has a queue), so nothing is left registered with no owner.
            _disposed = true;
            if (_nativeThreadId != 0)
                PostThreadMessage(_nativeThreadId, WmQuit, 0, 0);
            throw new Win32Exception($"the keyboard input thread did not start within {timeout.TotalSeconds:0.#} s");
        }
        if (_startError is not null)
            throw new Win32Exception(_startErrorCode, _startError);
        // Locking the session sends the key-ups elsewhere; start clean afterwards.
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    /// <summary>
    /// Raised on the UI thread when a configured combination is pressed, with the press's own time on
    /// Environment.TickCount64's clock (from the WM_INPUT message time, <see cref="HotkeyTime"/>).
    /// </summary>
    public event Action<HotkeyAction, long>? Pressed;

    /// <summary>
    /// Raised on the UI thread, with the reason, when the listener stopped after it had started (its message loop failed).
    /// Hotkeys then no longer work while the game has focus.
    /// </summary>
    public event Action<string>? Stopped;

    /// <summary>Why the listener stopped after starting, or null while it runs (and after a normal dispose).</summary>
    public string? StopReason => _stopReason;

    /// <summary>The managed id of the listener's own thread (never the UI thread's).</summary>
    public int ListenerThreadId => _thread.ManagedThreadId;

    /// <summary>The listener thread's priority.</summary>
    public ThreadPriority ListenerThreadPriority => _thread.Priority;

    /// <summary>Whether the listener thread is still running (false once disposed).</summary>
    public bool ListenerThreadAlive => _thread.IsAlive;

    /// <summary>Whether the window is registered for raw keyboard input (until disposed).</summary>
    public bool Registered => _registered;

    /// <summary>Replaces the combinations to match. Any thread.</summary>
    public void SetBindings(IReadOnlyList<HotkeyBinding> bindings)
    {
        lock (_gate) _tracker.SetBindings(bindings);
    }

    /// <summary>
    /// The listener thread. Nothing escapes it: a failure before the registration is the constructor's error, a failure
    /// afterwards (an exception, or GetMessage returning -1) ends the loop cleanly and is reported through
    /// <see cref="Stopped"/>. Either way the registration is removed and the window destroyed here, on this thread.
    /// </summary>
    private void Run()
    {
        nint hwnd = 0, buffer = 0;
        var running = false;
        try
        {
            _nativeThreadId = GetCurrentThreadId();
            buffer = Marshal.AllocHGlobal(BufferSize);
            hwnd = CreateMessageWindow();
            if (hwnd == 0)
            {
                Fail("the keyboard input window could not be created");
                return;
            }
            _hooks?.BeforeRegister?.Invoke();
            var device = new RawInputDevice { UsagePage = UsagePageGeneric, Usage = UsageKeyboard, Flags = RidevInputSink, Target = hwnd };
            if (!RegisterRawInputDevices([device], 1, (uint)Marshal.SizeOf<RawInputDevice>()))
            {
                Fail("RegisterRawInputDevices failed");
                return;
            }
            _registered = true;
            if (_disposed)
                return; // the constructor gave up waiting: unregister and end
            running = true;
            _started.Set();

            while (true)
            {
                var got = GetMessage(out var msg, 0, 0, 0);
                if (got == 0)
                    break; // WM_QUIT from Dispose
                if (got == -1)
                {
                    Stop($"GetMessage failed (Windows error {Marshal.GetLastPInvokeError()})");
                    break;
                }
                _hooks?.OnMessage?.Invoke();
                if (msg.Message == WmInput)
                    OnInput(msg.LParam, unchecked((uint)msg.Time), buffer);
                DispatchMessage(ref msg); // DefWindowProc: for WM_INPUT it frees the system's copy of the event
            }
        }
        catch (Exception ex)
        {
            var reason = $"{ex.GetType().Name}: {ex.Message}";
            if (running)
            {
                Stop(reason);
            }
            else
            {
                _startErrorCode = 0;
                _startError = $"the keyboard listener failed to start ({reason})";
            }
        }
        finally
        {
            try
            {
                if (_registered)
                {
                    var remove = new RawInputDevice { UsagePage = UsagePageGeneric, Usage = UsageKeyboard, Flags = RidevRemove, Target = 0 };
                    RegisterRawInputDevices([remove], 1, (uint)Marshal.SizeOf<RawInputDevice>());
                }
                if (hwnd != 0) DestroyWindow(hwnd);
                if (buffer != 0) Marshal.FreeHGlobal(buffer);
            }
            catch (Exception)
            {
                // Clean-up is best effort; nothing may escape this thread.
            }
            _registered = false;
            _started.Set(); // never leave the constructor waiting
        }
    }

    /// <summary>A start-up failure with the Windows error of the call that just failed.</summary>
    private void Fail(string what)
    {
        _startErrorCode = Marshal.GetLastPInvokeError();
        _startError = $"{what}: {new Win32Exception(_startErrorCode).Message} (Windows error {_startErrorCode})";
    }

    /// <summary>The loop failed after starting: record why and tell the UI thread (not after a dispose).</summary>
    private void Stop(string reason)
    {
        _stopReason = reason;
        if (_disposed)
            return;
        try
        {
            _dispatcher.BeginInvoke(new Action(() => Stopped?.Invoke(reason)));
        }
        catch (Exception)
        {
        }
    }

    /// <summary>Posts a harmless WM_NULL to the loop (tests: drives one message through <see cref="TestHooks.OnMessage"/>).</summary>
    internal void WakeForTest()
    {
        if (_nativeThreadId != 0)
            PostThreadMessage(_nativeThreadId, 0, 0, 0);
    }

    /// <summary>A message-only window whose procedure is DefWindowProcW itself (its class is registered once per process).</summary>
    private static nint CreateMessageWindow()
    {
        var instance = GetModuleHandle(null);
        var wc = new WndClassEx
        {
            Size = (uint)Marshal.SizeOf<WndClassEx>(),
            WndProc = GetProcAddress(GetModuleHandle("user32.dll"), "DefWindowProcW"),
            Instance = instance,
            ClassName = ClassName,
        };
        if (wc.WndProc == 0)
            return 0;
        if (RegisterClassEx(ref wc) == 0 && Marshal.GetLastPInvokeError() != ErrorClassAlreadyExists)
            return 0;
        return CreateWindowEx(0, ClassName, "Mining overlay keyboard input", 0, 0, 0, 0, 0, HwndMessage, 0, instance, 0);
    }

    /// <summary>One WM_INPUT (listener thread): read the event, follow the keyboard, post a pressed hotkey.</summary>
    private void OnInput(nint rawInput, uint messageTime, nint buffer)
    {
        try
        {
            var size = (uint)BufferSize;
            var got = GetRawInputData(rawInput, RidInput, buffer, ref size, (uint)RawKeyboard.HeaderSize);
            if (got == uint.MaxValue || got > BufferSize)
                return;
            Marshal.Copy(buffer, _bytes, 0, (int)got);
            if (RawKeyboard.Read(_bytes.AsSpan(0, (int)got)) is not { } key)
                return;
            HotkeyAction? action;
            // altDown: the tracker's own Alt state (raw input carries no system Alt flag). The message time lets the
            // tracker trust modifiers pressed just before the hotkey key even when this event is read late (after a GC
            // pause); GetAsyncKeyState still confirms modifiers held longer (a key-up lost to the secure desktop).
            lock (_gate) action = _tracker.OnKey(key.Vk, key.Down, altDown: null, timeMs: messageTime);
            if (action is { } a)
            {
                var at = HotkeyTime.FromMessageTime(messageTime, Environment.TickCount64);
                _dispatcher.BeginInvoke(new Action(() => Pressed?.Invoke(a, at)));
            }
        }
        catch (Exception)
        {
            // Never let a failure here end the loop.
        }
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        try
        {
            lock (_gate) _tracker.Reset();
        }
        catch (Exception)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        if (_nativeThreadId != 0)
            PostThreadMessage(_nativeThreadId, WmQuit, 0, 0); // the loop ends, unregisters and destroys its window on its own thread
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint HWnd;
        public int Message;
        public nint WParam;
        public nint LParam;
        public int Time;
        public int PtX;
        public int PtY;
        public int Private;
    }

    /// <summary>RAWINPUTDEVICE.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public nint Target;
    }

    /// <summary>WNDCLASSEXW.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint Size;
        public uint Style;
        public nint WndProc;
        public int ClassExtra;
        public int WindowExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public string? MenuName;
        public string? ClassName;
        public nint IconSmall;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(nint rawInput, uint command, nint data, ref uint size, uint headerSize);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "RegisterClassExW")]
    private static extern ushort RegisterClassEx(ref WndClassEx wc);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")]
    private static extern nint CreateWindowEx(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", EntryPoint = "GetMessageW")]
    private static extern int GetMessage(out Msg msg, nint hWnd, uint min, uint max);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static extern nint DispatchMessage(ref Msg msg);

    [DllImport("user32.dll", SetLastError = true, EntryPoint = "PostThreadMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessage(uint threadId, int msg, nint wParam, nint lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
    private static extern nint GetModuleHandle(string? moduleName);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern nint GetProcAddress(nint module, string procName);
}

/// <summary>One key event from raw input, as the tracker takes it: a left/right virtual-key code and down or up.</summary>
public readonly record struct RawKey(uint Vk, bool Down);

/// <summary>
/// Reads RAWINPUT keyboard events (<see cref="KeyboardListener"/>). Pure: tested with built buffers.
/// </summary>
public static class RawKeyboard
{
    /// <summary>RAWKEYBOARD.Flags: key up.</summary>
    public const ushort RiKeyBreak = 0x01;

    /// <summary>RAWKEYBOARD.Flags: the scan code had the E0 prefix (right Ctrl, right Alt, ...).</summary>
    public const ushort RiKeyE0 = 0x02;

    /// <summary>RAWINPUTHEADER.dwType of a keyboard.</summary>
    public const uint RimTypeKeyboard = 1;

    private const uint VkShift = 0x10, VkControl = 0x11, VkMenu = 0x12, VkFake = 0xFF;
    private const uint VkLShift = 0xA0, VkRShift = 0xA1, VkLControl = 0xA2, VkRControl = 0xA3, VkLMenu = 0xA4, VkRMenu = 0xA5;
    private const ushort RightShiftMakeCode = 0x36;

    /// <summary>RAWINPUTHEADER: dwType, dwSize, then hDevice and wParam (pointer-sized): 24 bytes on x64, 16 on x86.</summary>
    public static int HeaderSize => 8 + 2 * IntPtr.Size;

    /// <summary>RAWINPUT for a keyboard: the header, then RAWKEYBOARD (MakeCode, Flags, Reserved, VKey, Message, ExtraInformation).</summary>
    public static int Size => HeaderSize + 16;

    /// <summary>Where RAWKEYBOARD.VKey sits in a RAWINPUT (after MakeCode, Flags and Reserved).</summary>
    public static int VKeyOffset => HeaderSize + 6;

    /// <summary>
    /// One event's fields as the tracker takes them, or null when it is ignored: a fake key (VKey 0xFF) or injected input
    /// (no device: SendInput). Generic Ctrl/Alt/Shift become the left or right codes the low-level hook used to give.
    /// </summary>
    public static RawKey? Parse(ushort vKey, ushort makeCode, ushort flags, nint device)
    {
        if (device == 0 || vKey == VkFake)
            return null;
        var e0 = (flags & RiKeyE0) != 0;
        uint vk = vKey switch
        {
            (ushort)VkControl => e0 ? VkRControl : VkLControl,
            (ushort)VkMenu => e0 ? VkRMenu : VkLMenu,
            (ushort)VkShift => makeCode == RightShiftMakeCode ? VkRShift : VkLShift,
            _ => vKey,
        };
        return new RawKey(vk, (flags & RiKeyBreak) == 0);
    }

    /// <summary>A whole RAWINPUT as GetRawInputData(RID_INPUT) gives it; null when it is not a usable keyboard event.</summary>
    public static RawKey? Read(ReadOnlySpan<byte> rawInput)
    {
        if (rawInput.Length < Size || BinaryPrimitives.ReadUInt32LittleEndian(rawInput) != RimTypeKeyboard)
            return null;
        nint device = IntPtr.Size == 8
            ? (nint)BinaryPrimitives.ReadInt64LittleEndian(rawInput[8..])
            : BinaryPrimitives.ReadInt32LittleEndian(rawInput[8..]);
        var k = rawInput[HeaderSize..];
        var makeCode = BinaryPrimitives.ReadUInt16LittleEndian(k);
        var flags = BinaryPrimitives.ReadUInt16LittleEndian(k[2..]);
        var vKey = BinaryPrimitives.ReadUInt16LittleEndian(k[6..]);
        return Parse(vKey, makeCode, flags, device);
    }
}
