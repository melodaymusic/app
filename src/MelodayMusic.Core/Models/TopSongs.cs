namespace MelodayMusic.Core.Models;

/// <summary>Fills Top Songs from Plex popularity, most-played hubs and listening history, in that order.</summary>
public static class TopSongs
{
    public const int Count = 10;

    /// <summary>Adds songs from <paramref name="source"/> to <paramref name="picked"/>, skipping titles already there; true once it's full.</summary>
    public static bool TopUp(List<Track> picked, IEnumerable<Track> source, int count = Count)
    {
        var seen = picked.Select(t => Key(t.Title)).ToHashSet();
        foreach (var track in source)
        {
            if (picked.Count >= count) break;
            if (string.IsNullOrWhiteSpace(track.Title) || !seen.Add(Key(track.Title))) continue;
            picked.Add(track);
        }
        return picked.Count >= count;
    }

    /// <summary>Merges the sources in order into one list of up to <paramref name="count"/> songs with distinct titles.</summary>
    public static List<Track> Pick(IEnumerable<IEnumerable<Track>> sources, int count = Count)
    {
        var picked = new List<Track>();
        foreach (var source in sources)
            if (TopUp(picked, source, count)) break;
        return picked;
    }

    private static string Key(string title) => title.Trim().ToLowerInvariant();
}
