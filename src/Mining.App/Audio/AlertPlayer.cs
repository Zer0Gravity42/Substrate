using Mining.Core.Alerts;
using Mining.Core.Config;

namespace Mining.App.Audio;

/// <summary>Plays cues and speaks text. Implementations must never throw.</summary>
public interface ISoundSink
{
    void Play(SoundCue cue, double gain);

    void Speak(string text);
}

/// <summary>
/// Turns alerts into sounds: nothing when <see cref="Settings.SoundsOn"/> is off; one cue per alert
/// (two for a quality hit), in order; speech only for quality hits when <see cref="Settings.SpeakQuality"/>
/// is on. Never throws.
/// </summary>
public sealed class AlertPlayer
{
    private readonly ISoundSink _sink;
    private readonly Func<Settings> _settings;

    public AlertPlayer(ISoundSink sink, Func<Settings> settings)
    {
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    public void Play(IReadOnlyList<Alert> alerts)
    {
        if (alerts is null || alerts.Count == 0)
            return;

        Settings s;
        try
        {
            s = _settings();
        }
        catch (Exception)
        {
            return;
        }
        if (s is null || !s.SoundsOn)
            return;

        foreach (var alert in alerts)
        {
            if (alert is null)
                continue;
            var cue = SoundMix.CueFor(alert.Kind);
            var gain = SoundMix.Gain(alert.Kind, s.SoundVolume);
            for (var i = 0; i < SoundMix.Repeats(alert.Kind); i++)
                Guard(() => _sink.Play(cue, gain));

            if (alert.Kind == AlertKind.QualityHit && s.SpeakQuality && !string.IsNullOrWhiteSpace(alert.Speech))
                Guard(() => _sink.Speak(alert.Speech));
        }
    }

    private static void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            // A sound is never worth a crash; the sink reports its own failures.
        }
    }
}
