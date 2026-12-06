using Mining.Core.Config;

namespace Mining.App.Services;

/// <summary>Hotkey modifiers; the values are RegisterHotKey's MOD_ flags.</summary>
[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Ctrl = 0x0002,
    Shift = 0x0004,
    Win = 0x0008,
}

/// <summary>A key combination such as Ctrl+Alt+E: modifiers plus one virtual-key code.</summary>
public readonly record struct HotkeyCombo(HotkeyModifiers Modifiers, uint VirtualKey)
{
    private static readonly (string Name, HotkeyModifiers Flag)[] ModifierNames =
    [
        ("Ctrl", HotkeyModifiers.Ctrl), ("Control", HotkeyModifiers.Ctrl),
        ("Alt", HotkeyModifiers.Alt),
        ("Shift", HotkeyModifiers.Shift),
        ("Win", HotkeyModifiers.Win), ("Windows", HotkeyModifiers.Win),
    ];

    private static readonly Dictionary<string, uint> KeysByName = BuildKeys(out CanonicalNames);
    private static readonly Dictionary<uint, string> CanonicalNames;

    private const string KeyHelp = "use A-Z, 0-9, F1-F24, NumPad0-NumPad9, Space, Tab, Enter, Backspace, Insert, Delete, "
        + "Home, End, PageUp, PageDown, Up, Down, Left, Right or Pause";

    /// <summary>Reads text such as "Ctrl+Alt+E" (any case and order, spaces allowed); false with a reason when it is not one.</summary>
    public static bool TryParse(string? text, out HotkeyCombo combo, out string error)
    {
        combo = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "the hotkey is empty";
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        uint key = 0;
        foreach (var raw in text.Split('+'))
        {
            var part = raw.Trim();
            if (part.Length == 0)
            {
                error = $"\"{text.Trim()}\" has an empty part (write it like Ctrl+Alt+E)";
                return false;
            }
            var modifier = ModifierNames.FirstOrDefault(m => string.Equals(m.Name, part, StringComparison.OrdinalIgnoreCase));
            if (modifier.Name is not null)
            {
                modifiers |= modifier.Flag;
                continue;
            }
            if (!KeysByName.TryGetValue(part, out var vk))
            {
                error = $"\"{part}\" is not a key name ({KeyHelp})";
                return false;
            }
            if (key != 0)
            {
                error = $"\"{text.Trim()}\" has more than one key (one key plus modifiers)";
                return false;
            }
            key = vk;
        }

        if (key == 0)
        {
            error = $"\"{text.Trim()}\" has no key (add one, like Ctrl+Alt+E)";
            return false;
        }
        // Shift alone would take a capital letter or symbol from every chat box.
        if ((modifiers & (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Win)) == 0)
        {
            error = $"\"{text.Trim()}\" needs at least one of Ctrl, Alt or Win (Shift alone is not enough)";
            return false;
        }
        var candidate = new HotkeyCombo(modifiers, key);
        if (ReservedUse(candidate) is { } use)
        {
            error = $"{candidate} is reserved ({use}); choose another combination";
            return false;
        }
        combo = candidate;
        error = "";
        return true;
    }

    private const HotkeyModifiers CtrlAlt = HotkeyModifiers.Ctrl | HotkeyModifiers.Alt;

    /// <summary>Combinations Windows or everyday programs already use; the hotkey would also trigger them (keys are never swallowed).</summary>
    private static readonly Dictionary<HotkeyCombo, string> Reserved = new()
    {
        [new(HotkeyModifiers.Ctrl, 'C')] = "copy",
        [new(HotkeyModifiers.Ctrl, 'V')] = "paste",
        [new(HotkeyModifiers.Ctrl, 'X')] = "cut",
        [new(HotkeyModifiers.Ctrl, 'Z')] = "undo",
        [new(HotkeyModifiers.Ctrl, 'Y')] = "redo",
        [new(HotkeyModifiers.Ctrl, 'A')] = "select all",
        [new(HotkeyModifiers.Ctrl, 'S')] = "save",
        [new(HotkeyModifiers.Alt, 0x73)] = "closes the window",
        [new(HotkeyModifiers.Alt, 0x09)] = "switches windows",
        [new(HotkeyModifiers.Ctrl, 0x1B)] = "opens Start",
        [new(HotkeyModifiers.Win, 'L')] = "locks the PC",
    };

    /// <summary>What a reserved combination already does, or null. Any Ctrl+Alt+Delete counts, whatever else is held.</summary>
    public static string? ReservedUse(HotkeyCombo combo)
    {
        if (combo.VirtualKey == 0x2E && (combo.Modifiers & CtrlAlt) == CtrlAlt)
            return "Windows security screen";
        return Reserved.TryGetValue(combo, out var use) ? use : null;
    }

    /// <summary>Canonical text: Ctrl, Alt, Shift, Win in that order, then the key.</summary>
    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Ctrl))
            parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt))
            parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift))
            parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win))
            parts.Add("Win");
        parts.Add(CanonicalNames.TryGetValue(VirtualKey, out var name) ? name : $"0x{VirtualKey:X2}");
        return string.Join("+", parts);
    }

    private static Dictionary<string, uint> BuildKeys(out Dictionary<uint, string> canonical)
    {
        var byName = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<uint, string>();
        canonical = names;
        void Add(uint vk, string name, params string[] aliases)
        {
            byName[name] = vk;
            names[vk] = name;
            foreach (var alias in aliases)
                byName[alias] = vk;
        }

        for (var c = 'A'; c <= 'Z'; c++)
            Add(c, c.ToString());
        for (var d = '0'; d <= '9'; d++)
            Add(d, d.ToString());
        for (uint f = 1; f <= 24; f++)
            Add(0x70 + f - 1, $"F{f}");
        for (uint n = 0; n <= 9; n++)
            Add(0x60 + n, $"NumPad{n}", $"Num{n}");
        Add(0x20, "Space");
        Add(0x09, "Tab");
        Add(0x0D, "Enter", "Return");
        Add(0x08, "Backspace");
        Add(0x2D, "Insert", "Ins");
        Add(0x2E, "Delete", "Del");
        Add(0x24, "Home");
        Add(0x23, "End");
        Add(0x21, "PageUp", "PgUp");
        Add(0x22, "PageDown", "PgDn");
        Add(0x26, "Up");
        Add(0x28, "Down");
        Add(0x25, "Left");
        Add(0x27, "Right");
        Add(0x13, "Pause");
        return byName;
    }
}

