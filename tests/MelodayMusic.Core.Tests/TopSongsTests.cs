using MelodayMusic.Core.Models;

namespace MelodayMusic.Core.Tests;

public class TopSongsTests
{
    private static Track Song(string title, string key = "") => new() { Title = title, RatingKey = key == "" ? title : key };

    private static IEnumerable<Track> Songs(string prefix, int count) => Enumerable.Range(1, count).Select(i => Song($"{prefix} {i}"));

    [Fact]
    public void A_short_popular_list_is_topped_up_from_later_sources()
    {
        var popular = Songs("Hit", 4);
        var played = Songs("Played", 3);
        var own = Songs("Deep cut", 40);

        var picked = TopSongs.Pick([popular, played, own]);

        Assert.Equal(10, picked.Count);
        Assert.Equal(["Hit 1", "Hit 2", "Hit 3", "Hit 4", "Played 1", "Played 2", "Played 3", "Deep cut 1", "Deep cut 2", "Deep cut 3"],
            picked.Select(t => t.Title));
    }

    [Fact]
    public void Repeated_titles_count_once_across_sources()
    {
        Track[] popular = [Song("Midnight", "a"), Song("midnight ", "b"), Song("Sunrise", "c")];
        Track[] own = [Song("Sunrise", "d"), Song("Noon", "e")];

        var picked = TopSongs.Pick([popular, own]);

        Assert.Equal(["a", "c", "e"], picked.Select(t => t.RatingKey));
    }

    [Fact]
    public void Stops_at_ten_and_reports_full()
    {
        var picked = new List<Track>();
        Assert.True(TopSongs.TopUp(picked, Songs("Hit", 25)));
        Assert.Equal(10, picked.Count);
        Assert.True(TopSongs.TopUp(picked, Songs("More", 5)));
        Assert.Equal(10, picked.Count);
    }

    [Fact]
    public void An_artist_with_few_songs_gets_what_there_is()
    {
        var picked = TopSongs.Pick([[], Songs("Only", 3)]);
        Assert.Equal(3, picked.Count);
    }
}
