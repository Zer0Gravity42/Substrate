using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Core.Training;

namespace Mining.App.Services;

/// <summary>
/// One training-capture press: the last frame the read loop read and what was read from it, plus where and how to name it.
/// <paramref name="Latest"/> is the newest reading (it says whether the game is still on screen).
/// <paramref name="PingReadings"/> is the ping reader's own output for <paramref name="Last"/>'s frame, or null when unknown.
/// </summary>
public sealed record TrainingCaptureRequest(CapturedReading? Last, OverlayState? Latest, IReadOnlyList<PingReading>? PingReadings,
    string Folder, string Manufacturer, int Fov, double UiScale, string? Monitor,
    string? ManufacturerSource = null, string? Auto = null, IReadOnlyList<Mining.Core.Refining.RefineryBar>? RefineryBars = null);

/// <summary>
/// What a training-capture press did: the PNG saved (<see cref="Path"/>), or why nothing was saved. A saved PNG whose
/// sidecar could not be written carries that as <see cref="Warning"/>.
/// </summary>
public sealed record TrainingCaptureResult(string? Path, string? Reason, string? Warning = null)
{
    public bool Ok => Path is not null;

    /// <summary>"Saved &lt;file name&gt;" (plus the sidecar problem, if any) or "not saved, &lt;reason&gt;".</summary>
    public string Text => Path is { } p
        ? $"Saved {System.IO.Path.GetFileName(p)}" + (Warning is { } w ? $" ({w})" : "")
        : $"not saved, {Reason}";

    public static TrainingCaptureResult Saved(string path, string? warning = null) => new(path, null, warning);

    public static TrainingCaptureResult NotSaved(string reason) => new(null, reason);
}

/// <summary>
/// The training-capture hotkey (default Alt+Shift+T): saves the frame the read loop last read (no new capture) as
/// <c>&lt;manufacturer&gt;-fov&lt;fov&gt;-&lt;seq&gt;.png</c> plus a <c>.json</c> sidecar with what the readers produced, in the
/// training folder, through <see cref="TrainingCapture.Reserve"/> (never overwrites, never inside a repository).
/// Like <see cref="MisreadSaver"/> it pairs the frame with the reading of the same tick. Safe on any thread.
/// </summary>
public sealed class TrainingCaptureSaver
{
    private readonly Func<DateTime> _utcClock;
    private readonly string? _appVersion;

    public TrainingCaptureSaver(Func<DateTime> utcClock, string? appVersion)
    {
        ArgumentNullException.ThrowIfNull(utcClock);
        _utcClock = utcClock;
        _appVersion = appVersion;
    }

    /// <summary>The app's informational version (with the commit when the build recorded one), or null.</summary>
    public static string? AppVersion(Assembly assembly) =>
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? assembly.GetName().Version?.ToString();

    /// <summary>Why a press would save nothing (checked on the UI thread before any work), or null.</summary>
    public static string? WhyNot(CapturedReading? last, OverlayState? latest)
    {
        if (last is null)
            return "no frame yet (the game has not been read since the app started)";
        if (latest?.Status is EngineStatus.GameNotFocused or EngineStatus.CannotCapture)
            return "game not on screen (bring Star Citizen to the front, borderless windowed, then press again)";
        return null;
    }

