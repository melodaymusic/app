using MelodayMusic.Core.Audio;

namespace MelodayMusic.Core.Tests;

public class AnalysisLibrarySummaryTests
{
    [Fact]
    public void Summarising_a_large_library_does_not_allocate_arrays_for_every_song()
    {
        var note = new AnalysisNote(true, 120, 0, 0.8, true);
        var rows = Enumerable.Repeat<(AnalysisNote? Head, AnalysisNote? Tail)>((note, note), 40_000).ToArray();
        AnalysisLibrarySummary.FromNotes(rows.Length, rows);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var summary = AnalysisLibrarySummary.FromNotes(rows.Length, rows);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(40_000, summary.Complete);
        Assert.Equal(120, summary.AverageBpm);
        Assert.True(allocated < 16_384, $"Allocated {allocated:N0} bytes while summarising 40,000 songs.");
    }

    private static AudioAnalysis Feature(double bpm, int key = 0) => new()
    {
        Bpm = bpm, TempoConfidence = 0.8, Beats = Enumerable.Range(0, 10).Select(i => (double)i).ToArray(),
        Key = key, KeyConfidence = 0.8, BeatEnergy = [-3, -1]
    };

    [Fact]
    public void CoverageCountsCompleteTracksAndStatsDoNotDoubleCountWindows()
    {
        var summary = AnalysisLibrarySummary.Create(4, [(Feature(100), Feature(150)), (Feature(120), null), (null, null)]);
        Assert.Equal(25, summary.Percent);
        Assert.Equal(1, summary.Complete);
        Assert.Equal(1, summary.Partial);
        Assert.Equal(110, summary.AverageBpm);
        Assert.Equal(2, summary.Keys);
        Assert.Equal("C", summary.CommonKey);
        Assert.Equal(2, summary.EnergyProfiles);
    }

    [Fact]
    public void UnknownOrUnreliableFeaturesAreNotReportedAsLearnedTempoOrKey()
    {
        var summary = AnalysisLibrarySummary.Create(1, [(new AudioAnalysis { Bpm = 130, Key = 5 }, new AudioAnalysis())]);
        Assert.Equal(100, summary.Percent);
        Assert.Equal(0, summary.Tempos);
        Assert.Equal(0, summary.Keys);
        Assert.Null(summary.AverageBpm);
        Assert.Null(summary.CommonKey);
        Assert.Equal(0, AnalysisLibrarySummary.Create(0, []).Percent);
    }
}
