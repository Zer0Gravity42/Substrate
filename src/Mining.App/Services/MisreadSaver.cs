using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mining.Core.Pipeline;

namespace Mining.App.Services;

/// <summary>
/// "That was wrong" (Alt+Shift+W): saves the frame and what was read into a new subfolder
/// <c>yyyyMMdd-HHmmss-fff</c> of <c>%LOCALAPPDATA%\MiningOverlay\misreads\</c>, so misreads become a labelled test set.
/// </summary>
public sealed class MisreadSaver
{
    /// <summary>How saved readings are written (also the training-capture sidecar's).</summary>
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private readonly string _folder;
    private readonly Func<DateTime> _clock;

    public MisreadSaver(string folder, Func<DateTime> clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(clock);
        _folder = Path.GetFullPath(folder);
        _clock = clock;
    }

    /// <summary>Writes frame.png and reading.json; returns the new folder. Throws on I/O failure (the caller reports it).</summary>
    public string Save(Frame frame, OverlayState? state)
    {
        ArgumentNullException.ThrowIfNull(frame);

        var stamp = _clock().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        Directory.CreateDirectory(_folder);
        var target = Path.Combine(_folder, stamp);
        for (var n = 2; Directory.Exists(target); n++)
            target = Path.Combine(_folder, $"{stamp}-{n.ToString(CultureInfo.InvariantCulture)}");
        Directory.CreateDirectory(target);

        FramePng.Save(frame, Path.Combine(target, "frame.png"));
        var record = new
        {
            savedAt = _clock().ToString("O", CultureInfo.InvariantCulture),
            frameWidth = frame.Width,
            frameHeight = frame.Height,
            status = state?.Status.ToString(),
            reading = state,
        };
        File.WriteAllText(Path.Combine(target, "reading.json"), JsonSerializer.Serialize(record, Json));
        return target;
    }
}
