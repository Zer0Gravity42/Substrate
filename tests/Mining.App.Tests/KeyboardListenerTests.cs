using System.Buffers.Binary;
using System.ComponentModel;
using Mining.App.Services;
using Mining.Core.Config;

namespace Mining.App.Tests;

public class RawKeyboardTests
{
    private const ushort Make = 0x1D, E0 = RawKeyboard.RiKeyE0, Up = RawKeyboard.RiKeyBreak;
    private static readonly nint Device = 0x1234;

    [Theory]
    [InlineData(0x11, 0x1D, 0, 0xA2u)] // left Ctrl
    [InlineData(0x11, 0x1D, E0, 0xA3u)] // right Ctrl (E0)
    [InlineData(0x12, 0x38, 0, 0xA4u)] // left Alt
    [InlineData(0x12, 0x38, E0, 0xA5u)] // right Alt (E0)
    [InlineData(0x10, 0x2A, 0, 0xA0u)] // left Shift
    [InlineData(0x10, 0x36, 0, 0xA1u)] // right Shift (make code 0x36)
    [InlineData(0x54, 0x14, 0, 0x54u)] // T
    public void Generic_modifiers_become_the_left_or_right_codes_the_tracker_expects(ushort vKey, ushort makeCode, ushort flags, uint expected)
    {
        Assert.Equal(new RawKey(expected, true), RawKeyboard.Parse(vKey, makeCode, flags, Device));
    }

    [Fact]
    public void The_break_flag_is_a_key_up()
    {
        Assert.Equal(new RawKey(0x54, false), RawKeyboard.Parse(0x54, 0x14, Up, Device));
        Assert.Equal(new RawKey(0xA3, false), RawKeyboard.Parse(0x11, Make, (ushort)(Up | E0), Device));
    }

    [Fact]
    public void Fake_keys_and_injected_input_are_ignored()
    {
        Assert.Null(RawKeyboard.Parse(0xFF, 0x2A, E0, Device)); // VKey 0xFF: a fake key (e.g. the E0 2A of an extended key)
        Assert.Null(RawKeyboard.Parse(0x54, 0x14, 0, 0)); // hDevice 0: SendInput, not a keyboard
    }

    [Fact]
    public void The_header_is_24_bytes_on_x64_and_the_keyboard_fields_follow_it()
    {
        if (IntPtr.Size == 8)
        {
            // Pinned to the Windows headers, independently of the offsets RawKeyboard reads.
            Assert.Equal(24, RawKeyboard.HeaderSize);
            Assert.Equal(40, RawKeyboard.Size); // the dwSize Windows gives a keyboard RAWINPUT on x64
            Assert.Equal(30, RawKeyboard.VKeyOffset); // RAWKEYBOARD.VKey after MakeCode, Flags, Reserved
        }
        Assert.Equal(RawKeyboard.HeaderSize + 16, RawKeyboard.Size);

        var buffer = RawInput(RawKeyboard.RimTypeKeyboard, Device, vKey: 0x11, makeCode: Make, flags: E0);
        Assert.Equal(new RawKey(0xA3, true), RawKeyboard.Read(buffer));
    }

    [Fact]
    public void Reading_a_buffer_ignores_injected_input_other_devices_and_short_buffers()
    {
        Assert.Null(RawKeyboard.Read(RawInput(RawKeyboard.RimTypeKeyboard, 0, 0x54, 0x14, 0)));
        Assert.Null(RawKeyboard.Read(RawInput(0 /* mouse */, Device, 0x54, 0x14, 0)));
        Assert.Null(RawKeyboard.Read(RawInput(RawKeyboard.RimTypeKeyboard, Device, 0x54, 0x14, 0).AsSpan(0, RawKeyboard.Size - 1)));
    }

    [Fact]
    public void Ctrl_alt_t_through_parser_and_tracker_fires_training_capture_once_even_while_t_repeats()
    {
        var tracker = new HotkeyKeyTracker();
        tracker.SetBindings(HotkeySettings.Bindings(OldKeys.CtrlAlt()));
        var fired = new List<HotkeyAction>();
        void Key(ushort vKey, ushort makeCode, ushort flags)
        {
            if (RawKeyboard.Parse(vKey, makeCode, flags, Device) is { } k && tracker.OnKey(k.Vk, k.Down) is { } action)
                fired.Add(action);
        }

        Key(0x11, 0x1D, 0); // Ctrl down
        Key(0x12, 0x38, 0); // Alt down
        Key(0x54, 0x14, 0); // T down
        Key(0x54, 0x14, 0); // auto-repeat
        Key(0x54, 0x14, 0); // auto-repeat
        Key(0x54, 0x14, Up);
        Key(0x12, 0x38, Up);
        Key(0x11, 0x1D, Up);
        Assert.Equal([HotkeyAction.TrainingCapture], fired);

        fired.Clear();
        Key(0x11, 0x1D, E0); // right Ctrl
        Key(0x12, 0x38, E0); // right Alt
        Key(0x54, 0x14, 0); // T down
        Key(0x54, 0x14, 0); // auto-repeat
        Key(0x54, 0x14, Up);
        Key(0x12, 0x38, (ushort)(Up | E0));
        Key(0x11, 0x1D, (ushort)(Up | E0));
        Assert.Equal([HotkeyAction.TrainingCapture], fired);
    }

