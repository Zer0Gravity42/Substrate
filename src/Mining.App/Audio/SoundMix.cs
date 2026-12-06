using Mining.Core.Alerts;
using Mining.Core.Config;

namespace Mining.App.Audio;

/// <summary>The two sound files: positive.mp3 and negative.mp3 beside the exe (the user's own sounds).</summary>
public enum SoundCue { Positive, Negative, Quality }

/// <summary>
/// Which cue each alert plays, how loud and how often. The files are loud at source, so the gain is
/// applied at playback and never exceeds <see cref="Settings.MaxSoundVolume"/>.
/// </summary>
public static class SoundMix
{
    /// <summary>Gap between the two hits of a quality "whoop whoop", and between cues queued together.</summary>
    public static readonly TimeSpan RepeatGap = TimeSpan.FromSeconds(0.25);

    /// <summary>Speech never goes above this share of the synthesizer's 0..100 range, so it stays below the cues.</summary>
    public const double SpeechShare = 0.6;

    public static SoundCue CueFor(AlertKind kind) => kind switch
    {
        AlertKind.CannotMine => SoundCue.Negative,
        AlertKind.QualityHit => SoundCue.Quality, // the user's own HighQuality.wav
        _ => SoundCue.Positive,
    };

    /// <summary>Per-kind trim (writer's call, adjust by ear).</summary>
    public static double Trim(AlertKind kind) => kind switch
    {
        AlertKind.CannotMine => 0.85, // negative.mp3 is about 1.5 dB louder at source
        AlertKind.CanMine => 0.6,     // a soft "you can break this" confirmation
        _ => 1.0,                     // TargetFound, QualityHit
    };

    /// <summary>Linear 0..<see cref="Settings.MaxSoundVolume"/>: clamp(master) * trim. NaN master means the default.</summary>
    public static double Gain(AlertKind kind, double masterVolume)
    {
        var gain = Master(masterVolume) * Trim(kind);
        return Math.Clamp(gain, 0.0, Settings.MaxSoundVolume);
    }

    /// <summary>Once per alert: the quality cue is one sound now (it used to be positive.mp3 twice).</summary>
    public static int Repeats(AlertKind kind) => 1;

    /// <summary>Synthesizer volume 0..60: round(100 * master / MaxSoundVolume * 0.6).</summary>
    public static int SpeechVolume(double masterVolume) =>
        (int)Math.Round(100.0 * Master(masterVolume) / Settings.MaxSoundVolume * SpeechShare, MidpointRounding.AwayFromZero);

    private static double Master(double masterVolume) => Settings.ClampSoundVolume(masterVolume);
}
