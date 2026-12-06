using Mining.App.Audio;
using Mining.Core.Alerts;
using Mining.Core.Config;

namespace Mining.App.Tests;

public sealed class AlertPlayerTests
{
    private sealed class FakeSink : ISoundSink
    {
        public List<string> Calls { get; } = [];
        public List<(SoundCue Cue, double Gain)> Plays { get; } = [];
        public List<string> Spoken { get; } = [];

        public void Play(SoundCue cue, double gain)
        {
            Plays.Add((cue, gain));
            Calls.Add($"play {cue}");
        }

        public void Speak(string text)
        {
            Spoken.Add(text);
            Calls.Add($"speak {text}");
        }
    }

    private sealed class ThrowingSink : ISoundSink
    {
        public int Attempts { get; private set; }

        public void Play(SoundCue cue, double gain)
        {
            Attempts++;
            throw new InvalidOperationException("no audio device");
        }

        public void Speak(string text)
        {
            Attempts++;
            throw new InvalidOperationException("no voice");
        }
    }

    private static readonly Alert Target = new(AlertKind.TargetFound, "Target: Iron", null);
    private static readonly Alert Quality = new(AlertKind.QualityHit, "Iron 874", "Iron, 874");
    private static readonly Alert CanMine = new(AlertKind.CanMine, "Can mine", null);
    private static readonly Alert CannotMine = new(AlertKind.CannotMine, "Cannot mine", null);

    private static (AlertPlayer Player, FakeSink Sink) Make(Settings settings)
    {
        var sink = new FakeSink();
        return (new AlertPlayer(sink, () => settings), sink);
    }

    [Fact]
    public void Sounds_off_plays_and_speaks_nothing()
    {
        var (player, sink) = Make(new Settings { SoundsOn = false, SpeakQuality = true });

        player.Play([Target, Quality, CanMine, CannotMine]);

        Assert.Empty(sink.Calls);
    }

    [Fact]
    public void Target_found_plays_one_positive_cue()
    {
        var (player, sink) = Make(new Settings());

        player.Play([Target]);

        Assert.Equal([SoundCue.Positive], sink.Plays.Select(p => p.Cue));
        Assert.Empty(sink.Spoken);
    }

    [Fact]
    public void Cannot_mine_plays_one_negative_cue()
    {
        var (player, sink) = Make(new Settings());

        player.Play([CannotMine]);

        Assert.Equal([SoundCue.Negative], sink.Plays.Select(p => p.Cue));
    }

    [Fact]
    public void Can_mine_plays_one_positive_cue()
    {
        var (player, sink) = Make(new Settings());

        player.Play([CanMine]);

        Assert.Equal([SoundCue.Positive], sink.Plays.Select(p => p.Cue));
    }

    [Fact]
    public void Quality_hit_plays_its_own_cue_once_and_does_not_speak_when_speech_is_off()
    {
        var (player, sink) = Make(new Settings { SpeakQuality = false });

        player.Play([Quality]);

        Assert.Equal([SoundCue.Quality], sink.Plays.Select(p => p.Cue));
        Assert.Empty(sink.Spoken);
    }

    [Fact]
    public void Quality_hit_speaks_the_alert_speech_when_speech_is_on()
    {
        var (player, sink) = Make(new Settings { SpeakQuality = true });

        player.Play([Quality]);

        Assert.Equal(["play Quality", "speak Iron, 874"], sink.Calls);
    }

    [Fact]
    public void Speech_is_only_for_quality_hits()
    {
        var (player, sink) = Make(new Settings { SpeakQuality = true });

        player.Play([new Alert(AlertKind.TargetFound, "Target", "Should not be spoken")]);

        Assert.Empty(sink.Spoken);
    }

    [Fact]
    public void Two_alerts_in_one_call_play_in_order()
    {
        var (player, sink) = Make(new Settings());

        player.Play([CannotMine, Target]);

        Assert.Equal([SoundCue.Negative, SoundCue.Positive], sink.Plays.Select(p => p.Cue));
    }

    [Fact]
    public void A_failing_sink_never_throws_out_of_the_player()
    {
        var sink = new ThrowingSink();
        var player = new AlertPlayer(sink, () => new Settings { SpeakQuality = true });

        player.Play([Quality, CannotMine]);

        Assert.Equal(3, sink.Attempts); // Quality once, then CannotMine: the failing sink's first throw is caught too
    }

