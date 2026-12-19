using MelodayMusic.Core.Audio;

namespace MelodayMusic.Core.Playback;

/// <summary>Uncoloured blends, using vocal boundaries and a conservative, locally steady beat grid.</summary>
public static class NaturalMix
{
    public const double MaxRateChange = 0.03;
    public const double LongestBlend = 24;
    public const double UnknownBlend = 1.5;
    private const double VoiceGuard = 0.75;

    public static Transition? Fade(Transition? source, VocalSpan? outgoing, VocalSpan? incoming)
    {
        if (source is null) return null;
        var end = (source.StartAt + source.Fade).TotalSeconds;
        var length = Math.Min(source.Fade.TotalSeconds, Room(end, source.IncomingStart.TotalSeconds, outgoing, incoming, 1, 1));
        return length < 0.25 ? null : new Transition(TimeSpan.FromSeconds(end - length), source.IncomingStart,
            CrossfadeShape.Even(TimeSpan.FromSeconds(length)));
    }

    public static BeatMixPlan? Plan(Transition? loudness, AudioAnalysis? outgoing, AudioAnalysis? incoming,
        TimeSpan outgoingDuration, TimeSpan incomingDuration, VocalSpan? outVocals = null, VocalSpan? inVocals = null,
        TimeSpan? notBefore = null)
    {
        var end = loudness is not null ? (loudness.StartAt + loudness.Fade).TotalSeconds
            : outgoing is not null ? Math.Min(outgoingDuration.TotalSeconds, BeatMix.SoundEnd(outgoing)) : outgoingDuration.TotalSeconds;
        var entry = loudness?.IncomingStart.TotalSeconds ?? (incoming is not null ? BeatMix.SoundStart(incoming) : 0);
        var earliest = Math.Max(0, notBefore?.TotalSeconds ?? 0);
        if (!double.IsFinite(end) || !double.IsFinite(entry) || end <= earliest || entry < 0 || incomingDuration.TotalSeconds <= entry) return null;

        double outRate = 1, inRate = 1;
        var matched = false;
        var outPeriod = SteadyPeriod(outgoing);
        var inPeriod = SteadyPeriod(incoming);
        if (outPeriod is { } a && inPeriod is { } b)
        {
            // Local periods, rather than a whole-song BPM estimate, keep the overlap from drifting.
            var ratio = b / a;
            var meet = Math.Sqrt(ratio);
            if (double.IsFinite(meet) && Math.Max(Math.Abs(meet - 1), Math.Abs(1 / meet - 1)) <= MaxRateChange)
            {
                outRate = 1 / meet;
                inRate = meet;
                matched = true;
                // Align starts without skipping an instrumental intro to reach a later energy peak.
                if (incoming!.DownbeatAtOrAfter(entry) is { } first && first - entry <= incoming.BeatPeriod)
                    entry = first;
            }
        }

        double Length() => Math.Min(Math.Min(LongestBlend, Room(end, entry, outVocals, inVocals, outRate, inRate)),
            Math.Min((end - earliest) / outRate, (incomingDuration.TotalSeconds - entry) / inRate));
        var length = Length();
        if (outPeriod is not null && inPeriod is not null && !matched) length = Math.Min(length, 4);
        if (outgoing is { KeyConfidence: >= 0.5 } && incoming is { KeyConfidence: >= 0.5 }
            && AudioAnalysis.KeyHarmony(outgoing.Key, incoming.Key) < 0.55) length = Math.Min(length, 4);
        // Tiny fades don't benefit from a tempo excursion or a late jump onto a beat grid.
        if (length < 4)
        {
            outRate = inRate = 1;
            matched = false;
            entry = loudness?.IncomingStart.TotalSeconds ?? (incoming is not null ? BeatMix.SoundStart(incoming) : 0);
            length = Math.Min(length, Length());
        }
        if (length < 0.25) return null;
        var start = end - length * outRate;
        if (matched)
        {
            // Move forward to a downbeat; never lengthen a blend past its safe vocal boundary.
            var aligned = outgoing!.DownbeatAtOrAfter(start);
            if (aligned is { } at && end - at >= 4 * outRate)
            {
                start = at;
                length = (end - start) / outRate;
            }
            else
            {
                matched = false;
                outRate = inRate = 1;
                length = Math.Min(length, Length());
                start = end - length;
            }
        }
        return new BeatMixPlan
        {
            StartAt = TimeSpan.FromSeconds(start), IncomingStart = TimeSpan.FromSeconds(entry),
            Shape = CrossfadeShape.Even(TimeSpan.FromSeconds(length)), Style = MixStyle.Blend,
            TempoRatio = inRate, OutRate = outRate, BeatMatched = matched,
            LeadIn = matched ? TimeSpan.FromSeconds(Math.Min(8, Math.Max(0, start - earliest))) : TimeSpan.Zero,
            RampBack = matched ? TimeSpan.FromSeconds(8) : TimeSpan.Zero,
            Summary = $"plain {length:0.0} s blend at {start:0.0} s" + (matched ? $", tempo ×{outRate:0.000} out / ×{inRate:0.000} in" : ", original tempo"),
        };
    }

    private static double Room(double end, double entry, VocalSpan? outgoing, VocalSpan? incoming, double outRate, double inRate)
    {
        if (outgoing is null && incoming is null) return UnknownBlend;
        var outro = outgoing is not null ? Math.Max(0, end - outgoing.LastEnd.TotalSeconds) / outRate : 0;
        var intro = incoming is not null ? Math.Max(0, incoming.First.TotalSeconds - entry) / inRate : 0;
        return Math.Max(0, outro + intro - VoiceGuard);
    }

    private static double? SteadyPeriod(AudioAnalysis? analysis)
    {
        if (analysis is not { HasBeat: true, TempoConfidence: >= 0.65 } || analysis.Beats.Count < 16) return null;
        var period = (analysis.Beats[^1] - analysis.Beats[0]) / (analysis.Beats.Count - 1);
        if (!double.IsFinite(period) || period <= 0) return null;
        for (var i = 1; i < analysis.Beats.Count; i++)
            if (!double.IsFinite(analysis.Beats[i]) || Math.Abs(analysis.Beats[i] - analysis.Beats[i - 1] - period) > period * 0.04) return null;
        return period;
    }
}
