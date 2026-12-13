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


    private readonly bool _debug;
    private readonly string? _shotsFolder;
    private readonly Dictionary<string, int> _shotSightings = [];
    private readonly Dictionary<string, int> _shotOrder = [];
    private nint _hwnd;
    private readonly object _captureLock = new();
    private bool _captureExcluded = true; // hidden from screen captures until the reader's game-window capture takes over
    private Frame? _backdropFrame;
    private int _shotCount;

    // Holds a missed far tag or panel group for a moment (AnchorStabilizer.PresenceGrace; live and debug). Reset when the
    // overlay hides.
    private readonly AnchorStabilizer _anchors = new(() => DateTime.UtcNow);
    private string? _anchorsFrame; // debug only: the replayed screenshot the held elements belong to

    // Where the scan-panel group and the far-tag pop-up are drawn: on this read's panel and ping (nothing saved).
    private readonly PanelGeometry _geometry = new();
    private readonly FarTagPlacer _tags = new();

    private PanelFollower? _follower;
    private double _renderDpi = 1.0;

    /// <summary>One line per few seconds of the panel group following the game's panel (see <see cref="PanelFollower.FollowLine"/>).</summary>
    public event Action<string>? FollowTimed;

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
            Root.Children.Remove(Scene);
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
    }

    /// <summary>A problem worth a reader warning (e.g. capture exclusion unsupported on this Windows).</summary>
    public event Action<string>? Warning;

    public bool IsDebug => _debug;

    /// <summary>The PNGs written in debug mode, for the caller to report.</summary>
    public event Action<string>? ShotSaved;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        bool excluded;
        lock (_captureLock)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            excluded = _captureExcluded;
        }
        if (!_debug)
        {
            OverlayNative.AddExStyle(_hwnd, OverlayNative.WS_EX_TRANSPARENT | OverlayNative.WS_EX_LAYERED
                | OverlayNative.WS_EX_NOACTIVATE | OverlayNative.WS_EX_TOOLWINDOW);
        }

        if (!excluded) return;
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
    /// Excludes the overlay from screen captures (true) or lets them show it (false). The wanted state is kept and
    /// applied when the window exists, so the answer is true before the window is shown. False means the window exists
    /// and Windows refused the change: the reader must then not copy the screen.
    /// </summary>
    public bool SetCaptureExcluded(bool excluded)
    {
        lock (_captureLock)
        {
            _captureExcluded = excluded;
            if (_hwnd == 0) return true;
            try
            {
                return OverlayNative.SetWindowDisplayAffinity(_hwnd, excluded ? OverlayNative.WDA_EXCLUDEFROMCAPTURE : OverlayNative.WDA_NONE);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>Redraws for one reading. Call on the UI thread.</summary>
    public void Update(OverlayState state, Settings settings, OverlayFrameInfo info)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(info);
        if (_debug)
        {
            UpdateDebug(state, settings, info);
            return;
        }

        if (state.Status != EngineStatus.Active || info.Window is not { } game || info.FrameWidth <= 0 || info.FrameHeight <= 0)
        {
            _anchors.Reset(); // hidden: nothing is held for when it shows again
            _geometry.Reset();
            _tags.Reset();
            HideOverlay();
            return;
        }

        var monitor = MonitorOf(game);
        if (!IsVisible)
            Show();
        CoverMonitor(monitor);

        var offset = (game.ScreenRect.X - monitor.X, game.ScreenRect.Y - monitor.Y);
        var geometry = _geometry.Update(state, info.FrameWidth, info.FrameHeight);
        var tagAt = _tags.Place(FarTagPlacer.Pick(state), info.FrameWidth, info.FrameHeight);
        Render(OverlayPlanner.Plan(state, settings, info.FrameWidth, info.FrameHeight, info.Hud, _anchors, geometry, tagAt), settings, offset,
            game.DpiScale, info.UiScale);
        if (_follower is { } follower)
        {
            // Between reads the panel group follows the game's panel every display frame (PanelFollower).
            var reading = state.Panel?.Reading;
            var held = reading is null ? (0, 0) : _geometry.Unapplied(reading.Bounds);
            follower.Restart(reading, info.Frame, held);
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
            if (_follower is { Active: true } f)
                f.Tick();
        };
    }

    /// <summary>Moves the panel layer by a shift in frame pixels (UI thread).</summary>
    private void SetPanelShift(double dx, double dy)
    {
        PanelShift.X = dx / _renderDpi;
        PanelShift.Y = dy / _renderDpi;
    }

    /// <summary>The game's monitor (physical pixels).</summary>
    private static PixelRect MonitorOf(GameWindowInfo game) => OverlayNative.MonitorFor(game.ScreenRect)?.Bounds ?? game.ScreenRect;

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
            _geometry.Reset(); // another screenshot may be another ship's HUD
            _tags.Reset();
            _anchorsFrame = content;
        }
        var geometry = _geometry.Update(state, info.FrameWidth, info.FrameHeight);
        var tagAt = _tags.Place(FarTagPlacer.Pick(state), info.FrameWidth, info.FrameHeight);
        var items = OverlayPlanner.Plan(state, settings, info.FrameWidth, info.FrameHeight, info.Hud, _anchors, geometry, tagAt);
        Render(items, settings, (0, 0), 1.0, info.UiScale);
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

    private void Render(IReadOnlyList<OverlayItem> items, Settings settings, (int X, int Y) offset, double dpi, double ui)
    {
        Scene.Children.Clear();
        PanelLayer.Children.Clear();
        Scene.Opacity = double.IsFinite(settings.OverlayOpacity)
            ? Math.Clamp(settings.OverlayOpacity, Settings.MinOpacity, Settings.MaxOpacity)
            : Settings.MaxOpacity;
        PanelLayer.Opacity = Scene.Opacity;
        _renderDpi = double.IsFinite(dpi) && dpi > 0 ? dpi : 1.0;
        // The panel group goes on its own layer, which PanelFollower moves every display frame; in debug it stays with the rest.
        var panelLayer = _debug ? Scene : PanelLayer;

        PixelRect Shift(PixelRect r) => new(r.X + offset.X, r.Y + offset.Y, r.Width, r.Height);

        // Row notes without a measured text height are stacked: each clears the one above, so they do not overlap.
        var notesBottom = double.NegativeInfinity;

        // The player's ping size (Settings.PingSize) scales the ping tag only, on top of its size from the game's text (100% is 0.75 of it).
        var pingSize = Settings.PingTagScale(settings.PingSize);

        Rect Place(FrameworkElement view, PixelRect anchor, string element, Placement placement, double textHeight)
        {
            var layout = OverlayDefaults.Sized(element, textHeight, ui);
            if (element == OverlayElements.FarTag) layout = layout with { Scale = layout.Scale * pingSize };
            var rect = Add(element == OverlayElements.FarTag ? Scene : panelLayer, view, Shift(anchor), layout, placement, dpi, ui);
            if (element == OverlayElements.CloseNotes)
            {
                var top = OverlayMath.NoteTop(rect.Y, notesBottom, textHeight);
                if (top != rect.Y)
                {
                    Canvas.SetTop(view, top);
                    rect = new Rect(rect.X, top, rect.Width, rect.Height);
                }
                notesBottom = rect.Bottom + rect.Height * OverlayMath.NoteStackGap;
            }
            return rect;
        }

        Rect? topLine = null; // where the TOP line was placed this pass: the break pill sits under it
        foreach (var item in items)
        {
            switch (item)
            {
                case FarTagItem tag:
                    var tagView = new FarTagView();
                    tagView.Show(tag.Style, tag.Raw);
                    Place(tagView, tag.Anchor, OverlayElements.FarTag, Placement.CenteredAbove, tag.TextHeight);
                    break;
                case NoteItem note:
                    var noteView = new CloseNotesView();
                    noteView.Show(note.Scu, note.Value, note.Inert, note.Hit);
                    Place(noteView, note.Anchor, OverlayElements.CloseNotes, Placement.RightOfRows, note.TextHeight);
                    break;
                case TopLineItem top:
                    var topView = new TopLineView();
                    topView.Show(top.Ore, top.Scu, top.Quality, top.Hud);
                    topLine = Place(topView, top.Anchor, OverlayElements.TopLine, Placement.BelowAnchor, top.TextHeight);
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
                            OverlayElements.BreakPillUnderTop, Placement.BelowAnchor, breakPill.TextHeight);
                    }
                    else
                        Place(breakView, breakPill.Anchor, OverlayElements.BreakPill, Placement.BelowAnchor, breakPill.TextHeight);
                    break;
                case PanelNoteItem panelNote:
                    // Beside the panel, where the row notes go when the panel reads: it shares their layout.
                    var unreadView = new PanelNoteView();
                    unreadView.Show(panelNote.Text);
                    Place(unreadView, panelNote.Anchor, OverlayElements.CloseNotes, Placement.RightOfRows, panelNote.TextHeight);
                    break;
            }
        }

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
