using MelodayMusic.Core.Models;

namespace MelodayMusic.Core.Meloday;

public static class MelodayCurator
{
    public const int MaxTracks = 50;
    public const int ArtistLimit = 3;
    public const int ArtistGap = 3;

    public static IReadOnlyList<string> DefaultSkippedGenres { get; } = ["NoMeloday", "Christmas", "Soundtrack", "Lofi", "Chillwave"];

    public static bool IsSkipped(IEnumerable<string> genres, IReadOnlyCollection<string> skipped) =>
        skipped.Count > 0 && genres.Any(g => skipped.Any(s => g.Contains(s, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// Orders items by a weighted draw: higher scores tend to come first, but each draw comes out different, so a
    /// mix made for the same time next week isn't a copy. Higher sharpness sticks closer to the scores.
    /// </summary>
    public static IEnumerable<T> Draw<T>(IEnumerable<T> items, Func<T, double> score, Random random, double sharpness = 2.5) =>
        items.Select(t => (Item: t, Key: Math.Log(random.NextDouble() + 1e-12) / Math.Exp(sharpness * score(t))))
            .OrderByDescending(x => x.Key)
            .Select(x => x.Item);

    public static string ArtistOf(Track t) => (t.ArtistTitle ?? t.TrackArtist ?? string.Empty).ToLowerInvariant();

    public static List<Track> CapArtists(IEnumerable<Track> tracks, int limit = ArtistLimit, Dictionary<string, int>? counts = null)
    {
        counts ??= new Dictionary<string, int>(StringComparer.Ordinal);
        var kept = new List<Track>();
        foreach (var t in tracks)
        {
            var artist = ArtistOf(t);
            if (counts.GetValueOrDefault(artist) >= limit) continue;
            kept.Add(t);
            counts[artist] = counts.GetValueOrDefault(artist) + 1;
        }
        return kept;
    }

    public static List<Track> SpreadArtists(IReadOnlyList<Track> tracks, int minGap = ArtistGap)
    {
        var pool = tracks.ToList();
        var result = new List<Track>(pool.Count);
        var recent = new List<string>();
        while (pool.Count > 0)
        {
            var window = recent.Skip(Math.Max(0, recent.Count - minGap)).ToHashSet(StringComparer.Ordinal);
            var index = pool.FindIndex(t => !window.Contains(ArtistOf(t)));
            if (index < 0) index = 0;
            var chosen = pool[index];
            pool.RemoveAt(index);
            result.Add(chosen);
            recent.Add(ArtistOf(chosen));
        }
        return result;
    }

    public static List<Track> Pathfind(IReadOnlyList<Track> pool, IReadOnlyDictionary<string, IReadOnlyList<string>> similar, int maxTracks = MaxTracks)
    {
        if (pool.Count == 0) return [];
        var remaining = pool.Skip(1).ToList();
        var inPool = pool.Select(p => p.RatingKey).ToHashSet(StringComparer.Ordinal);
        var ranks = pool.DistinctBy(t => t.RatingKey).ToDictionary(t => t.RatingKey, t =>
        {
            var map = new Dictionary<string, int>(StringComparer.Ordinal);
            var list = similar.GetValueOrDefault(t.RatingKey) ?? [];
            for (var i = 0; i < list.Count; i++)
                if (inPool.Contains(list[i])) map.TryAdd(list[i], i);
            return map;
        }, StringComparer.Ordinal);

        var current = pool[0];
        var ordered = new List<Track> { current };
        while (remaining.Count > 0 && ordered.Count < maxTracks)
        {
            var near = ranks.GetValueOrDefault(current.RatingKey) ?? [];
            var next = remaining.MinBy(t => near.GetValueOrDefault(t.RatingKey, 999))!;
            remaining.Remove(next);
            ordered.Add(next);
            current = next;
        }
        return ordered;
    }
}