/// <summary>One action's key combination.</summary>
public sealed record HotkeyBinding(HotkeyAction Action, HotkeyCombo Combo)
{
    public string Text => Combo.ToString();
}

/// <summary>
/// Follows the keyboard from a sequence of key events (the raw-input listener's) and says when one of the
/// bindings was pressed: on the key's down event only, with exactly the binding's modifiers held
/// (like RegisterHotKey), never again while the key auto-repeats. Not thread-safe: use from one thread.
/// </summary>
public sealed class HotkeyKeyTracker
{
    private const uint VkShift = 0x10, VkControl = 0x11, VkMenu = 0x12;
    private const uint VkLShift = 0xA0, VkRShift = 0xA1, VkLControl = 0xA2, VkRControl = 0xA3, VkLMenu = 0xA4, VkRMenu = 0xA5;
    private const uint VkLWin = 0x5B, VkRWin = 0x5C;

    /// <summary>A modifier that went down at most this long before the hotkey key is trusted from the event order.</summary>
    public const uint TrustEventOrderMs = 1000;

    private readonly HashSet<uint> _heldModifiers = [];
    private readonly Dictionary<uint, uint> _downAt = []; // modifier -> its latest key-down event time, when known
    private readonly List<uint> _stale = new(4);
    private readonly Func<uint, bool>? _isKeyDown;
    private HotkeyBinding[] _bindings = [];
    private uint _lastDown; // the key that auto-repeats; 0 when none

    /// <param name="isKeyDown">
    /// Whether Windows says a key is down right now (GetAsyncKeyState in the app). Asked only when a key
    /// some binding uses goes down, for each modifier the tracker thinks is held; one that is not down
    /// had its key-up missed and is dropped before matching. Null trusts the events alone.
    /// </param>
    public HotkeyKeyTracker(Func<uint, bool>? isKeyDown = null) => _isKeyDown = isKeyDown;

    public void SetBindings(IEnumerable<HotkeyBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        _bindings = bindings.ToArray();
    }

    /// <summary>Forgets every held key (e.g. after the session was locked: key-ups went elsewhere).</summary>
    public void Reset()
    {
        _heldModifiers.Clear();
        _downAt.Clear();
        _lastDown = 0;
    }

