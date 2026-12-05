using System.Net;
using MelodayMusic.Core.Caching;
using MelodayMusic.Core.Meloday;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;
using MelodayMusic.Core.Taste;
using Microsoft.Extensions.Logging.Abstractions;

namespace MelodayMusic.Core.Tests;

public class MelodayTests
{
    private static Track T(string key, string title, string artist, string? album = null, long ms = 200_000, double? rating = null, string? albumKey = null) =>
        new() { RatingKey = key, Title = title, ArtistTitle = artist, AlbumTitle = album, DurationMs = ms, UserRating = rating, AlbumRatingKey = albumKey };

    private static string MapFile(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MelodayMusic.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "src", "MelodayMusic.App", "Assets", "Meloday", name);
    }

    [Fact]
    public void Bundled_mood_map_gives_every_mood_descriptors()
    {
        var map = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(MapFile("moodmap.json")));
        Assert.NotNull(map);
        Assert.True(map!.Count > 100);
        Assert.All(map, kv => Assert.True(kv.Value.Count > 0 && kv.Value.All(d => !string.IsNullOrWhiteSpace(d)), kv.Key));
    }

    private static Dictionary<string, string[]> Bundled(string name) =>
        new(System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(MapFile(name)))!, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void A_Meloday_is_named_from_the_bundled_mood_and_era_maps()
    {
        var moods = Bundled("moodmap.json");
        var eras = Bundled("eramap.json");
        var now = new DateTime(2026, 9, 28, 21, 0, 0);
        var period = MelodayPeriods.At(now);
        var tags = new AlbumTags(new HashSet<string> { "Pop" }, new HashSet<string> { "dreamy" }, 2013);
        var tracks = Enumerable.Range(0, 10).Select(i => T($"{i}", $"Song {i}", "Artist")).ToList();
        for (var seed = 0; seed < 40; seed++)
        {
            var name = MelodayNaming.Name(period, tracks, _ => tags, moods, eras, new Random(seed), now, "Alex");
            Assert.Contains(name.Descriptor, moods["Dreamy"]);
            Assert.Contains(name.EraLabel, eras["2010s"]);
            Assert.True(name.Title.Contains(name.EraLabel!) || name.Title.Contains(name.Descriptor), name.Title);
        }
    }

    [Fact]
    public void Bundled_mood_map_keeps_every_mood_stocked_and_skips_unkind_words()
    {
        var moods = Bundled("moodmap.json");
        Assert.All(moods, kv => Assert.True(kv.Value.Length >= 5, kv.Key));
        string[] never = ["Sobbing", "Wretched", "Neurotic", "Unfriendly", "Lewd", "Smutty", "Satanic", "Nationalist", "Intoxicated", "Grief-stricken", "Foolish", "Tacky", "Corpse-like", "Depressed"];
        Assert.DoesNotContain(moods.Values.SelectMany(v => v), w => never.Contains(w));
    }

    [Fact]
    public void Meloday_names_dont_repeat_recent_ones()
    {
        var moods = Bundled("moodmap.json");
        var eras = Bundled("eramap.json");
        var now = new DateTime(2026, 9, 28, 21, 0, 0);
        var tags = new AlbumTags(new HashSet<string> { "Indie Rock" }, new HashSet<string> { "Wistful", "Bittersweet" }, null);
        var tracks = Enumerable.Range(0, 10).Select(i => T($"{i}", $"Song {i}", "Artist")).ToList();
        var recent = new List<string>();
        for (var i = 0; i < 20; i++)
        {
            var at = now.AddHours(i * 3);
            var name = MelodayNaming.Name(MelodayPeriods.At(at), tracks, _ => tags, moods, eras, new Random(7), at, "Alex", recent);
            var phrase = MelodayNaming.Phrase(name.Title);
            Assert.DoesNotContain(recent, r => MelodayNaming.Phrase(r).Equals(phrase, StringComparison.OrdinalIgnoreCase));
            recent.Insert(0, name.Title);
        }
    }

    [Theory]
    [InlineData("Funky", "Funk", true)]
    [InlineData("Grungy", "Grunge", true)]
    [InlineData("Alt", "Alternative Rock", true)]
    [InlineData("Soulful", "Neo-Soul", true)]
    [InlineData("Wistful", "Indie Rock", false)]
    [InlineData("Cassette", "Synth-Pop", false)]
    public void Name_words_that_echo_the_genre_are_caught(string word, string genre, bool clashes) =>
        Assert.Equal(clashes, MelodayNaming.Clashes(word, genre));

    [Fact]
    public void Era_and_mood_words_never_echo_the_genre_or_the_time_of_day()
    {
        var eras = Bundled("eramap.json");
        var moods = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) { ["Funky"] = ["Funky", "Moonlit", "Midnight", "Strutting"] };
        var morning = new DateTime(2026, 9, 28, 10, 0, 0);
        var tags = new AlbumTags(new HashSet<string> { "Funk" }, new HashSet<string> { "Funky" }, 1975);
        var tracks = Enumerable.Range(0, 10).Select(i => T($"{i}", $"Song {i}", "Artist")).ToList();
        for (var seed = 0; seed < 30; seed++)
        {
            var name = MelodayNaming.Name(MelodayPeriods.At(morning), tracks, _ => tags, moods, eras, new Random(seed), morning, "Alex");
            Assert.Equal("Strutting", name.Descriptor);
            Assert.DoesNotContain("Funky Funk", name.Title);
            Assert.True(name.EraLabel is null || !MelodayNaming.Clashes(name.EraLabel, "Funk"), name.EraLabel);
        }
    }

    [Fact]
    public void Words_the_listener_avoids_stay_out_of_built_names()
    {
        var eras = new Dictionary<string, string[]> { ["1980s"] = ["Neon", "Cassette"] };
        var moods = new Dictionary<string, string[]> { ["Dreamy"] = ["Floaty", "Hazy"] };
        var now = new DateTime(2026, 9, 28, 21, 0, 0);
        var tags = new AlbumTags(new HashSet<string> { "Synth-Pop" }, new HashSet<string> { "Dreamy" }, 1984);
        var tracks = Enumerable.Range(0, 10).Select(i => T($"{i}", $"Song {i}", "Artist")).ToList();
        for (var seed = 0; seed < 20; seed++)
        {
            var name = MelodayNaming.Name(MelodayPeriods.At(now), tracks, _ => tags, moods, eras, new Random(seed), now, "Alex", avoidWords: ["neon", "hazy"]);
            Assert.DoesNotContain("Neon", name.Title);
            Assert.DoesNotContain("Hazy", name.Title);
        }
    }

    [Theory]
    [InlineData("Meloday for Floaty Cassette Synth-Pop Monday Late Night", "Floaty Cassette Synth-Pop")]
    [InlineData("Meloday for Wistful Indie Rock Sunday Morning", "Wistful Indie Rock")]
    public void A_title_phrase_drops_the_day_and_period(string title, string phrase) =>
        Assert.Equal(phrase, MelodayNaming.Phrase(title));

    [Fact]
    public void Bundled_era_map_has_nicknames_for_each_decade()
    {
        var map = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(MapFile("eramap.json")));
        Assert.NotNull(map);
        Assert.Contains("2010s", map!.Keys);
        Assert.All(map, kv => Assert.NotEmpty(kv.Value));
    }

    [Theory]
    [InlineData(4, "Dawn")]
    [InlineData(7, "Early Morning")]
    [InlineData(12, "Morning")]
    [InlineData(15, "Afternoon")]
    [InlineData(18, "Evening")]
    [InlineData(21, "Night")]
    [InlineData(23, "Late Night")]
    [InlineData(1, "Late Night")]
    public void Each_hour_belongs_to_its_period(int hour, string period) =>
        Assert.Equal(period, MelodayPeriods.At(new DateTime(2026, 9, 28, hour, 30, 0)).Name);

    [Fact]
    public void Late_night_after_midnight_began_the_evening_before_and_ends_at_three()
    {
        var now = new DateTime(2026, 9, 29, 1, 15, 0);
        var period = MelodayPeriods.At(now);
        Assert.Equal(new DateTime(2026, 9, 28, 23, 0, 0), period.StartOf(now));
        Assert.Equal(new DateTime(2026, 9, 29, 3, 0, 0), period.NextChange(now));
    }

    [Theory]
    [InlineData("Dancing On My Own (Remastered 2019)", "dancing on my own")]
    [InlineData("Levitating (feat. DaBaby)", "levitating")]
    [InlineData("Salt & Pepper", "salt pepper")]
    [InlineData("Dancing with Tears", "dancing with tears")]
    [InlineData("Don’t Start Now - Live", "don't start now")]
    public void Titles_reduce_to_the_song(string title, string expected)
    {
        Assert.Equal(expected.Replace("'", string.Empty), MelodayText.CanonicalTitle(title));
    }

    [Theory]
    [InlineData("Tiësto/21 Savage/BIA", "Tiësto")]
    [InlineData("Calvin Harris feat. Pharrell Williams", "Calvin Harris")]
    [InlineData("Simon & Garfunkel", "Simon")]
    [InlineData("Tyler, The Creator", "Tyler, The Creator")]
    public void The_first_credit_is_the_artist(string raw, string expected) => Assert.Equal(expected, MelodayText.PrimaryArtist(raw));

    [Fact]
    public void Dedupe_keeps_the_original_over_versions_and_compilations()
    {
        var original = T("1", "Dancing On My Own", "Robyn", "Body Talk");
        var remix = T("2", "Dancing On My Own (Radio Edit)", "Robyn", "Body Talk Remixes");
        var compilation = T("3", "Dancing On My Own", "Robyn", "Greatest Hits of the 2010s");
        var other = T("4", "Hang With Me", "Robyn", "Body Talk");
        var kept = MelodayText.Dedupe([remix, compilation, original, other]);
        Assert.Equal(["1", "4"], kept.Select(t => t.RatingKey).OrderBy(k => k));
    }

    [Fact]
    public void A_song_on_an_album_and_its_deluxe_edition_is_one_song()
    {
        var album = T("1", "Breathe", "Khalid/Arlo Parks", "Sincere");
        var deluxe = T("2", "Breathe", "Khalid/Arlo Parks", "Sincere (Deluxe)");
        var other = T("3", "Consume (feat. Goon Des Garcons)", "Chase Atlantic/GOON DES GARCONS*", "Chase Atlantic");
        var songs = new SongSet();
        Assert.Equal(["1", "3"], songs.AddNew([album, other, deluxe]).Select(t => t.RatingKey));
        Assert.False(songs.Add(T("4", "Breathe", "Khalid", "Sincere")));
        Assert.Equal(2, MelodayText.Dedupe([deluxe, other, album]).Count);
    }

    [Fact]
    public void Different_songs_never_count_as_one()
    {
        var songs = new SongSet();
        Assert.True(songs.Add(T("1", "(I Can't Get No) Satisfaction", "The Rolling Stones", "Out of Our Heads")));
        Assert.True(songs.Add(T("2", "(Walkin' Thru The) Sleepy City", "The Rolling Stones", "Metamorphosis")));
        Assert.True(songs.Add(T("3", "Part 1", "Artist", "One")));
        Assert.True(songs.Add(T("4", "Part 2", "Artist", "One")));
        Assert.True(songs.Add(T("5", "夜に駆ける", "YOASOBI", "THE BOOK")));
        Assert.True(songs.Add(T("6", "群青", "YOASOBI", "THE BOOK")));
        Assert.True(songs.Add(T("7", "Intro", "The xx", "xx")));
        Assert.True(songs.Add(T("8", "Intro", "The xx", "Coexist")));
        Assert.False(songs.Add(T("9", "Intro", "The xx", "xx (Deluxe Edition)")));
    }

    private static readonly DateTimeOffset MondayNight = new(2026, 9, 28, 21, 0, 0, TimeSpan.Zero);
    private static readonly MelodayPeriod Night = MelodayPeriods.At(MondayNight.DateTime);

    private static HistoryPlay Heard(string key, DateTimeOffset at, string album = "a1", string artist = "Robyn") => new(key, album, artist, at);

    private static MelodayMoment MomentOf(IEnumerable<HistoryPlay> plays, Func<string, AlbumTags?>? albums = null) =>
        MelodayMoment.Build(TasteProfile.Build(plays, albums ?? (_ => null), MondayNight), Night, MondayNight);

    [Fact]
    public void Plays_close_to_this_hour_and_weekday_count_most()
    {
        Assert.Equal(1, MelodayMoment.HourCloseness(21, Night.Hours));
        Assert.True(MelodayMoment.HourCloseness(19, Night.Hours) > MelodayMoment.HourCloseness(18, Night.Hours));
        Assert.True(MelodayMoment.HourCloseness(18, Night.Hours) > MelodayMoment.HourCloseness(9, Night.Hours));
        Assert.True(MelodayMoment.HourCloseness(9, Night.Hours) > 0);

        var today = DayOfWeek.Monday;
        Assert.Equal(1, MelodayMoment.DayCloseness(DayOfWeek.Monday, today));
        Assert.True(MelodayMoment.DayCloseness(DayOfWeek.Sunday, today) > MelodayMoment.DayCloseness(DayOfWeek.Thursday, today));
        Assert.True(MelodayMoment.DayCloseness(DayOfWeek.Thursday, today) > MelodayMoment.DayCloseness(DayOfWeek.Saturday, today));
    }

    [Fact]
    public void A_song_that_belongs_to_now_outranks_an_all_day_favourite()
    {
        var plays = new List<HistoryPlay>();
        for (var week = 1; week <= 5; week++) plays.Add(Heard("night", MondayNight.AddDays(-7 * week)));
        for (var day = 1; day <= 20; day++)
            foreach (var hour in new[] { -12, -8, -4, 0 }) plays.Add(Heard("always", MondayNight.AddDays(-day).AddHours(hour)));

        var moment = MomentOf(plays);
        Assert.Equal("night", moment.Songs[0]);
        Assert.True(moment.Track("night") > moment.Track("always"));
    }

    [Fact]
    public void A_habit_across_several_nights_outranks_one_binge()
    {
        var plays = new List<HistoryPlay>();
        for (var week = 1; week <= 5; week++) plays.Add(Heard("habit", MondayNight.AddDays(-7 * week)));
        for (var i = 0; i < 5; i++) plays.Add(Heard("binge", MondayNight.AddDays(-14).AddMinutes(4 * i)));

        var moment = MomentOf(plays);
        Assert.Equal(5, moment.Habit("habit"));
        Assert.Equal(1, moment.Habit("binge"));
        Assert.True(moment.Track("habit") > moment.Track("binge"));
    }

    [Fact]
    public void Last_nights_listening_counts_straight_away()
    {
        var moment = MomentOf([Heard("new", MondayNight.AddDays(-1)), Heard("old", MondayNight.AddDays(-60))]);
        Assert.Contains("new", moment.Songs);
        Assert.True(moment.Track("new") > moment.Track("old"));
    }

    [Fact]
    public void The_moment_leans_to_what_is_played_at_this_time()
    {
        var night = new AlbumTags(new HashSet<string> { "Dance Pop" }, new HashSet<string> { "Stylish" }, 2010);
        var morning = new AlbumTags(new HashSet<string> { "Folk" }, new HashSet<string> { "Calm" }, 1970);
        var plays = new List<HistoryPlay>();
        for (var day = 1; day <= 6; day++) plays.Add(Heard($"n{day}", MondayNight.AddDays(-day), "night-lp"));
        for (var day = 1; day <= 12; day++) plays.Add(Heard($"m{day}", MondayNight.AddDays(-day).AddHours(-13), "morning-lp", "Joni"));

        var moment = MomentOf(plays, k => k == "night-lp" ? night : morning);
        Assert.Equal("Dance Pop", moment.DominantGenre);
        Assert.Equal("Stylish", moment.DominantMood);
        Assert.True(moment.Era(2012) > moment.Era(1975));
        Assert.Equal("Robyn", moment.TopArtists(1)[0]);
    }

    [Fact]
    public void An_empty_profile_makes_an_empty_moment()
    {
        var moment = MomentOf([]);
        Assert.Empty(moment.Songs);
        Assert.Equal("Eclectic", moment.DominantGenre);
        Assert.Equal(0, moment.Track("anything"));
    }

    [Fact]
    public void The_draw_leans_to_high_scores_but_changes_each_time()
    {
        var items = Enumerable.Range(0, 100).ToList();
        double Score(int i) => i >= 90 ? 1 : 0;
        var top = Enumerable.Range(0, 30).Sum(seed => MelodayCurator.Draw(items, Score, new Random(seed)).Take(10).Count(i => i >= 90));
        Assert.True(top > 3 * 30, $"{top}"); // at random about one in ten would be high
        Assert.NotEqual(MelodayCurator.Draw(items, Score, new Random(1)).Take(10), MelodayCurator.Draw(items, Score, new Random(2)).Take(10));
    }

    [Fact]
    public void The_name_follows_the_mood_genre_day_and_period()
    {
        var now = new DateTime(2026, 9, 28, 21, 0, 0);
        var period = MelodayPeriods.At(now);
        var tags = new AlbumTags(new HashSet<string> { "Dance Pop" }, new HashSet<string> { "Stylish" }, null);
        var tracks = Enumerable.Range(0, 10).Select(i => T($"{i}", $"Song {i}", "Robyn")).ToList();
        var moods = new Dictionary<string, string[]> { ["Stylish"] = ["Slick"] };
        var name = MelodayNaming.Name(period, tracks, _ => tags, moods, new Dictionary<string, string[]>(), new Random(1), now, "Alex");
        Assert.StartsWith("Meloday for ", name.Title);
        Assert.EndsWith(" Dance Pop Monday Night", name.Title);
        Assert.Contains("Slick", name.Title);
        Assert.StartsWith("A slick mix of Dance Pop for your night.", name.Description);
        Assert.Contains("Made for Alex • Next update at 11:00 PM.", name.Description);
    }

    [Theory]
    [InlineData("Meloday for Velvet Afterglow Rituals", "Meloday for Velvet Afterglow Rituals Monday Night")]
    [InlineData("\"Meloday for Glitter Club Heat\"", "Meloday for Glitter Club Heat Monday Night")]
    [InlineData("Here's a title: Meloday for Something", null)]
    [InlineData("Meloday for one two three four five six seven", null)]
    [InlineData("Meloday for Neon Nights", null)]
    public void AI_titles_are_checked_before_use(string answer, string? expected)
    {
        var now = new DateTime(2026, 9, 28, 21, 0, 0);
        Assert.Equal(expected, MelodayNaming.FromAi(answer, MelodayPeriods.At(now), now, ["neon"]));
    }

    [Fact]
    public void The_OpenAI_answer_text_is_read_from_the_output_message()
    {
        const string json = """
            {"output":[{"type":"reasoning"},{"type":"message","content":[{"type":"output_text","text":"Meloday for Glossy Club Heat"}]}]}
            """;
        Assert.Equal("Meloday for Glossy Club Heat", OpenAiClient.OutputText(json));
    }

    [Fact]
    public void Artists_are_capped_and_spread_apart()
    {
        var tracks = new[]
        {
            T("1", "A", "Robyn"), T("2", "B", "Robyn"), T("3", "C", "Robyn"), T("4", "D", "Robyn"),
            T("5", "E", "Lorde"), T("6", "F", "Kylie"), T("7", "G", "Charli"),
        };
        var capped = MelodayCurator.CapArtists(tracks);
        Assert.Equal(3, capped.Count(t => t.ArtistTitle == "Robyn"));
        var spread = MelodayCurator.SpreadArtists(capped);
        Assert.Equal(["1", "5", "6", "7", "2", "3"], spread.Select(t => t.RatingKey));
    }

    [Fact]
    public void The_pathfinder_walks_to_each_tracks_nearest_neighbour()
    {
        var pool = new[] { T("a", "A", "1"), T("b", "B", "2"), T("c", "C", "3"), T("d", "D", "4") };
        var similar = new Dictionary<string, IReadOnlyList<string>>
        {
            ["a"] = ["x", "c", "b"],
            ["c"] = ["d", "a"],
            ["d"] = ["b"],
        };
        Assert.Equal(["a", "c", "d", "b"], MelodayCurator.Pathfind(pool, similar).Select(t => t.RatingKey));
    }

    [Fact]
    public void Skipped_genres_match_within_genre_names()
    {
        Assert.True(MelodayCurator.IsSkipped(["Christmas Pop"], ["Christmas"]));
        Assert.False(MelodayCurator.IsSkipped(["Dance Pop"], ["Christmas"]));
    }

    private sealed class Answer(string body) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task History_reads_tracks_with_their_album_and_time()
    {
        var answer = new Answer("""
            {"MediaContainer":{"size":2,"Metadata":[
              {"ratingKey":"136585","parentKey":"/library/metadata/136582","grandparentTitle":"Gene Clark","title":"No Other","type":"track","viewedAt":1790649752,"accountID":1},
              {"ratingKey":"147166","parentKey":"/library/metadata/147152","grandparentTitle":"Chicago Fire","title":"Bar Time","type":"episode","viewedAt":1790649344,"accountID":1}]}}
            """);
        var http = new PlexHttp(new HttpClient(answer), new PlexClientIdentity("test-client", "1.0.0", "test", "10.0"), NullLogger<PlexHttp>.Instance);
        var server = new PlexServer { MachineIdentifier = "machine1", Name = "Test", AccessToken = "secret" };
        var client = new PlexServerClient(http, server, new ServerConnection { Uri = new Uri("https://plex.test:32400/") }, new ResponseCache(), NullLogger.Instance);

        var plays = await client.GetHistoryAsync("23", DateTimeOffset.FromUnixTimeSeconds(1_785_000_000), "1");

        var play = Assert.Single(plays);
        Assert.Equal("136585", play.RatingKey);
        Assert.Equal("136582", play.AlbumKey);
        Assert.Equal("Gene Clark", play.Artist);
        Assert.Equal(1790649752, play.ViewedAt.ToUnixTimeSeconds());
        var query = Uri.UnescapeDataString(answer.Requests.Single().Query);
        Assert.Equal("/status/sessions/history/all", answer.Requests.Single().AbsolutePath);
        Assert.Contains("librarySectionID=23", query);
        Assert.Contains("viewedAt>=1785000000", query);
        Assert.Contains("accountID=1", query);
    }
}

