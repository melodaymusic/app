using MelodayMusic.Core.Audio;
using MelodayMusic.Core.Playback;

namespace MelodayMusic.Core.Tests;

public class NaturalMixTests
{
    private static readonly TimeSpan Duration = TimeSpan.FromSeconds(200);
    private static VocalSpan Voice(double first, double last) => new(TimeSpan.FromSeconds(first), TimeSpan.FromSeconds(last));
    private static AudioAnalysis Grid(double bpm, double from, double to) => new()
    {
        Bpm = bpm, TempoConfidence = 0.9, From = from, To = to,
        Beats = Enumerable.Range(0, (int)((to - from) * bpm / 60)).Select(i => from + i * 60 / bpm).ToArray(),
    };
    private static BeatMixPlan? Plan(AudioAnalysis? a = null, AudioAnalysis? b = null, VocalSpan? av = null, VocalSpan? bv = null, double after = 0) =>
        NaturalMix.Plan(new Transition(TimeSpan.FromSeconds(192), TimeSpan.Zero, CrossfadeShape.Even(TimeSpan.FromSeconds(8))),
            a, b, Duration, Duration, av, bv, TimeSpan.FromSeconds(after));

    [Fact]
    public void Missing_vocal_timing_gets_a_short_unstretched_fade()
    {
        var plan = Plan(Grid(124, 140, 200), Grid(126, 0, 45))!;
        Assert.Equal(NaturalMix.UnknownBlend, plan.Shape.Overlap.TotalSeconds, 6);
        Assert.False(plan.BeatMatched);
        Assert.Equal(1, plan.OutRate);
        Assert.Equal(1, plan.TempoRatio);
        Assert.Equal(200, (plan.StartAt + plan.Shape.Overlap).TotalSeconds, 6);
    }

    [Fact]
    public void Two_sung_endpoints_play_sequentially_rather_than_cutting_a_voice()
    {
        Assert.Null(Plan(Grid(124, 140, 200), Grid(126, 0, 45), Voice(10, 200), Voice(0, 160)));
    }

    [Theory]
    [InlineData(180, 0)]
    [InlineData(200, 20)]
    public void Either_an_instrumental_outro_or_intro_allows_a_long_blend(double lastVoice, double firstVoice)
    {
        var plan = Plan(Grid(124, 140, 200), Grid(126, 0, 45), Voice(10, lastVoice), Voice(firstVoice, 160))!;
        Assert.InRange(plan.Shape.Overlap.TotalSeconds, 16, 20);
        var nextVoice = plan.StartAt.TotalSeconds + Math.Max(0, firstVoice - plan.IncomingStart.TotalSeconds) / plan.TempoRatio * plan.OutRate;
        Assert.True(nextVoice >= lastVoice + 0.5);
        Assert.Equal(200, plan.StartAt.TotalSeconds + plan.Shape.Overlap.TotalSeconds * plan.OutRate, 6);
    }

    [Fact]
    public void Steady_close_tempos_align_on_downbeats_with_small_pitch_preserving_rate_changes()
    {
        var a = Grid(124, 140, 200);
        var b = Grid(126, 0, 45);
        var plan = Plan(a, b, Voice(10, 170), Voice(24, 160))!;
        Assert.True(plan.BeatMatched);
        Assert.Equal(124 * plan.OutRate, 126 * plan.TempoRatio, 6);
        Assert.InRange(plan.OutRate, 0.97, 1.03);
        Assert.InRange(plan.TempoRatio, 0.97, 1.03);
        Assert.Contains(a.Downbeats, t => Math.Abs(t - plan.StartAt.TotalSeconds) < 0.001);
        Assert.Contains(b.Downbeats, t => Math.Abs(t - plan.IncomingStart.TotalSeconds) < 0.001);
        Assert.Equal(1, MixTimeline.At(plan, plan.Shape.Overlap + plan.RampBack).InRate, 6);
    }

    [Fact]
    public void Incompatible_tempos_do_not_force_a_long_overlap_or_large_speed_change()
    {
        var plan = Plan(Grid(100, 140, 200), Grid(140, 0, 45), Voice(10, 160), Voice(30, 180))!;
        Assert.False(plan.BeatMatched);
        Assert.True(plan.Shape.Overlap.TotalSeconds <= 4);
        Assert.Equal(1, plan.TempoRatio);
        Assert.Equal(1, plan.OutRate);
    }

    [Fact]
    public void An_unsteady_or_uncertain_grid_never_changes_tempo()
    {
        var a = Grid(124, 140, 200);
        var b = Grid(126, 0, 45);
        var irregular = b with { Beats = b.Beats.Select((t, i) => t + (i % 2 == 0 ? 0.08 : 0)).ToArray() };
        Assert.False(Plan(a, irregular, Voice(10, 170), Voice(24, 160))!.BeatMatched);
        Assert.False(Plan(a, b with { TempoConfidence = 0.3 }, Voice(10, 170), Voice(24, 160))!.BeatMatched);
    }

    [Fact]
    public void Late_seeks_and_short_incoming_songs_bound_the_actual_overlap()
    {
        var late = Plan(Grid(124, 140, 200), Grid(126, 0, 45), Voice(10, 170), Voice(24, 160), 199)!;
        Assert.True(late.StartAt.TotalSeconds >= 199);
        var shortSong = NaturalMix.Plan(null, Grid(124, 140, 200), Grid(126, 0, 10), Duration, TimeSpan.FromSeconds(2), Voice(10, 170), Voice(24, 160))!;
        Assert.True(shortSong.Shape.Overlap.TotalSeconds * shortSong.TempoRatio <= 2);
        Assert.Null(Plan(after: 200));
    }

    [Fact]
    public void Every_moment_of_a_production_plan_has_only_full_band_audio_and_volume_fades()
    {
        var plan = Plan(Grid(124, 140, 200), Grid(126, 0, 45), Voice(10, 170), Voice(24, 160))!;
        Assert.Equal(MixStyle.Blend, plan.Style);
        for (var t = 0.0; t <= plan.Shape.Overlap.TotalSeconds + 9; t += 0.1)
        {
            var m = MixTimeline.At(plan, TimeSpan.FromSeconds(t));
            Assert.Equal(0, m.OutEcho);
            Assert.Equal(0, m.OutReverb);
            Assert.Equal(0, m.OutRoll);
            Assert.Equal(0, m.Riser);
            Assert.Equal(0, m.OutCutoff);
            Assert.Equal(0, m.InCutoff);
            Assert.Equal(0, m.InLowPass);
            Assert.Equal(BandGains.Full, m.OutBands);
            Assert.Equal(BandGains.Full, m.InBands);
            Assert.Equal(1, m.OutGain * m.OutGain + m.InGain * m.InGain, 6);
        }
    }

    [Fact]
    public void The_non_mixer_fallback_obeys_the_same_voice_limits()
    {
        var fade = new Transition(TimeSpan.FromSeconds(180), TimeSpan.Zero, CrossfadeShape.Even(TimeSpan.FromSeconds(20)));
        Assert.Equal(NaturalMix.UnknownBlend, NaturalMix.Fade(fade, null, null)!.Fade.TotalSeconds);
        Assert.Null(NaturalMix.Fade(fade, Voice(10, 200), Voice(0, 160)));
        Assert.InRange(NaturalMix.Fade(fade, Voice(10, 185), Voice(10, 160))!.Fade.TotalSeconds, 19, 20);
    }
}
