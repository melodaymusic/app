namespace MelodayMusic.Core.Trends;

// An artist shown on a sticker's details, with a song of theirs so the app can find their picture and page.
public sealed record EvidenceArtist(string Name, string ExampleTrack, string Note);

// What earned a sticker: the songs, albums or artists behind it.
public sealed record StickerEvidence(string Heading, IReadOnlyList<string> Tracks, IReadOnlyList<string> Albums, IReadOnlyList<EvidenceArtist> Artists)
{
    public bool IsEmpty => Tracks.Count == 0 && Albums.Count == 0 && Artists.Count == 0;
}

public enum HoloKind
{
    AlbumOfTheMonth,
    ArtistOfTheYear,
}

// A holographic sticker for the album: your most-played album of a month, or artist of a year, with its cover or photo.
// Key is the album's rating key or the artist's name; ExampleTrack finds the artist's picture.
public sealed record ListeningHolo(HoloKind Kind, DateOnly Period, string Key, string ExampleTrack, string Name, int Plays);

public static partial class Badges
{
    private const int EvidenceSongs = 12;
    public const int AlbumOfTheMonthPlays = 8;
    public const int ArtistOfTheYearPlays = 30;

    private static StickerEvidence Songs(string heading, IEnumerable<LoggedPlay> plays, bool inOrder = false) =>
        new(heading, inOrder ? plays.Select(p => p.Track).Distinct().Take(EvidenceSongs * 2).ToList() : Top(plays), [], []);

    private static StickerEvidence Artists(string heading, IEnumerable<LoggedPlay> plays, IEnumerable<(string Name, string Note)> artists)
    {
        var list = plays as List<LoggedPlay> ?? plays.ToList();
        return new(heading, [], [], artists.Select(a => (a, Example: Example(list, a.Name)))
            .Where(x => x.Example is not null).Select(x => new EvidenceArtist(x.a.Name, x.Example!, x.a.Note)).Take(EvidenceSongs).ToList());
    }

    private static StickerEvidence AlbumEvidence(string heading, IEnumerable<List<LoggedPlay>> albums) =>
        new(heading, [], albums.Select(a => a[0].Album!).Distinct().Take(EvidenceSongs).ToList(), []);

    // Your most-played album of every finished month, and most-played artist of every finished year, newest first.
    public static IReadOnlyList<ListeningHolo> Holos(Context c, DateTimeOffset now)
    {
        var holos = new List<ListeningHolo>();
        var thisMonth = new DateOnly(now.Year, now.Month, 1);
        foreach (var month in c.Plays.GroupBy(p => new DateOnly(p.At.Year, p.At.Month, 1)).Where(g => g.Key < thisMonth))
        {
            var top = month.Where(p => !string.IsNullOrEmpty(p.Album)).GroupBy(p => p.Album!)
                .Where(g => g.Select(p => p.Track).Distinct().Count() >= 3)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault();
            if (top is null || top.Count() < AlbumOfTheMonthPlays) continue;
            var example = top.GroupBy(p => p.Track).MaxBy(g => g.Count())!.Key;
            holos.Add(new ListeningHolo(HoloKind.AlbumOfTheMonth, month.Key, top.Key, example, top.First().Artist ?? "", top.Count()));
        }
        foreach (var year in c.Plays.GroupBy(p => p.At.Year).Where(g => g.Key < now.Year))
        {
            var top = year.Where(p => ListeningTrends.ArtistOf(p) is not null).GroupBy(p => ListeningTrends.ArtistOf(p)!, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (top is null || top.Count() < ArtistOfTheYearPlays) continue;
            var example = top.GroupBy(p => p.Track).MaxBy(g => g.Count())!.Key;
            holos.Add(new ListeningHolo(HoloKind.ArtistOfTheYear, new DateOnly(year.Key, 1, 1), top.Key, example, top.First().Artist!.Trim(), top.Count()));
        }
        return holos.OrderByDescending(b => b.Period).ThenBy(b => b.Kind).ToList();
    }

    private static List<string> Top(IEnumerable<LoggedPlay> plays) =>
        plays.GroupBy(p => p.Track).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(p => p.At))
            .Select(g => g.Key).Take(EvidenceSongs).ToList();

    private static string? Example(List<LoggedPlay> plays, string artist) =>
        plays.Where(p => string.Equals(ListeningTrends.ArtistOf(p), artist, StringComparison.OrdinalIgnoreCase))
            .GroupBy(p => p.Track).MaxBy(g => g.Count())?.Key;

    private static List<List<LoggedPlay>> SessionGroups(List<LoggedPlay> plays)
    {
        var groups = new List<List<LoggedPlay>>();
        DateTimeOffset end = default;
        foreach (var p in plays)
        {
            if (groups.Count == 0 || p.At - end > ListeningTrends.SessionGap) groups.Add([]);
            groups[^1].Add(p);
            var finish = p.At + TimeSpan.FromSeconds(p.Seconds);
            if (finish > end) end = finish;
        }
        return groups;
    }
}
