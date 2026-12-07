using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mining.App.Overlay.Views;
using Mining.App.Services;
using Mining.Core.Config;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Capture;
using Frame = Mining.Core.Pipeline.Frame;

namespace Mining.App.Overlay;

/// <summary>
/// What the overlay needs besides the state: the size of the frame the state was read from, its UI
/// scale (UI height / 2160), where the game window is (live capture only; null in replay), and the
/// frame itself when it is known to belong to the state (for the debug backdrop), and the ship HUD colour
/// for resource tags (opaque; null = the default).
/// </summary>
public sealed record OverlayFrameInfo(int FrameWidth, int FrameHeight, double UiScale, GameWindowInfo? Window, Frame? Frame, Color? Hud = null);

/// <summary>
/// The overlay. Live: a borderless, transparent, topmost, click-through window (WS_EX_TRANSPARENT |
/// WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW) that never takes focus, covers the game
/// window's monitor and is placed from <see cref="GameWindowInfo"/> on every update (frame pixels +
/// the game's screen origin, minus the monitor origin, divided by the monitor's DPI scale), so it
/// follows the game to another monitor, size or resolution. It is hidden unless the status is Active.
/// Debug (replay only): a normal window showing the replayed frame under the same drawing; it can
/// save one composite PNG per distinct frame. Every mode excludes the window from screen capture so
/// our own capture never reads the overlay.
/// Edit mode (<see cref="AttachEditMode"/>): the window drops WS_EX_TRANSPARENT (it keeps
/// WS_EX_NOACTIVATE, so it only takes focus when clicked), dims the screen, and draws every element
/// on sample content with an outline and its name; drag moves an element, the wheel scales it,
/// right-click resets it, Esc or the hotkey saves and leaves. It stays visible whatever the status.
/// Layouts are saved per <see cref="MonitorKey"/>.
/// </summary>
public partial class OverlayWindow : Window
{
    public const int MaxShots = 40;

    /// <summary>
    /// Which reading of a frame is saved as its shot (see <see cref="CountForShot"/>). Replay holds each
    /// screenshot for two reads (<see cref="ReplayFrameSource.DefaultHold"/>), so the 4th sighting is the
    /// second, agreeing read of the second pass: values show, and the scale has settled.
    /// </summary>
    public const int ShotOnSighting = 2 * ReplayFrameSource.DefaultHold;

    /// <summary>Scale change per mouse-wheel notch in edit mode.</summary>
    public const double WheelStep = 1.1;

    private const string DebugDevice = "debug";
    private const string DoneTag = "done";

    private readonly bool _debug;
    private readonly string? _shotsFolder;
    private readonly Dictionary<string, int> _shotSightings = [];
    private readonly Dictionary<string, int> _shotOrder = [];
    private nint _hwnd;
    private Frame? _backdropFrame;
    private int _shotCount;

    // Holds a missed far tag or panel group for a moment (AnchorStabilizer.PresenceGrace; live and debug, never the
    // edit sample). Reset when the overlay hides or edit mode toggles.
    private readonly AnchorStabilizer _anchors = new(() => DateTime.UtcNow);
    private string? _anchorsFrame; // debug only: the replayed screenshot the held elements belong to

    // Where the scan-panel group and the far-tag pop-up are drawn, per monitor: pinned once, moved only in edit
    // mode. Saved through the edit mode's settings once attached (live); debug replay keeps pins per screenshot, never saved.
    private PanelPinner _pins = new(null);
    private FarTagPinner _tagPins = new(null);

    // The last far tag and scan panel really read (live or replay), with their frame size: edit mode draws its sample there.
    // Kept for the session (never reset), so edit mode entered with no HUD on screen still shows where it last was.
    private readonly HudAnchorMemory _seen = new();

    // Edit mode.
    private EditMode? _edit;
    private Func<Settings>? _settings;
    private OverlayState? _lastState;
    private OverlayFrameInfo? _lastInfo;
    // Live edit mode: what was on screen when it began (the last read's frame and panel place, and how far the follower had the
    // group shown off its drawn place), so the sample is laid on a still panel instead of one swaying with the HUD.
    private FrozenView? _frozen;
    private Frame? _frozenShown;

    private sealed record FrozenView(Frame? Frame, PixelRect? Panel, (double X, double Y) Shown);
    private PixelRect? _lastMonitor;
    private string? _lastDevice;
    private string? _editSignature;
    private double _editDpi = 1.0;
    private double _editUi = 1.0;
    private readonly Dictionary<string, List<FrameworkElement>> _editVisuals = [];
    private DragState? _drag;
    private PanelFollower? _follower;
    private double _renderDpi = 1.0;
    private readonly EditFailsafe _failsafe = new(() => DateTime.UtcNow);
    private DispatcherTimer? _failsafeTimer;
    private nint _returnFocus;