    /// <summary>
    /// One key event. <paramref name="altDown"/> is the system's own Alt state for this event when known
    /// (a low-level hook's LLKHF_ALTDOWN flag; raw input has none and passes null); it corrects an Alt whose key-up was missed. Returns the action
    /// pressed, or null.
    /// </summary>
    /// <param name="timeMs">
    /// The event's own time (the message time, GetTickCount milliseconds, wrapping), when known. Modifiers that went
    /// down at most <see cref="TrustEventOrderMs"/> before a hotkey key are then trusted without the key-state check.
    /// </param>
    public HotkeyAction? OnKey(uint vk, bool down, bool? altDown = null, uint? timeMs = null)
    {
        if (altDown is bool alt)
        {
            if (!alt)
            {
                _heldModifiers.Remove(VkMenu);
                _heldModifiers.Remove(VkLMenu);
                _heldModifiers.Remove(VkRMenu);
                _downAt.Remove(VkLMenu);
                _downAt.Remove(VkRMenu);
            }
            else if (!_heldModifiers.Contains(VkMenu) && !_heldModifiers.Contains(VkLMenu) && !_heldModifiers.Contains(VkRMenu))
            {
                _heldModifiers.Add(VkMenu);
            }
        }

        if (ModifierOf(vk) != HotkeyModifiers.None)
        {
            if (down)
            {
                _heldModifiers.Add(vk);
                _lastDown = vk;
                if (timeMs is uint t)
                    _downAt[vk] = t; // an auto-repeat refreshes it: the key is still physically held
                else
                    _downAt.Remove(vk);
            }
            else
            {
                _heldModifiers.Remove(vk);
                _downAt.Remove(vk);
                if (vk is VkLMenu or VkRMenu)
                    _heldModifiers.Remove(VkMenu); // a generic Alt added from the flag
                if (_lastDown == vk)
                    _lastDown = 0;
            }
            return null;
        }

        if (!down)
        {
            if (_lastDown == vk)
                _lastDown = 0;
            return null;
        }
        if (_lastDown == vk)
            return null; // auto-repeat
        _lastDown = vk;

        var used = false;
        foreach (var binding in _bindings)
            used |= binding.Combo.VirtualKey == vk;
        if (!used)
            return null; // not a hotkey key: no key-state queries for ordinary typing
        VerifyHeldModifiers(timeMs);
        var modifiers = HeldModifiers();
        foreach (var binding in _bindings)
        {
            if (binding.Combo.VirtualKey == vk && binding.Combo.Modifiers == modifiers)
                return binding.Action;
        }
        return null;
    }

    /// <summary>
    /// Drops every modifier the tracker thinks is held but Windows says is up: its key-up was missed
    /// (released in an elevated window, or on the secure desktop after Ctrl+Alt+Del or Win+L). A modifier whose
    /// key-down event came shortly before the trigger key's is trusted without asking: raw input is read late (after a
    /// GC pause or under CPU load), when a quick chord may already be released, while a lost key-up leaves a modifier
    /// that went down seconds earlier.
    /// </summary>
    private void VerifyHeldModifiers(uint? triggerTimeMs)
    {
        if (_isKeyDown is null || _heldModifiers.Count == 0)
            return;
        _stale.Clear();
        foreach (var held in _heldModifiers)
        {
            if (Recent(held, triggerTimeMs))
                continue; // the event order says it is held; the key state now may be later than the event
            if (!_isKeyDown(held))
                _stale.Add(held);
        }
        foreach (var stale in _stale)
        {
            _heldModifiers.Remove(stale);
            _downAt.Remove(stale);
        }
    }

    /// <summary>Whether the modifier's own key-down came at most <see cref="TrustEventOrderMs"/> before the trigger key's (tick counts wrap).</summary>
    private bool Recent(uint modifier, uint? triggerTimeMs) =>
        triggerTimeMs is uint trigger && _downAt.TryGetValue(modifier, out var downAt) && unchecked(trigger - downAt) <= TrustEventOrderMs;

    private HotkeyModifiers HeldModifiers()
    {
        var m = HotkeyModifiers.None;
        foreach (var vk in _heldModifiers)
            m |= ModifierOf(vk);
        return m;
    }

    public static HotkeyModifiers ModifierOf(uint vk) => vk switch
    {
        VkControl or VkLControl or VkRControl => HotkeyModifiers.Ctrl,
        VkMenu or VkLMenu or VkRMenu => HotkeyModifiers.Alt,
        VkShift or VkLShift or VkRShift => HotkeyModifiers.Shift,
        VkLWin or VkRWin => HotkeyModifiers.Win,
        _ => HotkeyModifiers.None,
    };
}

/// <summary>Where a hotkey press was seen.</summary>
public enum HotkeySource
{
    /// <summary>RegisterHotKey's WM_HOTKEY (not delivered while the game reads the keyboard itself).</summary>
    Registered,

    /// <summary>The raw-input keyboard listener (works while the game has focus).</summary>
    Listener,
}

