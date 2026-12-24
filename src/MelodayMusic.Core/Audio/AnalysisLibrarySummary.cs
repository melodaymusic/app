namespace MelodayMusic.Core.Audio;

public readonly record struct AnalysisNote(bool HasBeat, double Bpm, int Key, double KeyConfidence, bool HasEnergy)
{
    public static AnalysisNote Of(AudioAnalysis a) => new(a.HasBeat, a.Bpm, a.Key, a.KeyConfidence, a.BeatEnergy.Count > 0);
}

public sealed record AnalysisLibrarySummary(int Total, int Complete, int Partial, int Tempos, double? AverageBpm,
    double? SlowestBpm, double? FastestBpm, int Keys, string? CommonKey, int BeatGrids, int EnergyProfiles)
{
    public double Percent => Total > 0 ? Math.Clamp(100.0 * Complete / Total, 0, 100) : 0;

    public static AnalysisLibrarySummary Create(int total, IEnumerable<(AudioAnalysis? Head, AudioAnalysis? Tail)> tracks) =>
        FromNotes(total, tracks.Select(t => (t.Head is { } h ? AnalysisNote.Of(h) : (AnalysisNote?)null, t.Tail is { } a ? AnalysisNote.Of(a) : (AnalysisNote?)null)));

    public static AnalysisLibrarySummary FromNotes(int total, IEnumerable<(AnalysisNote? Head, AnalysisNote? Tail)> tracks)
    {
        int complete = 0, partial = 0, tempos = 0, keys = 0, beats = 0, energy = 0;
        double sum = 0, slowest = double.PositiveInfinity, fastest = double.NegativeInfinity;
        Span<int> keyCounts = stackalloc int[24];
        keyCounts.Clear();
        foreach (var (head, tail) in tracks)
        {
            if (head is not null && tail is not null) complete++;
            else if (head is not null || tail is not null) partial++;
            if ((head ?? tail) is not { } note) continue;
            if (note.HasBeat) beats++;
            if (note.HasEnergy) energy++;
            if (note.HasBeat && double.IsFinite(note.Bpm))
            {
                tempos++; sum += note.Bpm;
                slowest = Math.Min(slowest, note.Bpm); fastest = Math.Max(fastest, note.Bpm);
            }
            if (note.Key is >= 0 and < 24 && note.KeyConfidence >= 0.2) { keys++; keyCounts[note.Key]++; }
        }
        var common = -1;
        for (var key = 0; key < keyCounts.Length; key++)
            if (keyCounts[key] > 0 && (common < 0 || keyCounts[key] > keyCounts[common])) common = key;
        return new(Math.Max(0, total), complete, partial, tempos,
            tempos > 0 ? sum / tempos : null, tempos > 0 ? slowest : null, tempos > 0 ? fastest : null,
            keys, common < 0 ? null : AudioAnalysis.KeyName(common), beats, energy);
    }
}