    private DispatcherTimer CreateFailsafeTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += OnFailsafeTick;
        return timer;
    }

    private sealed record DragState(string Element, Point Start, ElementLayout Layout, List<(FrameworkElement View, double Left, double Top)> Visuals)
    {
        public int Dx { get; set; }
        public int Dy { get; set; }

        /// <summary>Timing, for drag-timing.txt: time since the press, the gaps between mouse moves, and reads drawn meanwhile.</summary>
        public System.Diagnostics.Stopwatch Clock { get; } = System.Diagnostics.Stopwatch.StartNew();
        public List<double> Gaps { get; } = [];
        public double LastMs { get; set; }
        public List<double> FrameGaps { get; } = [];
        public double LastFrameMs { get; set; }
        public int Updates { get; set; }
    }

    /// <summary>One line per few seconds of the panel group following the game's panel (see <see cref="PanelFollower.FollowLine"/>).</summary>
    public event Action<string>? FollowTimed;

    /// <summary>True when a drag starts, false when it ends (the host pauses reading meanwhile).</summary>
    public event Action<bool>? DraggingChanged;

    /// <summary>One line per finished drag: how smoothly mouse moves arrived (see <see cref="DragTimingLine"/>).</summary>
    public event Action<string>? DragTimed;

    /// <summary>
    /// A drag's timing as one line: its length, the number of mouse moves and the median, 90th-percentile and largest gap between
    /// them (the first gap, from the press, left out), the same for the frames drawn, the reads drawn during it and the reader's
    /// status. Late moves with steady frames mean the input arrives late; late frames mean drawing itself is starved.
    /// </summary>
    public static string DragTimingLine(DateTime at, string element, double totalMs, IReadOnlyList<double> gaps, int updates, string status,
        IReadOnlyList<double>? frameGaps = null)
    {
        ArgumentNullException.ThrowIfNull(gaps);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        static string Spread(IReadOnlyList<double> all, System.Globalization.CultureInfo inv)
        {
            var sorted = all.Skip(1).Order().ToList();
            string P(double q) => sorted.Count == 0 ? "-" : sorted[(int)Math.Round(q * (sorted.Count - 1))].ToString("0.0", inv);
            return $"median {P(0.5)} p90 {P(0.9)} max {P(1)}";
        }
        var frames = frameGaps is null ? "" : $", {frameGaps.Count} frames, frame gap ms {Spread(frameGaps, inv)}";
        return $"{at.ToString("yyyy-MM-dd HH:mm:ss", inv)} {element}: {totalMs.ToString("0", inv)} ms, {gaps.Count} moves, "
            + $"gap ms {Spread(gaps, inv)}{frames}, reads drawn {updates}, reader {status}";
    }

    public OverlayWindow(bool debug = false, string? shotsFolder = null)
    {
        InitializeComponent();
        _debug = debug;
        _shotsFolder = debug ? shotsFolder : null;
        if (debug)
        {
            AllowsTransparency = false;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            Background = new SolidColorBrush(Color.FromRgb(0x0D, 0x1B, 0x26));
            Topmost = false;
            ShowInTaskbar = true;
            ShowActivated = true;
            Focusable = true;
            Title = "Mining Overlay (overlay debug)";
            Width = 1600;
            Height = 940;
            Root.Children.Remove(Dim);
            Root.Children.Remove(Scene);
            Stage.Children.Add(Dim);
            Stage.Children.Add(Scene);
            DebugBox.Visibility = Visibility.Visible;
        }
        else
        {
            Left = 0;
            Top = 0;
            Width = 1;
            Height = 1;
        }
        PreviewKeyDown += OnPreviewKeyDown;
        // A click anywhere on the dimmed screen focuses the overlay, so Esc works.
        Dim.MouseLeftButtonDown += (_, e) =>
        {
            if (_edit is not { Active: true })
                return;
            TakeFocus();
            _failsafe.Touch();
            e.Handled = true;
        };
    }

    /// <summary>Edit-mode messages for the app window (e.g. it left by itself).</summary>
    public event Action<string>? EditNotice;

    /// <summary>A problem worth a reader warning (e.g. capture exclusion unsupported on this Windows).</summary>
    public event Action<string>? Warning;

    public bool IsDebug => _debug;

    /// <summary>The PNGs written in debug mode, for the caller to report.</summary>
    public event Action<string>? ShotSaved;

    /// <summary>The edit mode attached by <see cref="AttachEditMode"/>, or null.</summary>
    public EditMode? Edit => _edit;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        if (!_debug)
        {
            var transparent = _edit is { Active: true } ? 0 : OverlayNative.WS_EX_TRANSPARENT;
            OverlayNative.AddExStyle(_hwnd, transparent | OverlayNative.WS_EX_LAYERED
                | OverlayNative.WS_EX_NOACTIVATE | OverlayNative.WS_EX_TOOLWINDOW);
        }

        try
        {
            if (!OverlayNative.SetWindowDisplayAffinity(_hwnd, OverlayNative.WDA_EXCLUDEFROMCAPTURE))
            {
                Warn($"Overlay could not be excluded from screen capture (Windows error {Marshal.GetLastWin32Error()}; needs Windows 10 2004 or later): "
                    + "the reader may see the overlay's own tags");
            }
        }
        catch (Exception ex)
        {
            Warn($"Overlay could not be excluded from screen capture ({ex.Message}): the reader may see the overlay's own tags");
        }
    }

    /// <summary>
    /// Creates the edit mode for this overlay: it reads and saves the layout through
    /// <paramref name="get"/> and <paramref name="save"/>, for the monitor the overlay is on.
    /// </summary>
    public EditMode AttachEditMode(Func<Settings> get, Action<Settings> save)
    {
        ArgumentNullException.ThrowIfNull(get);
        ArgumentNullException.ThrowIfNull(save);
        _settings = get;
        _edit = new EditMode(get, save, InitialMonitorKey());
        _edit.ActiveChanged += OnEditChanged;
        _pins = new PanelPinner(_debug ? null : save);
        _pins.SaveFailed += Warn;
        _tagPins = new FarTagPinner(_debug ? null : save);
        _tagPins.SaveFailed += Warn;
        return _edit;
    }

    /// <summary>Enters or leaves edit mode (the Alt+Shift+E hotkey); does nothing without <see cref="AttachEditMode"/>.</summary>
    public void ToggleEdit() => _edit?.Toggle();

    /// <summary>Redraws for one reading. Call on the UI thread.</summary>
    public void Update(OverlayState state, Settings settings, OverlayFrameInfo info)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(info);
        _lastState = state;
        _lastInfo = info;
        if (_drag is { } dragging)
            dragging.Updates++;

        if (_debug)
        {
            UpdateDebug(state, settings, info);
            return;
        }

        if (_edit is { Active: true })
        {
            _failsafe.Game(info.Window is not null); // game closed or minimised: edit mode leaves after a few seconds
            UpdateEditLive(settings, info, force: false);
            return;
        }

        if (state.Status != EngineStatus.Active || info.Window is not { } game || info.FrameWidth <= 0 || info.FrameHeight <= 0)
        {
            _anchors.Reset(); // hidden: nothing is held for when it shows again
            HideOverlay();
            return;
        }

        var (monitor, key) = MonitorOf(game);
        if (!IsVisible)
            Show();
        CoverMonitor(monitor);

        _seen.Remember(state, info.FrameWidth, info.FrameHeight);
        var offset = (game.ScreenRect.X - monitor.X, game.ScreenRect.Y - monitor.Y);
        var pin = _pins.Update(state, settings, key, info.FrameWidth, info.FrameHeight);
        var tagPin = _tagPins.Update(state, settings, key, info.FrameWidth, info.FrameHeight);
        Render(OverlayPlanner.Plan(state, settings, info.FrameWidth, info.FrameHeight, info.Hud, _anchors, pin, tagPin), settings, key, offset,
            game.DpiScale, info.UiScale);
        if (_follower is { } follower)
        {
            // Between reads the panel group follows the game's panel every display frame (PanelFollower).
            var reading = state.Panel?.Reading;
            var held = reading is null ? (0, 0) : _pins.Unapplied(settings, key, reading.Bounds, info.FrameWidth, info.FrameHeight);
            follower.Restart(settings.FollowPanelDrift, reading, info.Frame, held);
        }
    }

    /// <summary>
    /// Lets the panel group follow the game's panel every display frame: <paramref name="capture"/> copies a piece of the
    /// game's client area (client pixels) from the screen. Live only.
    /// </summary>
    public void AttachFollower(Func<PixelRect, Frame?> capture)
    {
        ArgumentNullException.ThrowIfNull(capture);
        if (_debug)
            return;
        _follower = new PanelFollower(capture, SetPanelShift, action => Dispatcher.BeginInvoke(action, DispatcherPriority.Render))
        {
            Report = line => FollowTimed?.Invoke(line),
        };
        CompositionTarget.Rendering += (_, _) =>
        {
            if (_follower is { Active: true } f && _edit is not { Active: true })
                f.Tick();
        };
    }

    /// <summary>Moves the panel layer by a shift in frame pixels (UI thread).</summary>
    private void SetPanelShift(double dx, double dy)
    {
        PanelShift.X = dx / _renderDpi;
        PanelShift.Y = dy / _renderDpi;
    }

    /// <summary>The game's monitor (physical pixels) and its layout key; remembered for edit mode without a game.</summary>
    private (PixelRect Monitor, string Key) MonitorOf(GameWindowInfo game)
    {
        var (monitor, device) = OverlayNative.MonitorFor(game.ScreenRect) ?? (game.ScreenRect, game.MonitorDeviceName);
        if (!string.IsNullOrEmpty(game.MonitorDeviceName))
            device = game.MonitorDeviceName;
        _lastMonitor = monitor;
        _lastDevice = device;
        var key = MonitorKey.For(device, monitor.Width, monitor.Height);
        if (_edit is not null)
            _edit.Monitor = key; // the game moved to another monitor: edit that monitor's layout
        return (monitor, key);
    }

    private string InitialMonitorKey()
    {
        if (_debug)
            return MonitorKey.For(DebugDevice, 0, 0);
        if (OverlayNative.MonitorFor(new PixelRect(0, 0, 1, 1)) is { } primary)
            return MonitorKey.For(primary.Device, primary.Bounds.Width, primary.Bounds.Height);
        return MonitorKey.For(MonitorKey.UnknownDevice, 0, 0);
    }

    private void HideOverlay()
    {
        _follower?.Stop();
        Scene.Children.Clear();
        PanelLayer.Children.Clear();
        if (IsVisible)
            Hide();
    }

    /// <summary>Moves the window over the whole monitor (physical pixels) when it is not there already, without activating it.</summary>
    private void CoverMonitor(PixelRect monitor)
    {
        if (_hwnd == 0)
            return;
        if (OverlayNative.GetWindowRect(_hwnd, out var r) && r.Left == monitor.X && r.Top == monitor.Y
            && r.Right - r.Left == monitor.Width && r.Bottom - r.Top == monitor.Height)
            return;
        OverlayNative.SetWindowPos(_hwnd, OverlayNative.HWND_TOPMOST, monitor.X, monitor.Y, monitor.Width, monitor.Height,
            OverlayNative.SWP_NOACTIVATE | OverlayNative.SWP_NOOWNERZORDER);
    }

    private void UpdateDebug(OverlayState state, Settings settings, OverlayFrameInfo info)
    {
        if (_edit is { Active: true })
            return; // the backdrop and the edit drawing stay put while editing

        if (info.Frame is { } frame && !ReferenceEquals(frame, _backdropFrame))
        {
            var bitmap = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null, frame.Bgra, frame.Width * 4);
            bitmap.Freeze();
            Backdrop.Source = bitmap;
            Stage.Width = frame.Width;
            Stage.Height = frame.Height;
            _backdropFrame = frame;
        }

        // Replay jumps between unrelated screenshots: nothing is held from one into the next (live frames are continuous).
        if (info.Frame is { } replayed && ContentKey(replayed) is var content && content != _anchorsFrame)
        {
            _anchors.Reset();
            _pins.ForgetAll(); // another screenshot may be another ship's HUD
            _tagPins.ForgetAll();
            _anchorsFrame = content;
        }
        _seen.Remember(state, info.FrameWidth, info.FrameHeight);
        var key = MonitorKey.For(DebugDevice, info.FrameWidth, info.FrameHeight);
        if (_edit is not null)
            _edit.Monitor = key;
        var pin = _pins.Update(state, settings, key, info.FrameWidth, info.FrameHeight);
        var tagPin = _tagPins.Update(state, settings, key, info.FrameWidth, info.FrameHeight);
        var items = OverlayPlanner.Plan(state, settings, info.FrameWidth, info.FrameHeight, info.Hud, _anchors, pin, tagPin);
        Render(items, settings, key, (0, 0), 1.0, info.UiScale);
        Title = $"Mining Overlay (overlay debug): {state.Status}, {items.Count} items, frame {info.FrameWidth}x{info.FrameHeight}, UI scale {info.UiScale:0.###}";

        if (_shotsFolder is not null && info.Frame is { } shotFrame)
            CountForShot(shotFrame, state.Status, items.Count);
    }

    /// <summary>
    /// Saves a frame on its <see cref="ShotOnSighting"/>-th reading, not its first: the ping reader's
    /// scale tracking settles over the first few frames, so a later reading is the representative one,
    /// and a held screenshot's first read of a pass only shows "Reading…" (it waits for an agreeing read).
    /// </summary>
    private void CountForShot(Frame frame, EngineStatus status, int itemCount)
    {
        var key = ContentKey(frame);
        if (!_shotSightings.TryGetValue(key, out var seen))
            _shotOrder[key] = _shotOrder.Count + 1;
        _shotSightings[key] = ++seen;
        if (seen == ShotOnSighting)
            QueueShot(frame, _shotOrder[key], status, itemCount);
    }

    private void Render(IReadOnlyList<OverlayItem> items, Settings settings, string layoutKey, (int X, int Y) offset, double dpi, double ui,
        bool edit = false)
    {
        Scene.Children.Clear();
        PanelLayer.Children.Clear();
        _editVisuals.Clear();
        Scene.Opacity = double.IsFinite(settings.OverlayOpacity)
            ? Math.Clamp(settings.OverlayOpacity, Settings.MinOpacity, Settings.MaxOpacity)
            : Settings.MaxOpacity;
        if (edit)
            Scene.Opacity = 1.0; // the outlines and names must read clearly
        PanelLayer.Opacity = Scene.Opacity;
        _renderDpi = double.IsFinite(dpi) && dpi > 0 ? dpi : 1.0;
        // The panel group goes on its own layer, which PanelFollower moves every display frame; in edit mode and debug it
        // stays with the rest (the outlines are drawn round it there).
        var panelLayer = edit || _debug ? Scene : PanelLayer;

        PixelRect Shift(PixelRect r) => new(r.X + offset.X, r.Y + offset.Y, r.Width, r.Height);
        var bounds = new Dictionary<string, Rect>();

        // Row notes are stacked: each clears the one above, so notes scaled up past the row spacing do not overlap.
        var notesBottom = double.NegativeInfinity;

        Rect Place(FrameworkElement view, PixelRect anchor, string element, Placement placement)
        {
            var rect = Add(element == OverlayElements.FarTag ? Scene : panelLayer, view, Shift(anchor), settings.LayoutFor(layoutKey, element), placement, dpi, ui);
            if (element == OverlayElements.CloseNotes)
            {
                var top = OverlayMath.ClearOfPrevious(rect.Y, notesBottom);
                if (top != rect.Y)
                {
                    Canvas.SetTop(view, top);
                    rect = new Rect(rect.X, top, rect.Width, rect.Height);
                }
                notesBottom = rect.Bottom + rect.Height * OverlayMath.NoteStackGap;
            }
            if (edit)
            {
                bounds[element] = bounds.TryGetValue(element, out var b) ? Rect.Union(b, rect) : rect;
                if (!_editVisuals.TryGetValue(element, out var list))
                    _editVisuals[element] = list = [];
                list.Add(view);
            }
            return rect;
        }

        // The quality washes sit under everything else.
        foreach (var highlight in items.OfType<QualityHighlightItem>())
            AddHighlight(panelLayer, Shift(highlight.Rect), dpi, ui);

        Rect? topLine = null; // where the TOP line was placed this pass: the break pill sits under it
        foreach (var item in items)
        {
            switch (item)
            {
                case FarTagItem tag:
                    var tagView = new FarTagView();
                    tagView.Show(tag.Style, tag.Raw);
                    Place(tagView, tag.Anchor, OverlayElements.FarTag, Placement.CenteredAbove);
                    break;
                case NoteItem note:
                    var noteView = new CloseNotesView();
                    noteView.Show(note.Scu, note.Value, note.Inert, note.Hit);
                    Place(noteView, note.Anchor, OverlayElements.CloseNotes, Placement.RightOfRows);
                    break;
                case TopLineItem top:
                    var topView = new TopLineView();
                    topView.Show(top.Ore, top.Scu, top.Quality, top.Hud);
                    topLine = Place(topView, top.Anchor, OverlayElements.TopLine, Placement.BelowAnchor);
                    break;
                case BreakPillItem breakPill:
                    var breakView = new BreakPillView();
                    breakView.Show(breakPill.Text, breakPill.Level, breakPill.Hold);
                    if (topLine is { } under)
                    {
                        // Under the TOP line by default: the pill's anchor is the TOP line's bottom edge, in frame pixels
                        // (Place adds the game's offset back, so it comes out off by nothing).
                        var d = double.IsFinite(dpi) && dpi > 0 ? dpi : 1.0;
                        Place(breakView, new PixelRect((int)Math.Round(under.X * d) - offset.X, (int)Math.Round(under.Bottom * d) - offset.Y, 1, 1),
                            OverlayElements.BreakPill, Placement.BelowAnchor);
                    }
                    else
                        Place(breakView, breakPill.Anchor, OverlayElements.BreakPill, Placement.BelowAnchor);
                    break;
                case PanelNoteItem panelNote:
                    // Beside the panel, where the row notes go when the panel reads: it shares their layout.
                    var unreadView = new PanelNoteView();
                    unreadView.Show(panelNote.Text);
                    Place(unreadView, panelNote.Anchor, OverlayElements.CloseNotes, Placement.RightOfRows);
                    break;
            }
        }

        if (edit)
            AddEditDecorations(bounds, settings, layoutKey, dpi, ui);
    }

    /// <summary>Places a view; returns where it is drawn (scene units).</summary>
    private static Rect Add(Canvas target, FrameworkElement view, PixelRect anchor, ElementLayout layout, Placement placement, double dpi, double ui)
    {
        view.IsHitTestVisible = false;
        target.Children.Add(view);
        view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var (x, y, scale) = OverlayMath.Place(anchor, layout, dpi, view.DesiredSize, placement, ui);
        view.RenderTransform = new ScaleTransform(scale, scale);
        Canvas.SetLeft(view, x);
        Canvas.SetTop(view, y);
        return new Rect(x, y, view.DesiredSize.Width * scale, view.DesiredSize.Height * scale);
    }

    /// <summary>The gold wash with rounded gold ends round a quality figure; drawn on the game's figure, so no layout offset.</summary>
    private static void AddHighlight(Canvas target, PixelRect rect, double dpi, double ui)
    {
        var d = double.IsFinite(dpi) && dpi > 0 ? dpi : 1.0;
        var u = double.IsFinite(ui) && ui > 0 ? ui : 1.0;
        var edge = HudSizes.HighlightEdge * u / d;
        var wash = new Border
        {
            Width = rect.Width / d,
            Height = rect.Height / d,
            Background = OverlayPalette.Brush(OverlayPalette.GoldWash),
            BorderBrush = OverlayPalette.Brush(OverlayPalette.Gold),
            BorderThickness = new Thickness(edge, 0, edge, 0),
            CornerRadius = new CornerRadius(HudSizes.HighlightCornerRadius * u / d),
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(wash, rect.X / d);
        Canvas.SetTop(wash, rect.Y / d);
        target.Children.Add(wash);
    }

    // ------------------------------------------------------------------ edit mode

    private static readonly Brush OutlineBrush = OverlayPalette.Brush(OverlayPalette.Rgba(255, 255, 255, .85));
    private static readonly Brush LabelBack = OverlayPalette.Brush(OverlayPalette.Rgba(13, 27, 38, .85));
    private static readonly Brush LabelText = OverlayPalette.Brush(OverlayPalette.PanelText);

    /// <summary>Takes focus after a click on the overlay (so Esc reaches it), remembering the window to give it back to.</summary>
    private void TakeFocus()
    {
        if (!_debug && !IsActive)
        {
            var foreground = OverlayNative.GetForegroundWindow();
            if (foreground != 0 && foreground != _hwnd)
                _returnFocus = foreground;
            Activate();
        }
        Focus();
    }

    /// <summary>On leaving edit mode: the game (or whatever had focus) gets the foreground back from the overlay.</summary>
    private void ReturnFocus()
    {
        var target = _returnFocus;
        _returnFocus = 0;
        if (_debug || target == 0 || _hwnd == 0 || OverlayNative.GetForegroundWindow() != _hwnd || !OverlayNative.IsWindow(target))
            return;
        OverlayNative.SetForegroundWindow(target);
    }

    private void OnFailsafeTick(object? sender, EventArgs e)
    {
        if (_edit is not { Active: true })
        {
            _failsafeTimer?.Stop();
            return;
        }
        if (_failsafe.ExitReason() is { } reason)
        {
            EditNotice?.Invoke($"Edit overlay left by itself: {reason}; layout saved");
            _edit.Toggle();
        }
    }

    private void OnEditChanged(bool active)
    {
        _drag = null;
        _editSignature = null;
        _anchors.Reset(); // nothing read before the toggle is held over it
        _frozen = active && !_debug ? FreezeView() : null; // before the follower stops: its shift is part of where the group stood
        _follower?.Stop(); // edit mode draws the group on the still frame; the next read after it restarts the following
        if (!active)
            HideFrozen();
        if (active)
        {
            _failsafe.Start();
            _failsafeTimer ??= CreateFailsafeTimer();
            _failsafeTimer.Start();
        }
        else
        {
            _failsafeTimer?.Stop();
            ReturnFocus();
        }
        if (!_debug && _hwnd != 0)
        {
            // Click-able while editing; WS_EX_NOACTIVATE stays, so the game keeps focus until the overlay is clicked.
            if (active)
                OverlayNative.RemoveExStyle(_hwnd, OverlayNative.WS_EX_TRANSPARENT);
            else
                OverlayNative.AddExStyle(_hwnd, OverlayNative.WS_EX_TRANSPARENT);
        }
        Root.IsHitTestVisible = active;
        Dim.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (!_debug)
            Focusable = active;

        var settings = _settings?.Invoke();
        if (settings is null)
            return;
        if (active)
        {
            if (_debug)
                RenderEditDebug(settings);
            else
                UpdateEditLive(settings, _lastInfo, force: true);
        }
        else if (_lastState is { } state && _lastInfo is { } info)
        {
            Update(state, settings, info); // back to the normal rule: hidden unless Active
        }
        else
        {
            Scene.Children.Clear();
            if (!_debug)
                HideOverlay();
        }
    }

    /// <summary>Edit mode, live: covers the game's monitor (or the last or primary one without a game) whatever the status.</summary>
    private void UpdateEditLive(Settings settings, OverlayFrameInfo? info, bool force)
    {
        PixelRect monitor;
        string key;
        (int, int) offset;
        double dpi, ui;
        int width, height;
        if (info is { Window: { } game, FrameWidth: > 0, FrameHeight: > 0 })
        {
            (monitor, key) = MonitorOf(game);
            offset = (game.ScreenRect.X - monitor.X, game.ScreenRect.Y - monitor.Y);
            dpi = game.DpiScale;
            ui = info.UiScale;
            width = info.FrameWidth;
            height = info.FrameHeight;
        }
        else
        {
            if (_lastMonitor is { } last)
            {
                monitor = last;
            }
            else if (OverlayNative.MonitorFor(new PixelRect(0, 0, 1, 1)) is { } primary)
            {
                monitor = primary.Bounds;
                _lastDevice = primary.Device;
            }
            else
            {
                return;
            }
            key = MonitorKey.For(_lastDevice ?? MonitorKey.UnknownDevice, monitor.Width, monitor.Height);
            _edit!.Monitor = key;
            offset = (0, 0);
            dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            width = monitor.Width;
            height = monitor.Height;
            ui = OverlayMath.UiScaleFor(height);
        }

        if (!IsVisible)
            Show();
        CoverMonitor(monitor);

        var signature = $"{key}|{offset}|{dpi}|{ui}|{width}x{height}";
        if (!force && (signature == _editSignature || _drag is not null))
            return; // nothing moved; never redraw under a drag
        _editSignature = signature;
        RenderEdit(settings, width, height, ui, key, offset, dpi);
    }

    private void RenderEditDebug(Settings settings)
    {
        var width = _backdropFrame?.Width ?? _lastInfo?.FrameWidth ?? 0;
        var height = _backdropFrame?.Height ?? _lastInfo?.FrameHeight ?? 0;
        if (width <= 0 || height <= 0)
        {
            (width, height) = (3840, 2160);
            Stage.Width = width;
            Stage.Height = height;
        }
        var ui = _lastInfo?.UiScale ?? OverlayMath.UiScaleFor(height);
        var key = MonitorKey.For(DebugDevice, width, height);
        _edit!.Monitor = key;
        RenderEdit(settings, width, height, ui, key, (0, 0), 1.0);
        Title = $"Mining Overlay (overlay debug): EDIT MODE, layout {key}";
    }

    private void RenderEdit(Settings settings, int width, int height, double ui, string key, (int, int) offset, double dpi)
    {
        _editDpi = double.IsFinite(dpi) && dpi > 0 ? dpi : 1.0;
        _editUi = double.IsFinite(ui) && ui > 0 ? ui : 1.0;
        var sample = SampleOverlayState.Create(width, height, _editUi, _seen);
        // The sample's far tag and panel group sit where the real ones are pinned (else where the HUD was last read); live, the
        // panel group on the still frame's panel.
        var pin = EditPin(settings, key, width, height);
        ShowFrozen(width, height, offset, _editDpi);
        var tagPin = _tagPins.Current(settings, key, width, height);
        Render(OverlayPlanner.Plan(sample, settings, width, height, _lastInfo?.Hud, pin: pin, tagPin: tagPin), settings, key, offset,
            _editDpi, _editUi, edit: true);
    }

    /// <summary>What is on screen as edit mode begins: the last read's frame, its panel place (anchored reads only), the follower's shift.</summary>
    private FrozenView FreezeView()
    {
        var panel = _lastState?.Panel?.Reading is { Anchored: true } reading && reading.Bounds is { Width: > 0, Height: > 0 } b ? b : (PixelRect?)null;
        return new FrozenView(_lastInfo?.Frame, panel, _follower?.Shown ?? (0, 0));
    }

    /// <summary>
    /// The pin edit mode lays its sample on. Live with drift following on: on the still frame's panel when that read found it, else
    /// where the group was shown when edit mode began. Otherwise the pin as set.
    /// </summary>
    private PanelPin? EditPin(Settings settings, string key, int width, int height)
    {
        var pin = _pins.Current(settings, key, width, height);
        if (pin is null || _frozen is not { } frozen || !settings.FollowPanelDrift)
            return pin;
        if (frozen.Frame is { } frame && frame.Width == width && frame.Height == height && frozen.Panel is { } panel)
            return PanelPinner.MovedTo(pin, panel);
        return _pins.Current(settings, key, width, height, drift: true) is { } drifted ? PanelPinner.Moved(drifted, frozen.Shown.X, frozen.Shown.Y) : pin;
    }

    /// <summary>Shows the still frame under the edit drawing, where the game's client area is (live edit mode, same frame size only).</summary>
    private void ShowFrozen(int width, int height, (int X, int Y) offset, double dpi)
    {
        if (_frozen?.Frame is not { } frame || frame.Width != width || frame.Height != height || frame.Bgra.Length < frame.Width * frame.Height * 4)
        {
            HideFrozen();
            return;
        }
        if (!ReferenceEquals(frame, _frozenShown))
        {
            var bitmap = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null, frame.Bgra, frame.Width * 4);
            bitmap.Freeze();
            FrozenFrame.Source = bitmap;
            _frozenShown = frame;
        }
        FrozenFrame.Width = frame.Width / dpi;
        FrozenFrame.Height = frame.Height / dpi;
        Canvas.SetLeft(FrozenFrame, offset.X / dpi);
        Canvas.SetTop(FrozenFrame, offset.Y / dpi);
        FrozenLayer.Visibility = Visibility.Visible;
    }

    private void HideFrozen()
    {
        FrozenLayer.Visibility = Visibility.Collapsed;
        FrozenFrame.Source = null;
        _frozenShown = null;
    }

    private void RedrawEdit()
    {
        if (_edit is not { Active: true } || _settings?.Invoke() is not { } settings)
            return;
        if (_debug)
            RenderEditDebug(settings);
        else
            UpdateEditLive(settings, _lastInfo, force: true);
    }

    /// <summary>A thin outline and the element's name round each element, plus one line of help.</summary>
    private void AddEditDecorations(Dictionary<string, Rect> bounds, Settings settings, string key, double dpi, double ui)
    {
        var unit = ui / dpi; // reference px -> scene units
        var pad = 4 * unit;
        var fontSize = HudSizes.FontSizeForCap(FontLoader.Medium(), FontWeights.Medium, 11 * unit);

        foreach (var (element, rect) in bounds)
        {
            var layout = settings.LayoutFor(key, element);
            var outline = new Border
            {
                Width = rect.Width + 2 * pad,
                Height = rect.Height + 2 * pad,
                BorderBrush = OutlineBrush,
                BorderThickness = new Thickness(Math.Max(1.0 / dpi, 1.5 * unit)),
                Background = Brushes.Transparent, // so the whole box takes the mouse
                Cursor = Cursors.SizeAll,
                Tag = element,
                ToolTip = EditMode.IsPanelElement(element)
                    ? "Drag to move, wheel to scale, right-click to reset (the next scan panel read places it again)"
                    : "Drag to move, wheel to scale, right-click to reset (the next read number places it again)",
            };
            Canvas.SetLeft(outline, rect.X - pad);
            Canvas.SetTop(outline, rect.Y - pad);
            outline.MouseLeftButtonDown += OnElementDown;
            outline.MouseMove += OnElementMove;
            outline.MouseLeftButtonUp += OnElementUp;
            outline.LostMouseCapture += (_, _) => FinishDrag();
            outline.MouseWheel += OnElementWheel;
            outline.MouseRightButtonUp += OnElementReset;

            var label = new TextBlock
            {
                Text = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"{element}  {layout.OffsetX:+0;-0;0}, {layout.OffsetY:+0;-0;0}  x{layout.Scale:0.##}"),
                FontFamily = FontLoader.Medium(),
                FontSize = fontSize,
                Foreground = LabelText,
                Background = LabelBack,
                Padding = new Thickness(3 * unit, 1 * unit, 3 * unit, 1 * unit),
                IsHitTestVisible = false,
            };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(label, rect.X - pad);
            Canvas.SetTop(label, rect.Y - pad - label.DesiredSize.Height);

            Scene.Children.Add(outline);
            Scene.Children.Add(label);
            _editVisuals[element].Add(outline);
            _editVisuals[element].Add(label);
        }

        var help = new StackPanel { Orientation = Orientation.Horizontal, Background = LabelBack };
        help.Children.Add(new TextBlock
        {
            Text = "EDIT OVERLAY: drag to move, mouse wheel to scale, right-click to reset; DONE, Esc or "
                + (_settings?.Invoke() is { } hk ? HotkeySettings.ComboFor(hk, HotkeyAction.EditMode).ToString() : Settings.DefaultEditModeHotkey)
                + " saves and leaves",
            FontFamily = FontLoader.Medium(),
            FontSize = fontSize * 1.3,
            Foreground = LabelText,
            Padding = new Thickness(8 * unit, 4 * unit, 8 * unit, 4 * unit),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        });
        // Done: a flat clickable box (a WPF Button's default chrome has a gradient).
        var done = new Border
        {
            Background = OverlayPalette.Brush(OverlayPalette.ShipHudSolid),
            BorderBrush = OutlineBrush,
            BorderThickness = new Thickness(Math.Max(1.0 / dpi, 1.5 * unit)),
            Margin = new Thickness(4 * unit),
            Padding = new Thickness(14 * unit, 3 * unit, 14 * unit, 3 * unit),
            Cursor = Cursors.Hand,
            Tag = DoneTag,
            Child = new TextBlock
            {
                Text = "DONE",
                FontFamily = FontLoader.Medium(),
                FontSize = fontSize * 1.3,
                Foreground = Brushes.White,
                IsHitTestVisible = false,
            },
        };
        done.MouseLeftButtonDown += (_, e) => e.Handled = true;
        done.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (_edit is { Active: true })
                _edit.Toggle(); // saves, leaves, and hands focus back to the game
        };
        help.Children.Add(done);
        Canvas.SetLeft(help, 40 * unit);
        Canvas.SetTop(help, 40 * unit);
        Scene.Children.Add(help);
    }

    private void OnElementDown(object sender, MouseButtonEventArgs e)
    {
        if (_edit is not { Active: true } || sender is not FrameworkElement { Tag: string element } box)
            return;
        _failsafe.Touch();
        var visuals = _editVisuals.TryGetValue(element, out var list)
            ? list.Select(v => (v, Canvas.GetLeft(v), Canvas.GetTop(v))).ToList()
            : [];
        _drag = new DragState(element, e.GetPosition(Scene), _edit.LayoutOf(element), visuals);
        CompositionTarget.Rendering += OnDragFrame;
        DraggingChanged?.Invoke(true);
        box.CaptureMouse();
        e.Handled = true;
    }

    private void OnElementMove(object sender, MouseEventArgs e)
    {
        if (_drag is not { } drag || e.LeftButton != MouseButtonState.Pressed)
            return;
        var now = drag.Clock.Elapsed.TotalMilliseconds;
        drag.Gaps.Add(now - drag.LastMs);
        drag.LastMs = now;
        DragTo(drag, e.GetPosition(Scene));
    }

    /// <summary>
    /// Every frame of a drag, the element follows the cursor where it is on the screen. While the game has focus, mouse-move
    /// messages reached the overlay in bursts about a quarter of a second apart (the UI thread was free), so the drag does not
    /// wait for them.
    /// </summary>
    private void OnDragFrame(object? sender, EventArgs e)
    {
        if (_drag is not { } drag)
        {
            CompositionTarget.Rendering -= OnDragFrame;
            return;
        }
        var now = drag.Clock.Elapsed.TotalMilliseconds;
        drag.FrameGaps.Add(now - drag.LastFrameMs);
        drag.LastFrameMs = now;
        if (OverlayNative.GetCursorPos(out var cursor) && PresentationSource.FromVisual(Scene) is not null)
            DragTo(drag, Scene.PointFromScreen(new Point(cursor.X, cursor.Y)));
    }

    /// <summary>Moves the dragged element so the point grabbed follows <paramref name="p"/> (scene units).</summary>
    private void DragTo(DragState drag, Point p)
    {
        var unit = _editUi / _editDpi; // reference px -> scene units
        var wantX = (int)Math.Round((p.X - drag.Start.X) / unit);
        var wantY = (int)Math.Round((p.Y - drag.Start.Y) / unit);
        drag.Dx = Math.Clamp(drag.Layout.OffsetX + wantX, -ElementLayout.MaxOffset, ElementLayout.MaxOffset) - drag.Layout.OffsetX;
        drag.Dy = Math.Clamp(drag.Layout.OffsetY + wantY, -ElementLayout.MaxOffset, ElementLayout.MaxOffset) - drag.Layout.OffsetY;
        foreach (var (view, left, top) in drag.Visuals)
        {
            Canvas.SetLeft(view, left + drag.Dx * unit);
            Canvas.SetTop(view, top + drag.Dy * unit);
        }
    }

    private void OnElementUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is UIElement box && box.IsMouseCaptured)
            box.ReleaseMouseCapture(); // raises LostMouseCapture -> FinishDrag
        FinishDrag();
        e.Handled = true;
    }

    /// <summary>Saves the drag once, at the end (not on every mouse move), and redraws.</summary>
    private void FinishDrag()
    {
        if (_drag is not { } drag)
            return;
        _drag = null;
        CompositionTarget.Rendering -= OnDragFrame;
        TakeFocus(); // after the drag, not during it: taking focus mid-drag fights the game and made the moves arrive late
        DraggingChanged?.Invoke(false);
        DragTimed?.Invoke(DragTimingLine(DateTime.Now, drag.Element, drag.Clock.Elapsed.TotalMilliseconds, drag.Gaps, drag.Updates,
            _lastState?.Status.ToString() ?? "none", drag.FrameGaps));
        _failsafe.Touch();
        if ((drag.Dx != 0 || drag.Dy != 0) && _edit is { Active: true })
            _edit.Drag(drag.Element, drag.Dx, drag.Dy);
        RedrawEdit();
    }

    private void OnElementWheel(object sender, MouseWheelEventArgs e)
    {
        if (_edit is not { Active: true } || _drag is not null || sender is not FrameworkElement { Tag: string element })
            return;
        _failsafe.Touch();
        _edit.Scale(element, Math.Pow(WheelStep, e.Delta / 120.0));
        RedrawEdit();
        e.Handled = true;
    }

    private void OnElementReset(object sender, MouseButtonEventArgs e)
    {
        if (_edit is not { Active: true } || _drag is not null || sender is not FrameworkElement { Tag: string element })
            return;
        _failsafe.Touch();
        _edit.Reset(element); // also clears the element's saved pin (panel or far tag) on this monitor
        if (EditMode.IsPanelElement(element))
        {
            _pins.Forget(_edit.Monitor);
            EditNotice?.Invoke("Edit overlay: scan panel position cleared; the next scan panel read places it again");
        }
        else
        {
            _tagPins.Forget(_edit.Monitor);
            EditNotice?.Invoke("Edit overlay: far tag position cleared; the next read number places it again");
        }
        RedrawEdit();
        e.Handled = true;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _edit is { Active: true })
        {
            _edit.Toggle();
            e.Handled = true;
        }
    }

    /// <summary>
    /// Debug only (--edit-demo): enters edit mode, moves the far tag by (40, -30) reference px, scales
    /// the top line by 1.25 and, with a shots folder, saves the edit view as edit-mode.png.
    /// </summary>
    public void RunEditDemo()
    {
        if (!_debug || _edit is null)
            return;
        if (!_edit.Active)
            _edit.Toggle();
        _edit.Drag(OverlayElements.FarTag, 40, -30);
        _edit.Scale(OverlayElements.TopLine, 1.25);
        RedrawEdit();
        var far = _edit.LayoutOf(OverlayElements.FarTag);
        ShotSaved?.Invoke($"Edit demo: layout {_edit.Monitor} farTag offset ({far.OffsetX}, {far.OffsetY}), topLine scale {_edit.LayoutOf(OverlayElements.TopLine).Scale:0.##}");
        if (_shotsFolder is not null && Stage.Width > 0 && Stage.Height > 0)
            SaveStage(Path.Combine(_shotsFolder, "edit-mode.png"), (int)Stage.Width, (int)Stage.Height);
    }

    // ------------------------------------------------------------------ shots

    /// <summary>Saves the frame and the overlay as drawn, at the frame's own pixel size, once per distinct frame.</summary>
    private void QueueShot(Frame frame, int index, EngineStatus status, int itemCount)
    {
        if (_shotCount >= MaxShots)
            return;
        _shotCount++;
        SaveStage(Path.Combine(_shotsFolder!, $"overlay-{index:00}-{frame.Width}x{frame.Height}-{status}-{itemCount}items.png"), frame.Width, frame.Height);
    }

    /// <summary>Renders the stage (backdrop and overlay) at <paramref name="width"/> x <paramref name="height"/> into a PNG, off the UI thread.</summary>
    private void SaveStage(string path, int width, int height)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            try
            {
                Stage.UpdateLayout();
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                    dc.DrawRectangle(new VisualBrush(Stage), null, new Rect(0, 0, width, height));
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                bitmap.Freeze();
                var folder = Path.GetDirectoryName(path)!;
                Task.Run(() =>
                {
                    Directory.CreateDirectory(folder);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
                    encoder.Save(stream);
                }).ContinueWith(t =>
                {
                    var message = t.IsFaulted ? $"Overlay shot failed: {t.Exception!.GetBaseException().Message}" : $"Overlay shot saved: {path}";
                    Dispatcher.BeginInvoke(() => ShotSaved?.Invoke(message));
                }, TaskScheduler.Default);
            }
            catch (Exception ex)
            {
                ShotSaved?.Invoke($"Overlay shot failed: {ex.Message}");
            }
        });
    }

    private static string ContentKey(Frame frame)
    {
        var hash = new HashCode();
        hash.Add(frame.Width);
        hash.Add(frame.Height);
        for (var i = 0; i < frame.Bgra.Length; i += 4099)
            hash.Add(frame.Bgra[i]);
        return hash.ToHashCode().ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private void Warn(string message) => Warning?.Invoke(message);
}