    /// <summary>A RAWINPUT for a keyboard in this process's layout (RAWINPUTHEADER, then RAWKEYBOARD).</summary>
    private static byte[] RawInput(uint type, nint device, ushort vKey, ushort makeCode, ushort flags)
    {
        var b = new byte[RawKeyboard.Size];
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0), type);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), (uint)b.Length);
        if (IntPtr.Size == 8)
            BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(8), device);
        else
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8), (int)device);
        var k = RawKeyboard.HeaderSize;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(k), makeCode);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(k + 2), flags);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(k + 6), vKey);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(k + 8), 0x0100); // WM_KEYDOWN
        return b;
    }
}

public class KeyboardListenerTests
{
    [Fact]
    public void The_listener_registers_on_its_own_thread_and_disposes_without_hanging()
    {
        // The test thread stands in for the UI thread: it has a dispatcher that is never pumped here, so a listener that
        // needed it could not register or receive input.
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        KeyboardListener listener;
        try
        {
            listener = new KeyboardListener(ui);
        }
        catch (Win32Exception) when (!Environment.UserInteractive)
        {
            return; // no desktop (a service session): nothing to register with
        }

        Assert.NotEqual(Environment.CurrentManagedThreadId, listener.ListenerThreadId);
        Assert.Equal(ThreadPriority.Normal, listener.ListenerThreadPriority);
        Assert.True(listener.Registered);
        listener.SetBindings([]); // any thread may set the bindings

        var watch = System.Diagnostics.Stopwatch.StartNew();
        listener.Dispose();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"dispose took {watch.Elapsed}");
        Assert.False(listener.ListenerThreadAlive);
        listener.Dispose(); // twice is harmless
    }

    [Fact]
    public void Two_listeners_one_after_the_other_both_register()
    {
        if (!Environment.UserInteractive)
            return;
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        using (var first = new KeyboardListener(ui))
            Assert.True(first.Registered);
        using var second = new KeyboardListener(ui); // the window class from the first is reused
        Assert.True(second.Registered);
    }

    [Fact]
    public void An_exception_while_starting_is_a_start_error_not_a_crash_or_a_silent_success()
    {
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        var hooks = new KeyboardListener.TestHooks { BeforeRegister = () => throw new InvalidOperationException("boom") };

        var ex = Assert.Throws<Win32Exception>(() => new KeyboardListener(ui, hooks));

        Assert.Contains("boom", ex.Message);
    }

    [Fact]
    public void An_exception_in_the_loop_stops_the_listener_cleanly_and_says_why()
    {
        if (!Environment.UserInteractive)
            return;
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        var hooks = new KeyboardListener.TestHooks { OnMessage = () => throw new InvalidOperationException("loop fault") };
        using var listener = new KeyboardListener(ui, hooks);
        Assert.True(listener.Registered);
        Assert.Null(listener.StopReason);

        listener.WakeForTest(); // one message through the loop: the fault
        Assert.True(SpinWait.SpinUntil(() => !listener.ListenerThreadAlive, TimeSpan.FromSeconds(2)));

        Assert.False(listener.Registered);
        Assert.Contains("loop fault", listener.StopReason);
    }

    [Fact]
    public void A_start_that_times_out_leaves_no_thread_or_registration_behind()
    {
        if (!Environment.UserInteractive)
            return;
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        using var release = new ManualResetEventSlim(false);
        Thread? thread = null;
        var hooks = new KeyboardListener.TestHooks
        {
            StartTimeout = TimeSpan.FromMilliseconds(200),
            BeforeRegister = () =>
            {
                thread = Thread.CurrentThread;
                release.Wait(TimeSpan.FromSeconds(5)); // registration comes only after the constructor gave up
            },
        };

        var ex = Assert.Throws<Win32Exception>(() => new KeyboardListener(ui, hooks));
        Assert.Contains("did not start", ex.Message);
        release.Set();

        Assert.NotNull(thread);
        Assert.True(thread!.Join(TimeSpan.FromSeconds(2)), "the abandoned listener thread kept running");
    }

    [Fact]
    public void A_stopped_listener_is_a_warning_line_with_its_reason()
    {
        var lines = Hotkeys.WarningLines([], "GetMessage failed (Windows error 1400)", listenerStopped: true);
        Assert.Equal(["Keyboard listener stopped (GetMessage failed (Windows error 1400)): hotkeys do not work while the game has focus"], lines);
        Assert.StartsWith("Keyboard listener not running (x)", Hotkeys.WarningLines([], "x").Single());
    }
}