/// <summary>
/// Makes one key press run its action once when both paths report it. Each report that runs waits,
/// unpaired, for up to <see cref="Window"/>; a report from the other path for the same action pairs
/// with the oldest waiting one and is dropped. So each press is paired with one report from each path,
/// in order, even when the UI thread stalls and the reports arrive as listener, listener, registered,
/// registered. Reports from one path are never merged with each other, so quick repeated presses all run.
/// </summary>
public sealed class HotkeyRouter
{
    public static readonly TimeSpan Window = TimeSpan.FromMilliseconds(400);

    private readonly Dictionary<(HotkeyAction, HotkeySource), Queue<long>> _unpaired = [];

    /// <param name="nowMs">
    /// The press's own time in milliseconds on Environment.TickCount64's clock (<see cref="HotkeyTime"/>), not when the
    /// report arrived: a listener report that reaches the UI thread late still pairs with its WM_HOTKEY.
    /// </param>
    /// <returns>True when the action should run.</returns>
    public bool Accept(HotkeyAction action, HotkeySource source, long nowMs)
    {
        var other = source == HotkeySource.Listener ? HotkeySource.Registered : HotkeySource.Listener;
        var waiting = Waiting(action, other, nowMs);
        if (waiting.Count > 0)
        {
            waiting.Dequeue();
            return false;
        }
        Waiting(action, source, nowMs).Enqueue(nowMs);
        return true;
    }

    /// <summary>The unpaired reports of one path, without those older than the window.</summary>
    private Queue<long> Waiting(HotkeyAction action, HotkeySource source, long nowMs)
    {
        if (!_unpaired.TryGetValue((action, source), out var queue))
            _unpaired[(action, source)] = queue = new Queue<long>();
        while (queue.Count > 0 && Math.Abs(nowMs - queue.Peek()) > Window.TotalMilliseconds)
            queue.Dequeue();
        return queue;
    }
}

/// <summary>
/// The time of a hotkey press for <see cref="HotkeyRouter"/>: the message's own time (GetMessageTime, the 32-bit
/// GetTickCount clock) on Environment.TickCount64's clock. Both paths report the press's time rather than when the UI
/// thread got to their report, so a listener report that arrives late still pairs with the press's WM_HOTKEY.
/// </summary>
public static class HotkeyTime
{
    /// <summary>A message time older than this (or from the future: no message being handled) is taken as now.</summary>
    public const long MaxAgeMs = 60_000;

    /// <summary>The message time as a TickCount64 value, unwrapped against <paramref name="nowMs"/> (Environment.TickCount64).</summary>
    public static long FromMessageTime(uint messageTime, long nowMs)
    {
        var age = unchecked((uint)nowMs - messageTime); // GetTickCount is TickCount64's low 32 bits
        return age <= MaxAgeMs ? nowMs - age : nowMs;
    }
}

/// <summary>The hotkeys in <see cref="Settings"/>: defaults, labels, checking and changing.</summary>
public static class HotkeySettings
{
    public static IReadOnlyList<HotkeyAction> Actions { get; } = [HotkeyAction.EditMode, HotkeyAction.ThatWasWrong, HotkeyAction.Mute, HotkeyAction.TrainingCapture];

    /// <summary>Where the training-capture hotkey moves when another action already holds it (first free one).</summary>
    public static IReadOnlyList<string> TrainingFallbacks { get; } = [Settings.DefaultTrainingCaptureHotkey, "Alt+Shift+F8", "Alt+Shift+F9"];

    private static readonly (HotkeyAction Action, string Old)[] OldDefaults =
    [
        (HotkeyAction.EditMode, "Ctrl+Alt+E"), (HotkeyAction.ThatWasWrong, "Ctrl+Alt+W"),
        (HotkeyAction.Mute, "Ctrl+Alt+M"), (HotkeyAction.TrainingCapture, "Ctrl+Alt+T"),
    ];

    /// <summary>
    /// The first defaults used Ctrl, which makes a ship go down while it is held in the game. A hotkey still on one of those old
    /// defaults moves to the new default (Alt+Shift+letter), once, when the settings are loaded; any other choice is kept.
    /// </summary>
    public static void MoveOldDefaults(Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        foreach (var (action, old) in OldDefaults)
        {
            if (HotkeyCombo.TryParse(Get(s, action), out var combo, out _) && combo == Parse(old))
                Set(s, action, Default(action));
        }
    }