public class MelodaySunTests
{
    [Fact]
    public void Every_part_of_the_day_has_its_own_sun()
    {
        var styles = MelodayMusic.Core.Meloday.MelodayPeriods.All.Select(p => MelodayMusic.Core.Meloday.MelodaySun.For(p.Name)).ToList();
        Assert.Equal(styles.Count, styles.Select(s => s.Background).Distinct().Count());
        Assert.All(styles, s => Assert.Equal(4, s.Rings.Count));
    }

    [Fact]
    public void The_sun_sits_where_the_day_puts_it()
    {
        Assert.Equal(1.15, MelodayMusic.Core.Meloday.MelodaySun.For("Dawn").Y);
        Assert.Equal(0.1, MelodayMusic.Core.Meloday.MelodaySun.For("Afternoon").Y);
        Assert.Equal(0.799, MelodayMusic.Core.Meloday.MelodaySun.For("Late Night").X);
        Assert.Equal(0xA77ECDu, MelodayMusic.Core.Meloday.MelodaySun.For("Early Morning").Background);
    }

    [Fact]
    public void Rings_breathe_out_of_step() =>
        Assert.Equal(4, MelodayMusic.Core.Meloday.MelodaySun.For("Morning").Rings.Select(r => r.Seconds).Distinct().Count());
}