    /// <summary>Saves, or says why not. Never throws for I/O: a folder that cannot be written becomes the reason.</summary>
    public TrainingCaptureResult Capture(TrainingCaptureRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (WhyNot(request.Last, request.Latest) is { } why)
            return TrainingCaptureResult.NotSaved(why);
        if (TrainingCapture.FolderProblem(request.Folder) is { } folderProblem)
            return TrainingCaptureResult.NotSaved($"folder not writable: {folderProblem}");

        var (frame, state) = (request.Last!.Frame, request.Last.State);
        TrainingReservation reservation;
        try
        {
            reservation = TrainingCapture.Reserve(request.Folder, TrainingCapture.Prefix(request.Manufacturer, request.Fov), withSidecar: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return TrainingCaptureResult.NotSaved($"folder not writable: {ex.Message}");
        }

        try
        {
            FramePng.Write(frame, reservation.Png);
            reservation.Png.Dispose();
        }
        catch (Exception ex)
        {
            reservation.Abandon(); // the files were new: nothing else is lost
            return TrainingCaptureResult.NotSaved($"could not write {Path.GetFileName(reservation.PngPath)}: {ex.Message}");
        }

        // The PNG is good: a sidecar failure never costs it. Only the (new, ours) sidecar is removed, and its number stays used.
        try
        {
            using (reservation)
                JsonSerializer.Serialize(reservation.Sidecar!, Sidecar(request, frame, state), MisreadSaver.Json);
            return TrainingCaptureResult.Saved(reservation.PngPath);
        }
        catch (Exception ex)
        {
            reservation.Dispose();
            try
            {
                File.Delete(reservation.SidecarPath!);
            }
            catch (Exception deleteEx) when (deleteEx is IOException or UnauthorizedAccessException)
            {
            }
            return TrainingCaptureResult.Saved(reservation.PngPath, $"sidecar not written: {ex.Message}");
        }
    }

    private object Sidecar(TrainingCaptureRequest r, Frame frame, OverlayState state) => new
    {
        savedAtUtc = _utcClock().ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        frameWidth = frame.Width,
        frameHeight = frame.Height,
        uiScale = r.UiScale,
        hudScaleFactor = state.Health?.ScaleFactor,
        monitor = r.Monitor,
        manufacturer = r.Manufacturer,
        // How the manufacturer was decided (seat, game log, loadout, setting); null for a key press.
        manufacturerSource = r.ManufacturerSource,
        // Saved without a key press: the trouble the reader had (corrected, held, no figures, unclear ping); null for a key press.
        auto = r.Auto,
        // The reader's own look this tick, before the steadier and the rock checks; panel below is what they made of it.
        look = state.Doubt?.Look is { } look ? new
        {
            seat = look.Seat == '\0' ? null : look.Seat.ToString(),
            labelScale = look.LabelScale,
            bounds = Rect(look.Bounds),
            massKg = look.MassKg,
            resistancePct = look.ResistancePct,
            instability = look.Instability,
            totalScu = look.TotalScu,
            figures = look.Figures?.Select(f => new { text = f.Text, placed = f.Placed }).ToList(),
            rows = (look.Rows ?? []).Select(row => new { percent = row.Percent, oreText = row.OreText, quality = row.Quality }).ToList(),
        } : null,
        // The refinery terminal's panels (bar and kind) for a terminal capture; null otherwise.
        refinery = r.RefineryBars?.Select(b => new { kind = b.Kind.ToString(), bounds = Rect(b.Bar) }).ToList(),
        fov = r.Fov,
        appVersion = _appVersion,
        // False when the ping reader's own output for this frame is unknown; then pingReadings is null (an empty list means none on screen).
        pingReadingsAvailable = r.PingReadings is not null,
        pingReadingsNote = r.PingReadings is null ? PingReadingsNotRecorded : null,
        status = state.Status.ToString(),
        statusDetail = state.StatusDetail,
        pingReadings = r.PingReadings?.Select(p => new
        {
            kind = p.Kind,
            bounds = Rect(p.Bounds),
            number = p.Number,
            raw = p.Raw,
            confidence = p.Confidence,
            reason = p.Reason,
            unknownIcon = p.UnknownIcon,
            textBounds = p.TextBounds is { } t ? Rect(t) : null,
        }).ToList(),
        pings = (state.Pings ?? []).Select(p => new
        {
            state = p.Result.State,
            bounds = Rect(p.Result.Bounds),
            number = p.Result.Number,
            raw = p.Result.Raw,
            tag = p.Tag.Kind,
            tagText = p.Tag.Text,
            candidates = p.Result.Candidates.Select(c => $"{c.Ore.Name} x{c.Count.ToString(CultureInfo.InvariantCulture)}").ToList(),
        }).ToList(),
        panel = state.Panel is { } panel ? new
        {
            bounds = Rect(panel.Reading.Bounds),
            massKg = panel.Reading.MassKg,
            resistancePct = panel.Reading.ResistancePct,
            instability = panel.Reading.Instability,
            badge = panel.Reading.Badge,
            totalScu = panel.Reading.TotalScu,
            minConfidence = panel.Reading.MinConfidence,
            valid = panel.Validation.IsValid,
            reason = panel.Validation.Reason,
            pending = panel.Pending,
            rows = (panel.Reading.Rows ?? []).Select(row => new { percent = row.Percent, oreText = row.OreText, quality = row.Quality }).ToList(),
        } : null,
    };

    /// <summary>The sidecar's note when the ping reader's own output for the frame is unknown.</summary>
    public const string PingReadingsNotRecorded =
        "the ping reader's own output for this frame was not recorded (it had already read newer frames); only the pipeline's ping results in pings are known";

    private static object Rect(PixelRect r) => new { x = r.X, y = r.Y, width = r.Width, height = r.Height };
}

/// <summary>
/// Wraps the ping reader and remembers its last output with the frame it read, so a training capture can save the
/// reader's own readings (with their reasons) for exactly the frame it saves. Thread-safe.
/// </summary>
public sealed class RecordingPingReader(IPingReader inner) : IPingReader
{
    // The last two reads: while the next tick reads, the recorder still holds the previous frame.
    private volatile Tuple<Frame, IReadOnlyList<PingReading>, Tuple<Frame, IReadOnlyList<PingReading>>?>? _last;

    public IReadOnlyList<PingReading> Read(Frame f)
    {
        var readings = inner.Read(f);
        var previous = _last;
        _last = Tuple.Create(f, readings, previous is null ? null : Tuple.Create(previous.Item1, previous.Item2));
        return readings;
    }

    /// <summary>The readings of <paramref name="frame"/> (the same object) if it was one of the last two read, else null.</summary>
    public IReadOnlyList<PingReading>? ReadingsFor(Frame frame)
    {
        if (_last is not { } last)
            return null;
        if (ReferenceEquals(last.Item1, frame))
            return last.Item2;
        return last.Item3 is { } previous && ReferenceEquals(previous.Item1, frame) ? previous.Item2 : null;
    }
}
