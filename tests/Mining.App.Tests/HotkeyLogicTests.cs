using Mining.App.Services;
using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Ores;

namespace Mining.App.Tests;

public class HotkeyComboTests
{
    [Theory]
    [InlineData("Ctrl+Alt+E", HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x45u, "Ctrl+Alt+E")]
    [InlineData(" alt + ctrl + e ", HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x45u, "Ctrl+Alt+E")]
    [InlineData("Control+Shift+F5", HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, 0x74u, "Ctrl+Shift+F5")]
    [InlineData("shift+win+1", HotkeyModifiers.Shift | HotkeyModifiers.Win, 0x31u, "Shift+Win+1")]
    [InlineData("Ctrl+Alt+NumPad3", HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x63u, "Ctrl+Alt+NumPad3")]
    [InlineData("ctrl+alt+pgup", HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x21u, "Ctrl+Alt+PageUp")]
    [InlineData("Alt+F12", HotkeyModifiers.Alt, 0x7Bu, "Alt+F12")]
    [InlineData("Windows+Space", HotkeyModifiers.Win, 0x20u, "Win+Space")]
    public void Parses_and_formats_canonically(string text, HotkeyModifiers modifiers, uint vk, string canonical)
    {
        Assert.True(HotkeyCombo.TryParse(text, out var combo, out var error), error);
        Assert.Equal(modifiers, combo.Modifiers);
        Assert.Equal(vk, combo.VirtualKey);
        Assert.Equal(canonical, combo.ToString());
        Assert.True(HotkeyCombo.TryParse(combo.ToString(), out var again, out _));
        Assert.Equal(combo, again);
    }