    public static string Default(HotkeyAction action) => action switch
    {
        HotkeyAction.EditMode => Settings.DefaultEditModeHotkey,
        HotkeyAction.ThatWasWrong => Settings.DefaultThatWasWrongHotkey,
        HotkeyAction.Mute => Settings.DefaultMuteHotkey,
        HotkeyAction.TrainingCapture => Settings.DefaultTrainingCaptureHotkey,
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    /// <summary>How the app window names the action, lower case.</summary>
    public static string Label(HotkeyAction action) => action switch
    {
        HotkeyAction.EditMode => "edit overlay",
        HotkeyAction.ThatWasWrong => "that was wrong",
        HotkeyAction.Mute => "mute",
        HotkeyAction.TrainingCapture => "training capture",
        _ => action.ToString(),
    };

    public static string Get(Settings s, HotkeyAction action)
    {
        ArgumentNullException.ThrowIfNull(s);
        return action switch
        {
            HotkeyAction.EditMode => s.EditModeHotkey,
            HotkeyAction.ThatWasWrong => s.ThatWasWrongHotkey,
            HotkeyAction.Mute => s.MuteHotkey,
            HotkeyAction.TrainingCapture => s.TrainingCaptureHotkey,
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
    }

    private static void Set(Settings s, HotkeyAction action, string text)
    {
        switch (action)
        {
            case HotkeyAction.EditMode:
                s.EditModeHotkey = text;
                break;
            case HotkeyAction.ThatWasWrong:
                s.ThatWasWrongHotkey = text;
                break;
            case HotkeyAction.Mute:
                s.MuteHotkey = text;
                break;
            case HotkeyAction.TrainingCapture:
                s.TrainingCaptureHotkey = text;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }
    }

    /// <summary>The configured combination, or the default when the text does not parse.</summary>
    public static HotkeyCombo ComboFor(Settings s, HotkeyAction action) =>
        HotkeyCombo.TryParse(Get(s, action), out var combo, out _) ? combo : Parse(Default(action));

    /// <summary>Every action with its combination, in <see cref="Actions"/> order.</summary>
    public static IReadOnlyList<HotkeyBinding> Bindings(Settings s) =>
        Actions.Select(a => new HotkeyBinding(a, ComboFor(s, a))).ToList();

    /// <summary>
    /// Rewrites each hotkey in canonical form; one that is missing or does not parse becomes its default,
    /// and if two actions then share a combination all of them go back to the defaults. The training-capture hotkey
    /// came later: when it clashes with one of the others (a settings file where, say, mute is Ctrl+Alt+T), it alone
    /// moves to the first free of <see cref="TrainingFallbacks"/>, so the user's older choices are kept.
    /// </summary>
    public static void Sanitize(Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        foreach (var action in Actions)
        {
            var text = HotkeyCombo.TryParse(Get(s, action), out var combo, out _) ? combo.ToString() : Default(action);
            Set(s, action, text);
        }
        var others = Actions.Where(a => a != HotkeyAction.TrainingCapture).Select(a => ComboFor(s, a)).ToHashSet();
        if (others.Contains(ComboFor(s, HotkeyAction.TrainingCapture))
            && TrainingFallbacks.FirstOrDefault(t => !others.Contains(Parse(t))) is { } free)
            Set(s, HotkeyAction.TrainingCapture, free);
        var combos = Actions.Select(a => ComboFor(s, a)).ToList();
        if (combos.Distinct().Count() != combos.Count)
        {
            foreach (var action in Actions)
                Set(s, action, Default(action));
        }
    }

    /// <summary>
    /// Sets one hotkey from what was typed. Returns null on success (the canonical text is stored), else
    /// why it was refused (nothing changes): not a combination, or another action already uses it.
    /// </summary>
    public static string? TryChange(Settings s, HotkeyAction action, string? text)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (!HotkeyCombo.TryParse(text, out var combo, out var error))
            return error;
        foreach (var other in Actions)
        {
            if (other != action && ComboFor(s, other) == combo)
                return $"{combo} is already the {Label(other)} hotkey";
        }
        Set(s, action, combo.ToString());
        return null;
    }

    /// <summary>The app window's one-line summary.</summary>
    public static string HintText(Settings s) =>
        $"Hotkeys: {ComboFor(s, HotkeyAction.EditMode)} edit overlay, {ComboFor(s, HotkeyAction.ThatWasWrong)} that was wrong (saves the frame), "
        + $"{ComboFor(s, HotkeyAction.Mute)} mute, {ComboFor(s, HotkeyAction.TrainingCapture)} training capture.";

    private static HotkeyCombo Parse(string text) =>
        HotkeyCombo.TryParse(text, out var combo, out var error) ? combo : throw new FormatException(error);
}
