using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Threading;
using Mining.Core.Config;

namespace Mining.App.Audio;

/// <summary>
/// The real sink, on the UI thread: WPF <see cref="MediaPlayer"/> for the cues (one fresh player per play,
/// <c>Volume = gain</c>, opened from positive.mp3 / negative.mp3 beside the exe) and the Windows speech
/// engine (SAPI, the engine System.Speech wraps, reached through COM so no package is needed) for the voice.
/// Sounds queued together start <see cref="SoundMix.RepeatGap"/> apart. A missing or unplayable file, or a
/// missing voice, is logged once and swallowed; nothing here throws.
/// </summary>
public sealed class MediaSoundSink : ISoundSink, IDisposable
{
    public const string PositiveFile = "positive.mp3";
    public const string NegativeFile = "negative.mp3";
    public const string QualityFile = "HighQuality.wav";

    // SpeechVoiceSpeakFlags: SVSFlagsAsync | SVSFPurgeBeforeSpeak.
    private const int SpeakAsyncPurge = 1 | 2;

    private readonly string _folder;
    private readonly Func<Settings> _settings;
    private readonly Action<string> _log;
    private readonly Dispatcher _dispatcher;
    private readonly HashSet<MediaPlayer> _playing = [];
    private readonly HashSet<string> _logged = new(StringComparer.Ordinal);
    private DateTime _nextSlot = DateTime.MinValue;
    private object? _voice;
    private bool _voiceFailed;
    private bool _disposed;

    /// <param name="folder">Where the mp3 files are (the exe's folder).</param>
    /// <param name="settings">For the speech volume (master volume).</param>
    /// <param name="log">Reports a failure, once per kind of failure.</param>
    public MediaSoundSink(string folder, Func<Settings> settings, Action<string> log, Dispatcher dispatcher)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        _folder = folder;
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    public static string FileFor(SoundCue cue) => cue switch
    {
        SoundCue.Negative => NegativeFile,
        SoundCue.Quality => QualityFile,
        _ => PositiveFile,
    };

    public void Play(SoundCue cue, double gain) => Schedule(() => PlayNow(cue, gain));

    public void Speak(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        Schedule(() => SpeakNow(text));
    }

    /// <summary>Runs now, or <see cref="SoundMix.RepeatGap"/> after the previous sound started.</summary>
    private void Schedule(Action action)
    {
        try
        {
            if (_disposed)
                return;
            var now = DateTime.UtcNow;
            var start = _nextSlot > now ? _nextSlot : now;
            _nextSlot = start + SoundMix.RepeatGap;
            var delay = start - now;
            if (delay <= TimeSpan.Zero)
            {
                action();
                return;
            }
            var timer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = delay };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (!_disposed)
                    action();
            };
            timer.Start();
        }
        catch (Exception ex)
        {
            LogOnce("schedule", $"Sound could not be scheduled: {ex.Message}");
        }
    }

    private void PlayNow(SoundCue cue, double gain)
    {
        var file = FileFor(cue);
        var path = Path.Combine(_folder, file);
        MediaPlayer? player = null;
        try
        {
            if (!File.Exists(path))
            {
                LogOnce("missing " + file, $"Sound file missing: {path} (alerts stay silent for this cue)");
                return;
            }
            player = new MediaPlayer { Volume = Math.Clamp(gain, 0.0, Settings.MaxSoundVolume) };
            var p = player;
            p.MediaEnded += (_, _) => Release(p);
            p.MediaFailed += (_, e) =>
            {
                LogOnce("failed " + file, $"Sound file could not be played: {path} ({e.ErrorException?.Message ?? "unknown error"})");
                Release(p);
            };
            _playing.Add(p); // held until it ends, so it is not collected mid-play
            p.Open(new Uri(path, UriKind.Absolute));
            p.Play();
        }
        catch (Exception ex)
        {
            LogOnce("failed " + file, $"Sound file could not be played: {path} ({ex.Message})");
            if (player is not null)
                Release(player);
        }
    }

    private void Release(MediaPlayer player)
    {
        try
        {
            _playing.Remove(player);
            player.Close();
        }
        catch (Exception)
        {
        }
    }

    private void SpeakNow(string text)
    {
        if (_voiceFailed)
            return;
        try
        {
            if (_voice is null)
            {
                var type = Type.GetTypeFromProgID("SAPI.SpVoice", throwOnError: false);
                _voice = type is null ? null : Activator.CreateInstance(type);
                if (_voice is null)
                {
                    _voiceFailed = true;
                    LogOnce("voice", "Speak quality: no Windows voice available; sounds only");
                    return;
                }
            }
            var volume = SoundMix.SpeechVolume(_settings().SoundVolume);
            var voiceType = _voice.GetType();
            voiceType.InvokeMember("Volume", BindingFlags.SetProperty, null, _voice, [volume]);
            voiceType.InvokeMember("Speak", BindingFlags.InvokeMethod, null, _voice, [text, SpeakAsyncPurge]);
        }
        catch (Exception ex)
        {
            var inner = ex is TargetInvocationException { InnerException: { } e } ? e : ex;
            LogOnce("voice", $"Speak quality failed: {inner.Message}; sounds only");
        }
    }

    private void LogOnce(string key, string message)
    {
        if (!_logged.Add(key))
            return;
        try
        {
            _log(message);
        }
        catch (Exception)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        foreach (var player in _playing.ToList())
            Release(player);
        if (_voice is not null)
        {
            try
            {
                if (Marshal.IsComObject(_voice))
                    Marshal.FinalReleaseComObject(_voice);
            }
            catch (Exception)
            {
            }
            _voice = null;
        }
    }
}
