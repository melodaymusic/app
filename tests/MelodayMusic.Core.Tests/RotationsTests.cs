using MelodayMusic.Core.Playlists;
using Xunit;

namespace MelodayMusic.Core.Tests;

public class RotationsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Week = new(2026, 12, 7);

    private static IEnumerable<RotationPlay> Plays(string key, string artist, int count, int daysAgo, bool chosen = true, int spacingDays = 0) =>
        Enumerable.Range(0, count).Select(i => new RotationPlay(key, artist, Now.AddDays(-daysAgo - i * spacingDays).AddHours(-i), chosen));

    private static RotationSong Song(string key, string artist = "A", double fit = 0, bool close = true, bool saved = false) =>
        new(key, artist, "rec-" + key, fit, close, saved);

    private static Func<string, RotationSong?> Lookup(Dictionary<string, string> artists) =>
        k => artists.TryGetValue(k, out var a) ? Song(k, a) : null;

    private static RotationEdition Edition(int weeksAgo, string id, params string[] keys) =>
        new(Week.AddDays(-7 * weeksAgo), Now.AddDays(-7 * weeksAgo), new Dictionary<string, IReadOnlyList<string>> { [id] = keys });

    private static RotationList Obsessions(IEnumerable<RotationPlay> plays, Dictionary<string, string> artists, params RotationEdition[] past) =>
        Rotations.PickObsessions(new Rotations.Listening(plays), past, Now, Week, Lookup(artists), new HashSet<string>(), new HashSet<string>());

    [Fact]
    public void Obsessions_take_three_plays_this_month_and_rank_this_weeks_plays_double()
    {
        var plays = Plays("old", "X", 5, 20).Concat(Plays("hot", "Y", 4, 1)).Concat(Plays("two", "Z", 2, 20));
        var list = Obsessions(plays, new() { ["old"] = "X", ["hot"] = "Y", ["two"] = "Z" });
        Assert.Equal("hot", list.Keys[0]);
        Assert.Contains("old", list.Keys);
        Assert.DoesNotContain("two", list.Keys.Take(2));
    }

    [Fact]
    public void Plays_the_app_chose_for_you_do_not_count_toward_obsessions()
    {
        var plays = Plays("auto", "X", 6, 1, chosen: false).Concat(Plays("mine", "Y", 3, 2));
        var list = Obsessions(plays, new() { ["auto"] = "X", ["mine"] = "Y" });
        Assert.Equal(["mine"], list.Keys);
    }

    [Fact]
    public void Obsessions_hold_three_songs_per_artist_at_most()
    {
        var artists = Enumerable.Range(0, 5).ToDictionary(i => $"s{i}", _ => "Same");
        var plays = artists.Keys.SelectMany(k => Plays(k, "Same", 4, 2));
        Assert.Equal(3, Obsessions(plays, artists).Keys.Count);
    }

    [Fact]
    public void A_returning_song_needs_three_fresh_plays_since_the_last_refresh()
    {
        var artists = new Dictionary<string, string> { ["kept"] = "X", ["faded"] = "Y" };
        var plays = Plays("kept", "X", 3, 1).Concat(Plays("faded", "Y", 2, 1)).Concat(Plays("faded", "Y", 5, 10));
        var list = Obsessions(plays, artists, Edition(1, Rotations.Obsessions, "kept", "faded"));
        Assert.Contains("kept", list.Keys);
        Assert.DoesNotContain("faded", list.Keys);
    }

    [Fact]
    public void After_three_weeks_running_a_song_needs_five_fresh_plays()
    {
        var artists = new Dictionary<string, string> { ["long"] = "X" };
        var past = new[] { Edition(1, Rotations.Obsessions, "long"), Edition(2, Rotations.Obsessions, "long"), Edition(3, Rotations.Obsessions, "long") };
        Assert.Empty(Obsessions(Plays("long", "X", 4, 1), artists, past).Keys);
        Assert.Equal(["long"], Obsessions(Plays("long", "X", 5, 1), artists, past).Keys);
    }

    [Fact]
    public void A_song_that_dropped_off_rests_for_two_weeks()
    {
        var artists = new Dictionary<string, string> { ["rest"] = "X" };
        var plays = Plays("rest", "X", 6, 1);
        Assert.Empty(Obsessions(plays, artists, Edition(2, Rotations.Obsessions, "rest"), Edition(1, Rotations.Obsessions)).Keys);
        Assert.Equal(["rest"], Obsessions(plays, artists, Edition(3, Rotations.Obsessions, "rest")).Keys);
    }

    [Fact]
    public void Obsessions_fall_back_and_say_which_rule_gave()
    {
        var list = Obsessions(Plays("pair", "X", 1, 2).Concat(Plays("pair", "X", 1, 20)), new() { ["pair"] = "X" });
        Assert.Equal(["pair"], list.Keys);
        Assert.Contains(list.Relaxed, r => r.Contains("2 plays"));
    }

    private static RotationList Echo(IEnumerable<RotationPlay> plays, Dictionary<string, string> artists, params RotationEdition[] past) =>
        Rotations.PickEchoChamber(new Rotations.Listening(plays), past, Now, Week, Lookup(artists), new HashSet<string>(), new HashSet<string>());

    // Ten plays a month apart, the first three years ago.
    private static IEnumerable<RotationPlay> Favourite(string key, string artist, int plays = 10, int firstDaysAgo = 1100) =>
        Enumerable.Range(0, plays).Select(i => new RotationPlay(key, artist, Now.AddDays(-firstDaysAgo + i * 31), true));

    [Fact]
    public void Echo_chamber_takes_old_favourites_not_heard_this_month()
    {
        var artists = new Dictionary<string, string> { ["old"] = "X", ["recent"] = "Y", ["young"] = "Z" };
        var plays = Favourite("old", "X").Concat(Favourite("recent", "Y")).Concat(Plays("recent", "Y", 1, 3)).Concat(Favourite("young", "Z", firstDaysAgo: 400));
        var list = Echo(plays, artists);
        Assert.Equal("old", list.Keys[0]);
        Assert.DoesNotContain("recent", list.Keys);
    }

    [Fact]
    public void Echo_chamber_never_repeats_a_week_and_rests_songs_for_eight_weeks()
    {
        var artists = new Dictionary<string, string> { ["old"] = "X" };
        Assert.Empty(Echo(Favourite("old", "X"), artists, Edition(1, Rotations.EchoChamber, "old")).Keys);
        var rested = Echo(Favourite("old", "X"), artists, Edition(5, Rotations.EchoChamber, "old"));
        Assert.Equal(["old"], rested.Keys);
        Assert.Contains(rested.Relaxed, r => r.Contains("4 weeks"));
        Assert.Empty(Echo(Favourite("old", "X"), artists, Edition(8, Rotations.EchoChamber, "old")).Relaxed);
    }

    [Fact]
    public void Echo_chamber_needs_three_separate_months()
    {
        var plays = Enumerable.Range(0, 12).Select(i => new RotationPlay("binge", "X", Now.AddDays(-1000).AddHours(i), true));
        Assert.Empty(Echo(plays, new() { ["binge"] = "X" }).Keys);
    }

    private static RotationList Discover(IEnumerable<RotationPlay> plays, IEnumerable<RotationSong> songs, params RotationEdition[] past) =>
        Rotations.PickDiscoveries(new Rotations.Listening(plays), past, Week, songs, new HashSet<string>(), new HashSet<string>());

    [Fact]
    public void Discoveries_leave_out_played_and_saved_songs_and_aim_for_new_artists()
    {
        var known = Plays("heard", "Known", 1, 400);
        var songs = new List<RotationSong> { Song("heard", "Known", 9), Song("saved", "Other", 8, saved: true) };
        songs.AddRange(Enumerable.Range(0, 20).Select(i => Song($"k{i}", "Known", 5 + i)));
        songs.AddRange(Enumerable.Range(0, 40).Select(i => Song($"n{i}", $"New {i}", 1)));
        var list = Discover(known, songs);
        Assert.Equal(Rotations.Length, list.Keys.Count);
        Assert.DoesNotContain("heard", list.Keys);
        Assert.DoesNotContain("saved", list.Keys);
        Assert.True(list.Keys.Count(k => k.StartsWith('n')) >= 15);
        Assert.True(list.Keys.Count(k => k.StartsWith('k')) <= 2);
    }

    [Fact]
    public void Discoveries_rest_unplayed_songs_for_26_weeks_and_take_the_longest_waiting_first()
    {
        var songs = Enumerable.Range(0, 3).Select(i => Song($"s{i}", $"Artist {i}", 1)).ToList();
        var list = Discover([], songs, Edition(30, Rotations.Discoveries, "s0"), Edition(14, Rotations.Discoveries, "s1"), Edition(1, Rotations.Discoveries, "s2"));
        Assert.Equal(["s0", "s1"], list.Keys);
        Assert.Contains(list.Relaxed, r => r.Contains("13"));
    }

    [Fact]
    public void The_three_lists_share_no_song_or_recording()
    {
        var keys = new HashSet<string>();
        var recordings = new HashSet<string>();
        var plays = Favourite("both", "X").Concat(Plays("both", "X", 3, 40)).ToList();
        var listening = new Rotations.Listening(plays);
        var lookup = Lookup(new() { ["both"] = "X" });
        var echo = Rotations.PickEchoChamber(listening, [], Now, Week, lookup, keys, recordings);
        var obsessions = Rotations.PickObsessions(listening, [], Now, Week, lookup, keys, recordings);
        Assert.Equal(["both"], echo.Keys);
        Assert.Empty(obsessions.Keys);
        var copy = new RotationSong("copy", "X", "rec-both");
        Assert.Empty(Rotations.PickDiscoveries(new Rotations.Listening([]), [], Week, [copy], keys, recordings).Keys);
    }

    [Fact]
    public void A_plex_play_that_matches_a_logged_play_is_counted_once()
    {
        var logged = new[] { new RotationPlay("t", "X", Now, false) };
        var plex = new (string, string?, DateTimeOffset, long?)[] { ("t", "X", Now.AddMinutes(4), 240_000L), ("t", "X", Now.AddDays(-3), 240_000L) };
        var combined = Rotations.Combine(logged, plex);
        Assert.Equal(2, combined.Count);
        Assert.Single(combined, p => p.Deliberate);
    }
}