    [Fact]
    public void Player_passes_the_mixed_gain_to_the_sink()
    {
        var (player, sink) = Make(new Settings { SoundVolume = 0.4 });

        player.Play([Target, CannotMine]);

        Assert.Equal(SoundMix.Gain(AlertKind.TargetFound, 0.4), sink.Plays[0].Gain);
        Assert.Equal(SoundMix.Gain(AlertKind.CannotMine, 0.4), sink.Plays[1].Gain);
    }

    // ---- SoundMix ----

    [Theory]
    [InlineData(AlertKind.TargetFound, SoundCue.Positive)]
    [InlineData(AlertKind.QualityHit, SoundCue.Quality)]
    [InlineData(AlertKind.CanMine, SoundCue.Positive)]
    [InlineData(AlertKind.CannotMine, SoundCue.Negative)]
    public void Cue_for_each_kind(AlertKind kind, SoundCue expected)
    {
        Assert.Equal(expected, SoundMix.CueFor(kind));
    }

    [Theory]
    [InlineData(AlertKind.TargetFound, 1)]
    [InlineData(AlertKind.QualityHit, 1)]
    [InlineData(AlertKind.CanMine, 1)]
    [InlineData(AlertKind.CannotMine, 1)]
    public void Repeats_for_each_kind(AlertKind kind, int expected)
    {
        Assert.Equal(expected, SoundMix.Repeats(kind));
    }

    public static TheoryData<AlertKind, double> KindsAndMasters()
    {
        var data = new TheoryData<AlertKind, double>();
        foreach (var kind in Enum.GetValues<AlertKind>())
        {
            foreach (var master in new[] { 0.0, 0.2, 0.5, 1.0, 7.0, -1.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
                data.Add(kind, master);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(KindsAndMasters))]
    public void Gain_never_exceeds_the_ceiling_and_is_never_negative(AlertKind kind, double master)
    {
        var gain = SoundMix.Gain(kind, master);

        Assert.True(double.IsFinite(gain));
        Assert.InRange(gain, 0.0, Settings.MaxSoundVolume);
    }

    [Fact]
    public void Gain_with_nan_master_uses_the_default_volume()
    {
        Assert.Equal(SoundMix.Gain(AlertKind.TargetFound, 0.2), SoundMix.Gain(AlertKind.TargetFound, double.NaN));
        Assert.Equal(0.2, SoundMix.Gain(AlertKind.TargetFound, double.NaN), 10);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(7.0)]
    public void Gain_above_the_ceiling_is_held_at_the_ceiling(double master)
    {
        Assert.Equal(Settings.MaxSoundVolume, SoundMix.Gain(AlertKind.TargetFound, master), 10);
        Assert.Equal(Settings.MaxSoundVolume, SoundMix.Gain(AlertKind.QualityHit, master), 10);
    }

    [Fact]
    public void Negative_master_is_silent()
    {
        foreach (var kind in Enum.GetValues<AlertKind>())
            Assert.Equal(0.0, SoundMix.Gain(kind, -0.3));
    }

    [Theory]
    [InlineData(0.05)]
    [InlineData(0.2)]
    [InlineData(0.5)]
    [InlineData(1.0)]
    public void Negative_cue_is_quieter_than_target_found_at_the_same_master(double master)
    {
        Assert.True(SoundMix.Gain(AlertKind.CannotMine, master) < SoundMix.Gain(AlertKind.TargetFound, master));
    }

    [Theory]
    [InlineData(AlertKind.TargetFound, 0.2)]
    [InlineData(AlertKind.QualityHit, 0.2)]
    [InlineData(AlertKind.CannotMine, 0.17)]
    [InlineData(AlertKind.CanMine, 0.12)]
    public void Gain_applies_the_kind_trim_at_the_default_master(AlertKind kind, double expected)
    {
        Assert.Equal(expected, SoundMix.Gain(kind, 0.2), 10);
    }

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(0.2, 24)]
    [InlineData(0.5, 60)]
    [InlineData(1.0, 60)]
    [InlineData(-1.0, 0)]
    [InlineData(double.NaN, 24)]
    public void Speech_volume_is_at_most_60(double master, int expected)
    {
        Assert.Equal(expected, SoundMix.SpeechVolume(master));
    }
}
