using MelodayMusic.Core.Audio;
using MelodayMusic.Core.Models;

namespace MelodayMusic.Core.Radio;

public static class StationSound
{
    public static string? Query(Station station) => station.StationKind switch
    {
        StationKind.Chill => "relaxed",
        StationKind.Club => "dance floor",
        StationKind.Genre or StationKind.Style or StationKind.Mood => station.Title.EndsWith(" Radio", StringComparison.OrdinalIgnoreCase)
            ? station.Title[..^6] : station.Title,
        _ => null,
    };

    // A negative fit is a veto, even if an artist's tags or the listener's taste favour the song.
    // Null means the fingerprint has no clear answer; the station's metadata pool can fill in.
    public static double? Fit(StationKind kind, SoundDescription sound, SoundQuery? query = null)
    {
        double? Word(string category, Func<string, bool> matches) => sound[category] is { Clear: true, Top: { } top }
            ? matches(top.Label) ? top.Confidence : -1 : null;
        var energy = sound.Energy;
        var energyWord = sound["energy"] is { Clear: true, Top: { } top } ? top.Label : null;
        if (kind == StationKind.Chill)
        {
            if (energy == NicheEnergy.High || energyWord is "Energetic" or "Intense") return -1;
            if (sound["mood"] is { Clear: true, Top.Label: "Aggressive" or "Angry" or "Tense" }) return -1;
            if (energy == NicheEnergy.Low || energyWord is "Very Calm" or "Relaxed") return sound.Bands.GetValueOrDefault("Low", 0.5);
            var calm = new[] { Word("mood", StationVibes.IsChillMood), Word("genre", StationVibes.IsChillGenre),
                Word("style", StationVibes.IsChillGenre), Word("setting", s => s is "Chill Out" or "Sleep" or "Meditation" or "Focus") };
            return calm.Where(f => f > 0).Max();
        }
        if (kind == StationKind.Club)
        {
            if (energy == NicheEnergy.Low || energyWord is "Very Calm" or "Relaxed") return -1;
            var genre = Word("genre", StationVibes.IsClubGenre);
            var style = Word("style", StationVibes.IsClubGenre);
            if (genre > 0 || style > 0) return Math.Max(genre ?? 0, style ?? 0);
            if (genre < 0) return -1;
            var setting = Word("setting", s => s is "Dance Floor" or "Party");
            return setting > 0 ? setting : null;
        }
        if (query is not { IsEmpty: false, Unknown.Count: 0 }) return null;
        if (kind is not (StationKind.Genre or StationKind.Style or StationKind.Mood)) return null;
        var groups = query.Terms.Where(t => t.Category is "genre" or "style" or "mood" or "energy")
            .GroupBy(t => t.Category).ToList();
        var matches = groups.Select(g => Word(g.Key, label => g.Any(t => t.Label.Equals(label, StringComparison.OrdinalIgnoreCase)))).ToList();
        return matches.Any(f => f < 0) ? -1 : matches.Where(f => f > 0).DefaultIfEmpty(null).Average();
    }

    public static IReadOnlyList<Track> Select(IEnumerable<Track> metadata, IEnumerable<Track> heard,
        IReadOnlyDictionary<string, double?> fits)
    {
        var tagged = metadata.ToList();
        var keys = tagged.Select(t => t.RatingKey).ToHashSet(StringComparer.Ordinal);
        return tagged.Concat(heard).DistinctBy(t => t.RatingKey)
            .Where(t => fits.GetValueOrDefault(t.RatingKey) is { } fit ? fit >= 0 : keys.Contains(t.RatingKey)).ToList();
    }
}