    [Theory]
    [InlineData(null, "empty")]
    [InlineData("", "empty")]
    [InlineData("   ", "empty")]
    [InlineData("E", "Ctrl, Alt or Win")]
    [InlineData("Shift+F5", "Ctrl, Alt or Win")]
    [InlineData("Ctrl+C", "reserved")]
    [InlineData("ctrl+v", "reserved")]
    [InlineData("Ctrl+X", "reserved")]
    [InlineData("Ctrl+Z", "reserved")]
    [InlineData("Ctrl+Y", "reserved")]
    [InlineData("Ctrl+A", "reserved")]
    [InlineData("Ctrl+S", "reserved")]
    [InlineData("Alt+F4", "reserved")]
    [InlineData("Alt+Tab", "reserved")]
    [InlineData("Win+L", "reserved")]
    [InlineData("Ctrl+Alt+Delete", "reserved")]
    [InlineData("Ctrl+Alt+Shift+Del", "reserved")]
    [InlineData("Ctrl+Alt", "no key")]
    [InlineData("Ctrl+E+W", "more than one key")]
    [InlineData("Ctrl+Alt+Foo", "\"Foo\" is not a key")]
    [InlineData("Ctrl++E", "empty part")]
    [InlineData("Ctrl+Alt+Esc", "\"Esc\" is not a key")]
    public void Rejects_invalid_text_with_a_reason(string? text, string reason)
    {
        Assert.False(HotkeyCombo.TryParse(text, out _, out var error));
        Assert.Contains(reason, error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Defaults_are_alt_shift_e_w_m_and_distinct()
    {
        Assert.Equal("Alt+Shift+E", HotkeySettings.Default(HotkeyAction.EditMode));
        Assert.Equal("Alt+Shift+W", HotkeySettings.Default(HotkeyAction.ThatWasWrong));
        Assert.Equal("Alt+Shift+M", HotkeySettings.Default(HotkeyAction.Mute));
        var s = new Settings();
        Assert.Equal("Alt+Shift+E", s.EditModeHotkey);
        Assert.Equal("Alt+Shift+W", s.ThatWasWrongHotkey);
        Assert.Equal("Alt+Shift+M", s.MuteHotkey);
    }
}

public class HotkeyKeyTrackerTests
{
    private const uint LCtrl = 0xA2, RCtrl = 0xA3, Ctrl = 0x11, LAlt = 0xA4, LShift = 0xA0, LWin = 0x5B;
    private const uint E = 0x45, W = 0x57, M = 0x4D, X = 0x58;

    private static HotkeyKeyTracker Tracker()
    {
        var t = new HotkeyKeyTracker();
        t.SetBindings(HotkeySettings.Bindings(OldKeys.CtrlAlt()));
        return t;
    }

    [Fact]
    public void Ctrl_alt_e_fires_once_on_key_down_and_not_on_auto_repeat()
    {
        var t = Tracker();
        Assert.Null(t.OnKey(LCtrl, down: true));
        Assert.Null(t.OnKey(LAlt, down: true));
        Assert.Equal(HotkeyAction.EditMode, t.OnKey(E, down: true));
        Assert.Null(t.OnKey(E, down: true)); // auto-repeat
        Assert.Null(t.OnKey(E, down: true));
        Assert.Null(t.OnKey(E, down: false));
        Assert.Equal(HotkeyAction.EditMode, t.OnKey(E, down: true)); // a new press
    }

    [Fact]
    public void Modifier_repeats_while_held_do_not_matter()
    {
        var t = Tracker();
        t.OnKey(LCtrl, true);
        t.OnKey(LAlt, true);
        t.OnKey(LAlt, true);
        t.OnKey(LAlt, true);
        Assert.Equal(HotkeyAction.Mute, t.OnKey(M, true));
    }

    [Fact]
    public void Key_up_is_never_a_match()
    {
        var t = Tracker();
        t.OnKey(LCtrl, true);
        t.OnKey(LAlt, true);
        Assert.Null(t.OnKey(W, down: false));
    }

    [Fact]
    public void Both_ctrl_keys_are_tracked_separately()
    {
        var t = Tracker();
        t.OnKey(LCtrl, true);
        t.OnKey(RCtrl, true);
        t.OnKey(LCtrl, false); // right Ctrl still held
        t.OnKey(LAlt, true);
        Assert.Equal(HotkeyAction.ThatWasWrong, t.OnKey(W, true));
    }

    [Fact]
    public void Generic_ctrl_code_counts_as_ctrl()
    {
        var t = Tracker();
        t.OnKey(Ctrl, true);
        t.OnKey(LAlt, true);
        Assert.Equal(HotkeyAction.EditMode, t.OnKey(E, true));
    }

    [Fact]
    public void Released_modifier_no_longer_counts()
    {
        var t = Tracker();
        t.OnKey(LCtrl, true);
        t.OnKey(LCtrl, false);
        t.OnKey(LAlt, true);
        Assert.Null(t.OnKey(E, true));
    }

    [Fact]
    public void Extra_modifiers_do_not_match_like_register_hotkey()
    {
        var t = Tracker();
        t.OnKey(LCtrl, true);
        t.OnKey(LAlt, true);
        t.OnKey(LShift, true);
        Assert.Null(t.OnKey(E, true));
        t.OnKey(LShift, false);
        t.OnKey(LWin, true);
        Assert.Null(t.OnKey(E, true));
    }

    [Fact]
    public void Plain_key_without_modifiers_never_matches()
    {
        var t = Tracker();
        Assert.Null(t.OnKey(E, true));
        Assert.Null(t.OnKey(M, true));
    }

    [Fact]
    public void A_missed_key_up_is_forgotten_after_another_key_goes_down()
    {
        var t = Tracker();
        t.OnKey(LCtrl, true);
        t.OnKey(LAlt, true);
        Assert.Equal(HotkeyAction.EditMode, t.OnKey(E, true));
        // E's key-up never arrives (e.g. it went to another desktop); another key goes down.
        t.OnKey(X, true);
        t.OnKey(X, false);
        Assert.Equal(HotkeyAction.EditMode, t.OnKey(E, true));
    }

    [Fact]
    public void The_systems_alt_flag_corrects_a_stuck_alt()
    {
        var t = Tracker();
        t.OnKey(LCtrl, true);
        t.OnKey(LAlt, true); // Ctrl+Alt+Del: the key-ups go to the secure desktop
        Assert.Null(t.OnKey(E, true, altDown: false));
        t.OnKey(E, false, altDown: false);
        Assert.Equal(HotkeyAction.EditMode, t.OnKey(E, true, altDown: true)); // Ctrl still held, Alt pressed again
    }

    [Fact]
    public void Reset_forgets_every_held_key()
    {
        var t = Tracker();
        t.OnKey(LCtrl, true);
        t.OnKey(LAlt, true);
        t.Reset();
        Assert.Null(t.OnKey(E, true));
    }

    [Fact]
    public void New_bindings_replace_the_old_ones()
    {
        var t = Tracker();
        var s = new Settings { EditModeHotkey = "Ctrl+Shift+F5" };
        t.SetBindings(HotkeySettings.Bindings(s));
        t.OnKey(LCtrl, true);
        t.OnKey(LShift, true);
        Assert.Equal(HotkeyAction.EditMode, t.OnKey(0x74, true));
        t.OnKey(LShift, false);
        t.OnKey(LAlt, true);
        Assert.Null(t.OnKey(E, true));
    }
}

public class HotkeyKeyTrackerProbeTests
{
    private const uint LCtrl = 0xA2, LAlt = 0xA4, LShift = 0xA0, LWin = 0x5B, Ctrl = 0x11, Alt = 0x12, Shift = 0x10;
    private const uint E = 0x45, F5 = 0x74;

    /// <summary>The keys Windows says are down right now (GetAsyncKeyState in the app).</summary>
    private readonly HashSet<uint> _physical = [];

    private bool IsDown(uint vk) => _physical.Contains(vk) || vk switch
    {
        Ctrl => _physical.Contains(LCtrl) || _physical.Contains(0xA3),
        Alt => _physical.Contains(LAlt) || _physical.Contains(0xA5),
        Shift => _physical.Contains(LShift) || _physical.Contains(0xA1),
        _ => false,
    };

    private HotkeyKeyTracker Tracker(Settings? s = null)
    {
        var t = new HotkeyKeyTracker(IsDown);
        t.SetBindings(HotkeySettings.Bindings(s ?? OldKeys.CtrlAlt()));
        return t;
    }

    private HotkeyAction? Press(HotkeyKeyTracker t, uint vk, bool down, bool? altDown = null)
    {
        if (down)
            _physical.Add(vk);
        else
            _physical.Remove(vk);
        return t.OnKey(vk, down, altDown);
    }

    [Fact]
    public void A_genuinely_held_combination_still_fires()
    {
        var t = Tracker();
        Press(t, LCtrl, true);
        Press(t, LAlt, true);
        Assert.Equal(HotkeyAction.EditMode, Press(t, E, true));
    }

    [Fact]
    public void Stuck_ctrl_after_a_missed_key_up_does_not_make_alt_e_fire()
    {
        var t = Tracker();
        Press(t, LCtrl, true);
        _physical.Remove(LCtrl); // released in an elevated window: the listener never saw the key-up
        Press(t, LAlt, true);
        Assert.Null(Press(t, E, true, altDown: true));
    }

    [Fact]
    public void Stuck_ctrl_does_not_make_a_plain_key_fire_a_ctrl_binding()
    {
        var t = Tracker(new Settings { EditModeHotkey = "Ctrl+F5" });
        Press(t, LCtrl, true);
        _physical.Remove(LCtrl);
        Assert.Null(Press(t, F5, true));
    }

    [Fact]
    public void Stuck_shift_and_win_are_dropped_and_do_not_fire()
    {
        var t = Tracker(new Settings { EditModeHotkey = "Shift+Win+F5" });
        Press(t, LShift, true);
        Press(t, LWin, true);
        _physical.Remove(LShift);
        _physical.Remove(LWin);
        Assert.Null(Press(t, F5, true));
        Press(t, F5, false);
        // Win genuinely pressed again: Shift is no longer counted, so Win+F5 alone is not Shift+Win+F5.
        Press(t, LWin, true);
        Assert.Null(Press(t, F5, true));
    }

    [Fact]
    public void A_stuck_extra_modifier_no_longer_blocks_the_real_combination()
    {
        var t = Tracker();
        Press(t, LShift, true);
        _physical.Remove(LShift); // missed key-up
        Press(t, LCtrl, true);
        Press(t, LAlt, true);
        Assert.Equal(HotkeyAction.EditMode, Press(t, E, true));
    }

    [Fact]
    public void Keys_that_no_binding_uses_never_query_the_key_state()
    {
        var calls = 0;
        var t = new HotkeyKeyTracker(_ => { calls++; return true; });
        t.SetBindings(HotkeySettings.Bindings(OldKeys.CtrlAlt()));
        t.OnKey(LCtrl, true);
        t.OnKey(0x58, true); // X
        t.OnKey(0x58, false);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void A_quick_chord_read_late_still_fires_once_when_its_modifiers_went_down_just_before()
    {
        // Raw input is read after a GC pause: by then Ctrl and Alt are already up, but their key-downs came 100 and
        // 50 ms before T's, so the event order is trusted.
        var t = Tracker();
        Assert.Null(t.OnKey(LCtrl, true, timeMs: 10_000));
        Assert.Null(t.OnKey(LAlt, true, timeMs: 10_050));
        Assert.Equal(HotkeyAction.EditMode, t.OnKey(E, true, timeMs: 10_100)); // _physical is empty: all keys up now
        Assert.Null(t.OnKey(E, true, timeMs: 10_130)); // auto-repeat
        Assert.Null(t.OnKey(E, false, timeMs: 10_150));
    }

    [Fact]
    public void A_modifier_held_for_seconds_whose_key_up_was_lost_is_still_checked()
    {
        // Ctrl+Alt+Del: the key-ups went to the secure desktop. Five seconds later a plain E must not fire.
        var t = Tracker();
        t.OnKey(LCtrl, true, timeMs: 10_000);
        t.OnKey(LAlt, true, timeMs: 10_000);
        Assert.Null(t.OnKey(E, true, timeMs: 15_000));
    }

    [Fact]
    public void Event_times_are_compared_across_the_tick_count_wrap()
    {
        var t = Tracker();
        t.OnKey(LCtrl, true, timeMs: uint.MaxValue - 50);
        t.OnKey(LAlt, true, timeMs: uint.MaxValue - 10);
        Assert.Equal(HotkeyAction.EditMode, t.OnKey(E, true, timeMs: 40)); // 90 ms after Ctrl, across the wrap
    }

    [Fact]
    public void A_recent_modifier_is_trusted_and_an_old_one_is_checked_in_the_same_chord()
    {
        var t = Tracker();
        Press(t, LCtrl, true); // really held (still down)
        t.OnKey(LShift, true, timeMs: 1_000); // lost key-up, long ago
        _physical.Clear();
        _physical.Add(LCtrl);
        t.OnKey(LAlt, true, timeMs: 20_000); // read late: already up, but recent
        Assert.Equal(HotkeyAction.EditMode, t.OnKey(E, true, timeMs: 20_050)); // Ctrl (still down) + Alt (recent); Shift dropped
    }
}

public class HotkeyRouterTests
{
    [Fact]
    public void Two_presses_reported_listener_listener_registered_registered_run_twice()
    {
        // The UI thread stalled ~100 ms: both listener reports were handled before both WM_HOTKEYs.
        var r = new HotkeyRouter();
        var runs = new[]
        {
            r.Accept(HotkeyAction.Mute, HotkeySource.Listener, 0),
            r.Accept(HotkeyAction.Mute, HotkeySource.Listener, 100),
            r.Accept(HotkeyAction.Mute, HotkeySource.Registered, 101),
            r.Accept(HotkeyAction.Mute, HotkeySource.Registered, 102),
        };
        Assert.Equal([true, true, false, false], runs);
    }

    [Fact]
    public void Two_presses_reported_registered_registered_listener_listener_run_twice()
    {
        var r = new HotkeyRouter();
        var runs = new[]
        {
            r.Accept(HotkeyAction.Mute, HotkeySource.Registered, 0),
            r.Accept(HotkeyAction.Mute, HotkeySource.Registered, 100),
            r.Accept(HotkeyAction.Mute, HotkeySource.Listener, 101),
            r.Accept(HotkeyAction.Mute, HotkeySource.Listener, 102),
        };
        Assert.Equal([true, true, false, false], runs);
    }

    [Fact]
    public void One_press_seen_by_both_paths_runs_once_whichever_comes_first()
    {
        var r = new HotkeyRouter();
        Assert.True(r.Accept(HotkeyAction.Mute, HotkeySource.Listener, 1000));
        Assert.False(r.Accept(HotkeyAction.Mute, HotkeySource.Registered, 1005));

        Assert.True(r.Accept(HotkeyAction.Mute, HotkeySource.Registered, 5000));
        Assert.False(r.Accept(HotkeyAction.Mute, HotkeySource.Listener, 5003));
    }

    [Fact]
    public void Two_quick_presses_seen_by_both_paths_run_twice()
    {
        var r = new HotkeyRouter();
        var runs = new[]
        {
            r.Accept(HotkeyAction.Mute, HotkeySource.Listener, 0),
            r.Accept(HotkeyAction.Mute, HotkeySource.Registered, 4),
            r.Accept(HotkeyAction.Mute, HotkeySource.Listener, 150),
            r.Accept(HotkeyAction.Mute, HotkeySource.Registered, 153),
        };
        Assert.Equal([true, false, true, false], runs);
    }

    [Fact]
    public void Presses_seen_only_by_the_listener_all_run()
    {
        var r = new HotkeyRouter();
        Assert.True(r.Accept(HotkeyAction.EditMode, HotkeySource.Listener, 0));
        Assert.True(r.Accept(HotkeyAction.EditMode, HotkeySource.Listener, 100));
        Assert.True(r.Accept(HotkeyAction.EditMode, HotkeySource.Listener, 200));
    }

    [Fact]
    public void Different_actions_are_never_merged()
    {
        var r = new HotkeyRouter();
        Assert.True(r.Accept(HotkeyAction.EditMode, HotkeySource.Listener, 0));
        Assert.True(r.Accept(HotkeyAction.Mute, HotkeySource.Registered, 1));
    }

    [Fact]
    public void Reports_further_apart_than_the_window_are_separate_presses()
    {
        var r = new HotkeyRouter();
        var gap = (long)HotkeyRouter.Window.TotalMilliseconds + 1;
        Assert.True(r.Accept(HotkeyAction.ThatWasWrong, HotkeySource.Listener, 0));
        Assert.True(r.Accept(HotkeyAction.ThatWasWrong, HotkeySource.Registered, gap));
    }

    [Fact]
    public void A_listener_report_that_arrives_late_pairs_by_its_event_time()
    {
        // App in front: WM_HOTKEY handled at once; the listener's report reaches the UI thread 900 ms later (its thread
        // was starved), but both carry the press's own time, so they are one press.
        var r = new HotkeyRouter();
        const long now = 5_000_000;
        var registered = HotkeyTime.FromMessageTime((uint)(now - 5), now);
        Assert.True(r.Accept(HotkeyAction.TrainingCapture, HotkeySource.Registered, registered));
        var listener = HotkeyTime.FromMessageTime((uint)(now - 10), now + 900);
        Assert.False(r.Accept(HotkeyAction.TrainingCapture, HotkeySource.Listener, listener));
    }
}

public class HotkeyTimeTests
{
    private static uint Low(long tick) => unchecked((uint)tick);

    [Fact]
    public void A_message_time_becomes_the_tick_count64_it_was_taken_at()
    {
        const long now = 0x7_0000_1000;
        Assert.Equal(now - 300, HotkeyTime.FromMessageTime(Low(now - 300), now));
        Assert.Equal(now, HotkeyTime.FromMessageTime(Low(now), now));
    }

    [Fact]
    public void A_message_time_just_before_the_32_bit_wrap_is_unwrapped()
    {
        const long now = 0x1_0000_0010; // GetTickCount wrapped 16 ms ago
        Assert.Equal(now - 0x20, HotkeyTime.FromMessageTime(0xFFFF_FFF0, now));
    }

    [Fact]
    public void A_time_from_the_future_or_far_in_the_past_is_taken_as_now()
    {
        const long now = 0x7_0000_1000;
        Assert.Equal(now, HotkeyTime.FromMessageTime(Low(now + 100), now)); // no message being handled (0 or junk)
        Assert.Equal(now, HotkeyTime.FromMessageTime(Low(now - 120_000), now));
    }
}

public class HotkeySettingsTests
{
    [Fact]
    public void Sanitize_canonicalises_and_replaces_invalid_or_missing_text_with_the_default()
    {
        var s = new Settings { EditModeHotkey = " alt+ctrl+f " , ThatWasWrongHotkey = "nonsense", MuteHotkey = null! };
        HotkeySettings.Sanitize(s);
        Assert.Equal("Ctrl+Alt+F", s.EditModeHotkey);
        Assert.Equal("Alt+Shift+W", s.ThatWasWrongHotkey);
        Assert.Equal("Alt+Shift+M", s.MuteHotkey);
    }

    [Fact]
    public void Sanitize_resets_all_three_when_two_share_a_combination()
    {
        var s = new Settings { EditModeHotkey = "Alt+Shift+W", MuteHotkey = "Ctrl+Shift+F2" };
        HotkeySettings.Sanitize(s);
        Assert.Equal(["Alt+Shift+E", "Alt+Shift+W", "Alt+Shift+M"], [s.EditModeHotkey, s.ThatWasWrongHotkey, s.MuteHotkey]);
    }

    [Fact]
    public void The_old_ctrl_defaults_move_to_alt_shift_when_loaded_and_other_choices_are_kept()
    {
        var s = new Settings
        {
            EditModeHotkey = "Ctrl+Alt+E", ThatWasWrongHotkey = "alt+ctrl+w", MuteHotkey = "Ctrl+Shift+F7", TrainingCaptureHotkey = "Ctrl+Alt+T",
        };
        var hub = new SettingsHub(s, _ => { });
        Assert.Equal(["Alt+Shift+E", "Alt+Shift+W", "Ctrl+Shift+F7", "Alt+Shift+T"],
            [hub.Live.EditModeHotkey, hub.Live.ThatWasWrongHotkey, hub.Live.MuteHotkey, hub.Live.TrainingCaptureHotkey]);
    }

    [Fact]
    public void Settings_validation_sanitises_hotkeys_too()
    {
        var s = new Settings { MuteHotkey = "M" };
        SettingsValidation.Sanitize(s);
        Assert.Equal("Alt+Shift+M", s.MuteHotkey);
    }

    [Fact]
    public void TryChange_sets_the_canonical_text()
    {
        var s = new Settings();
        Assert.Null(HotkeySettings.TryChange(s, HotkeyAction.Mute, "shift+ctrl+m"));
        Assert.Equal("Ctrl+Shift+M", s.MuteHotkey);
    }

    [Fact]
    public void TryChange_rejects_a_combination_another_action_uses_and_keeps_the_old_value()
    {
        var s = new Settings();
        var error = HotkeySettings.TryChange(s, HotkeyAction.Mute, "alt+shift+w");
        Assert.NotNull(error);
        Assert.Contains("that was wrong", error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Alt+Shift+M", s.MuteHotkey);
    }

    [Fact]
    public void TryChange_rejects_invalid_text_and_keeps_the_old_value()
    {
        var s = new Settings();
        var error = HotkeySettings.TryChange(s, HotkeyAction.EditMode, "E");
        Assert.NotNull(error);
        Assert.Equal("Alt+Shift+E", s.EditModeHotkey);
    }

    [Fact]
    public void Hotkeys_round_trip_through_settings_json_and_load_is_sanitised_by_the_hub()
    {
        var dir = Path.Combine(Path.GetTempPath(), "MiningAppTests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(dir, "settings.json"));
            store.Save(new Settings { EditModeHotkey = "Ctrl+Shift+F5", MuteHotkey = "E" });
            var hub = new SettingsHub(store.Load(), _ => { });
            Assert.Equal("Ctrl+Shift+F5", hub.Live.EditModeHotkey);
            Assert.Equal("Alt+Shift+M", hub.Live.MuteHotkey); // invalid on disk: back to the default
            Assert.Contains("\"editModeHotkey\": \"Ctrl+Shift+F5\"", File.ReadAllText(store.FilePath));
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Bindings_follow_the_settings()
    {
        var s = new Settings { ThatWasWrongHotkey = "Ctrl+Shift+F9" };
        var bindings = HotkeySettings.Bindings(s);
        Assert.Equal([HotkeyAction.EditMode, HotkeyAction.ThatWasWrong, HotkeyAction.Mute, HotkeyAction.TrainingCapture], bindings.Select(b => b.Action));
        Assert.Equal("Ctrl+Shift+F9", bindings[1].Text);
        Assert.Equal(HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, bindings[1].Combo.Modifiers);
    }
}

public class HotkeyViewModelTests
{
    private readonly Settings _settings = new();
    private readonly List<Settings> _saved = [];

    private MainViewModel Vm() => new(() => _settings, s => _saved.Add(s), OreCatalog.Default);

    [Fact]
    public void A_valid_hotkey_is_saved_canonical_and_announced()
    {
        var vm = Vm();
        var changed = 0;
        vm.HotkeysChanged += () => changed++;

        vm.MuteHotkeyText = "ctrl+shift+m";

        Assert.Equal("Ctrl+Shift+M", _settings.MuteHotkey);
        Assert.Equal("Ctrl+Shift+M", vm.MuteHotkeyText);
        Assert.Single(_saved);
        Assert.Equal(1, changed);
        Assert.Contains("Ctrl+Shift+M mute", vm.HotkeyHintText);
        Assert.Contains("Ctrl+Shift+M", vm.SoundsLabel);
    }

    [Theory]
    [InlineData("M")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Alt+Shift+E")] // edit overlay already uses it
    [InlineData("Ctrl+C")] // reserved: copy
    public void An_invalid_hotkey_keeps_the_old_value_and_says_why(string text)
    {
        var vm = Vm();
        var changed = 0;
        vm.HotkeysChanged += () => changed++;

        vm.MuteHotkeyText = text;

        Assert.Equal("Alt+Shift+M", _settings.MuteHotkey);
        Assert.Equal("Alt+Shift+M", vm.MuteHotkeyText);
        Assert.Empty(_saved);
        Assert.Equal(0, changed);
        Assert.Contains(vm.Notices, n => n.Contains("not changed"));
    }

    [Fact]
    public void The_same_combination_again_changes_nothing()
    {
        var vm = Vm();
        var changed = 0;
        vm.HotkeysChanged += () => changed++;
        vm.EditModeHotkeyText = "shift+alt+e";
        Assert.Equal(0, changed);
        Assert.Empty(_saved);
        Assert.Equal("Alt+Shift+E", vm.EditModeHotkeyText);
    }

    [Fact]
    public void Hotkey_warnings_are_replaced_not_appended()
    {
        var vm = Vm();
        vm.HotkeyWarnings = ["Hotkey Ctrl+Alt+M is not available"];
        Assert.Contains("Ctrl+Alt+M is not available", vm.WarningText);
        vm.HotkeyWarnings = [];
        Assert.DoesNotContain("Ctrl+Alt+M", vm.WarningText);
    }
}

/// <summary>The first default hotkeys (Ctrl+Alt+letter). The key tracker's tests press Ctrl and Alt, so they bind these explicitly.</summary>
internal static class OldKeys
{
    public static Settings CtrlAlt() => new()
    {
        EditModeHotkey = "Ctrl+Alt+E", ThatWasWrongHotkey = "Ctrl+Alt+W", MuteHotkey = "Ctrl+Alt+M", TrainingCaptureHotkey = "Ctrl+Alt+T",
    };
}
