using MelodayMusic.Core.Playlists;
using MelodayMusic.Core.Taste;

namespace MelodayMusic.Core.Tests;

public class ScenesTests
{
    private sealed record Song(string Key, int? Year, HashSet<string> Tags);

    private static PlaylistCandidate<Song> Candidate(string key, int? year, string tag, string artist = "Someone") =>
        new(new Song(key, year, [GenreEssentials.Normalize(tag)]), key, artist, [1f, 0f]);

    private static Scene Named(string id) => Scenes.All.Single(s => s.Recipe.Id == id);

    private static List<TimedPlay> Plays(string prefix, int count, int artists) => Enumerable.Range(0, count)
        .Select(i => new TimedPlay(prefix + i, null, prefix + "artist" + i % artists, 12, DayOfWeek.Monday, 1, 1f)).ToList();

    private static HashSet<string> Keys(string prefix, int count) => Enumerable.Range(0, count).Select(i => prefix + i).ToHashSet();

    [Fact]
    public void Every_scene_is_complete_and_its_id_is_its_own()
    {
        var ids = Scenes.All.Select(s => s.Recipe.Id).ToList();
        var others = MadePlaylists.Recipes.Concat(Rotations.Recipes).Select(r => r.Id).Concat(BirthdayPlaylists.Ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Empty(ids.Intersect(others));
        Assert.Equal(ids.Count, Scenes.All.Select(s => s.Recipe.Title).Distinct().Count());
        Assert.All(Scenes.All, s =>
        {
            Assert.NotEmpty(s.Genres);
            Assert.DoesNotContain(string.Empty, s.Genres);
            Assert.True(s.FirstYear < s.LastYear);
            Assert.Same(s.Recipe, MadePlaylists.RecipeOf(MadePlaylists.KeyFor(s.Recipe)));
        });
    }

    [Fact]
    public void A_scene_takes_songs_with_its_tags_from_its_years()
    {
        var library = new[]
        {
            Candidate("in", 2004, "pop punk"), Candidate("late", 2020, "Pop Punk"), Candidate("other", 2004, "Disco"),
            Candidate("undated", null, "Emo"), Candidate("compilation", 2004, "Emo", "Various Artists"),
        };
        Assert.Equal(["in"], Scenes.Songs(Named("emo-phase"), library, s => s.Tags, s => s.Year).Select(c => c.Key));
    }

    [Fact]
    public void A_scene_without_years_keeps_undated_songs_and_cast_albums()
    {
        var library = new[] { Candidate("cast", null, "Show Tunes", "Various Artists") };
        Assert.Single(Scenes.Songs(Named("curtain-call"), library, s => s.Tags, s => s.Year));
    }

    [Fact]
    public void A_scene_needs_enough_plays_by_enough_artists()
    {
        var songs = Keys("emo", 50);
        Assert.NotNull(Scenes.Affinity(songs, 1000, [.. Plays("emo", 20, 5), .. Plays("else", 80, 20)]));
        Assert.Null(Scenes.Affinity(songs, 1000, [.. Plays("emo", 11, 5), .. Plays("else", 80, 20)]));
        Assert.Null(Scenes.Affinity(songs, 1000, [.. Plays("emo", 20, 3), .. Plays("else", 80, 20)]));
        Assert.Null(Scenes.Affinity(songs, 1000, [.. Plays("emo", 20, 5), .. Plays("else", 2000, 20)]));
        Assert.Null(Scenes.Affinity(songs, 1000, []));
    }

    [Fact]
    public void Owning_a_lot_of_a_scene_without_playing_it_is_not_enough()
    {
        var plays = new List<TimedPlay>([.. Plays("rock", 20, 5), .. Plays("else", 80, 20)]);
        Assert.Null(Scenes.Affinity(Keys("rock", 500), 1000, plays));
    }

    [Fact]
    public void A_small_scene_you_love_beats_a_big_one_you_play_as_much()
    {
        var plays = new List<TimedPlay>([.. Plays("small", 30, 5), .. Plays("big", 30, 5), .. Plays("else", 40, 20)]);
        Assert.True(Scenes.Affinity(Keys("small", 40), 1000, plays) > Scenes.Affinity(Keys("big", 300), 1000, plays));
    }
}
