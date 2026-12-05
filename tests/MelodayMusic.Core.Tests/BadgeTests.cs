using MelodayMusic.Core.Models;
using MelodayMusic.Core.Trends;

namespace MelodayMusic.Core.Tests;

public class BadgeTests
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(1);
    private static readonly DateTimeOffset Now = new(2026, 10, 14, 18, 0, 0, Offset);

    private static LoggedPlay Play(DateTimeOffset at, string track, string artist = "Artist", string? album = "album", int seconds = 200,
        ListenSource source = ListenSource.Library) => new(at, track, album, artist, seconds) { Source = source };

    private static TrackFacts Facts(int? year = 2001, TrackFlags flags = TrackFlags.None, int? number = null, int? albumTracks = null,
        DateOnly? released = null, string genre = "Rock", string country = "United Kingdom") =>
        new(1, number, year, released, albumTracks, [genre], [country], flags);

    [Fact]
    public void Every_badge_has_a_name_a_colour_and_an_icon_the_app_can_draw()
    {
        var icons = File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "MelodayMusic.App", "Controls", "LucideIconData.cs")));
        Assert.Equal(39, Badges.All.Count);
        Assert.Equal(Badges.All.Count, Badges.All.Select(b => b.Id).Distinct().Count());
        Assert.All(Badges.All, b =>
        {
            Assert.False(string.IsNullOrWhiteSpace(b.Name));
            Assert.InRange(b.Colour, 1u, 0xFFFFFFu);
            Assert.Contains($"[\"{b.Icon}\"]", icons);
        });
    }

    [Fact]
    public void Every_sticker_has_artwork_made_from_the_same_list()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var generator = File.ReadAllText(Path.Combine(root, "dev", "stickers", "sticker_icons.py"));
        var made = System.Text.RegularExpressions.Regex.Matches(generator, @"\(""([a-z-]+)"", ""([a-z0-9-]+)"", 0x([0-9A-F]{6}), ""([a-z]+)""")
            .Select(m => (Id: m.Groups[1].Value, Colour: Convert.ToUInt32(m.Groups[3].Value, 16))).ToList();
        Assert.Equal(Badges.All.Select(b => (b.Id, b.Colour)), made);
        var stickers = Path.Combine(root, "src", "MelodayMusic.App", "Assets", "Stickers");
        Assert.All(Badges.All, b =>
        {
            Assert.True(File.Exists(Path.Combine(stickers, $"{b.Id}.png")), b.Id);
            Assert.True(File.Exists(Path.Combine(stickers, "Locked", $"{b.Id}.png")), b.Id);
            Assert.False(string.IsNullOrWhiteSpace(b.HowToEarn));
        });
        Assert.All(new[] { "Grain", "HoloSquareA", "HoloSquareB", "HoloRoundA", "HoloRoundB" },
            name => Assert.True(File.Exists(Path.Combine(stickers, $"{name}.png")), name));
    }

    private static StickerRecord Sticker(IReadOnlyList<LoggedPlay> log, string id, IReadOnlyList<LoggedPlay>? skips = null,
        IReadOnlyDictionary<string, TrackFacts>? facts = null) =>
        Badges.Book(Badges.Prepare(log.OrderBy(p => p.At).ToList(), skips, facts), Now).Records.Single(r => r.Info.Id == id);

    [Fact]
    public void A_sticker_is_earned_once_at_the_moment_you_do_it_and_kept()
    {
        var log = new List<LoggedPlay>();
        var early = new DateTimeOffset(2025, 3, 9, 0, 30, 0, Offset);
        for (var i = 0; i < 12; i++) log.Add(Play(early.AddMinutes(i * 4), $"late{i}", "Night Artist"));
        // Another late night later on doesn't move the date.
        for (var i = 0; i < 15; i++) log.Add(Play(early.AddMonths(6).AddMinutes(i * 4), $"again{i}", "Night Artist"));

        var owl = Sticker(log, "night-owl");
        Assert.True(owl.Earned);
        Assert.Equal(early.AddMinutes(36), owl.Unlock!.At);
        Assert.Equal(new DateTime(2025, 3, 9).ToString("MMMM d, yyyy"), owl.Unlock.When);
        Assert.Null(owl.Progress);
        Assert.Equal("Your late-night songs", owl.Unlock.Evidence.Heading);
        Assert.Equal(10, owl.Unlock.Evidence.Tracks.Count);
        Assert.All(owl.Unlock.Evidence.Tracks, t => Assert.StartsWith("late", t));
        Assert.Equal(0x4B4178u, owl.Info.Colour);
    }

    [Fact]
    public void A_sticker_you_have_not_earned_shows_your_best_try()
    {
        var log = new List<LoggedPlay>();
        var day = new DateTimeOffset(2026, 10, 12, 12, 0, 0, Offset);
        for (var i = 0; i < 7; i++) log.Add(Play(day.AddMinutes(i * 30), "favourite"));
        for (var i = 0; i < 3; i++) log.Add(Play(day.AddDays(1).AddMinutes(i * 30), "favourite"));

        var repeat = Sticker(log, "on-repeat");
        Assert.False(repeat.Earned);
        Assert.Equal(0.7, repeat.Progress!.Fraction!.Value, 3);
        Assert.Equal("Your best day so far: 7 of 10 plays", repeat.Progress.Text);
        Assert.Equal("1 of 1,000 songs so far", Sticker(log, "crate-digger").Progress!.Text);
        Assert.Null(Sticker(log, "countdown").Progress);
    }

    [Fact]
    public void Streaks_are_earned_on_the_day_they_reach_their_length()
    {
        var log = new List<LoggedPlay>();
        var start = new DateTimeOffset(2026, 6, 1, 12, 0, 0, Offset);
        for (var d = 0; d < 9; d++) log.Add(Play(start.AddDays(d), $"s{d}"));
        var hot = Sticker(log, "hot-streak");
        Assert.Equal(start.AddDays(6), hot.Unlock!.At);
        var daily = Sticker(log, "daily-driver");
        Assert.Equal("Your longest streak so far: 9 of 30 days", daily.Progress!.Text);
    }

    [Fact]
    public void Skips_and_songs_heard_through_feed_the_how_you_play_stickers()
    {
        var at = new DateTimeOffset(2026, 10, 13, 12, 0, 0, Offset);
        var plays = Enumerable.Range(0, 30).Select(i => Play(at.AddMinutes(i * 4), $"s{i}") with { Finished = true }).ToList();
        var skips = Enumerable.Range(0, 11).Select(i => Play(at.AddHours(3).AddSeconds(i * 20), $"k{i}", seconds: 9) with { Skipped = true }).ToList();
        var surfer = Sticker(plays, "channel-surfer", skips);
        Assert.Equal(skips[9].At, surfer.Unlock!.At);
        Assert.Equal("Your longest run so far: 30 of 100 songs", Sticker(plays, "faithful-listener", skips).Progress!.Text);
    }

    [Fact]
    public void Song_details_earn_the_era_and_sound_stickers()
    {
        var log = new List<LoggedPlay>();
        var facts = new Dictionary<string, TrackFacts>();
        var start = new DateTimeOffset(2026, 10, 12, 12, 0, 0, Offset);
        for (var i = 0; i < 8; i++)
        {
            log.Add(Play(start.AddMinutes(i * 4), $"t{i}", $"Artist {i}", "lp"));
            facts[$"t{i}"] = Facts(year: 1950 + i * 10, flags: TrackFlags.Live, number: i + 1, albumTracks: 8, country: $"Country {i}");
        }
        var traveller = Sticker(log, "time-traveller", facts: facts);
        Assert.Equal(log[6].At, traveller.Unlock!.At);
        Assert.Contains("from the 1950s to the 2010s", traveller.Unlock.Description);
        Assert.Equal(log[0].At, Sticker(log, "old-school", facts: facts).Unlock!.At);
        Assert.Equal(log[^1].At, Sticker(log, "front-row", facts: facts).Unlock!.At);
        Assert.Equal("8 of 20 countries so far", Sticker(log, "globetrotter", facts: facts).Progress!.Text);
        Assert.False(Sticker(log, "time-traveller").Earned);
    }

    [Fact]
    public void Whole_albums_in_track_order_count_and_a_gap_breaks_one()
    {
        var log = new List<LoggedPlay>();
        var facts = new Dictionary<string, TrackFacts>();
        var at = new DateTimeOffset(2026, 10, 12, 10, 0, 0, Offset);
        for (var album = 0; album < 3; album++)
            for (var n = 1; n <= 5; n++)
            {
                if (album == 0 && n == 3) { at = at.AddMinutes(4); continue; }
                log.Add(Play(at, $"a{album}-{n}", $"Band {album}", $"lp{album}"));
                facts[$"a{album}-{n}"] = Facts(number: n, albumTracks: 5);
                at = at.AddMinutes(4);
            }
        var purist = Sticker(log, "album-purist", facts: facts);
        Assert.Equal(["lp1"], purist.Unlock!.Evidence.Albums);
        Assert.Equal("2 of 25 albums so far", Sticker(log, "completionist", facts: facts).Progress!.Text);
    }

    [Fact]
    public void Coming_back_after_a_year_and_new_year_count_once()
    {
        var log = new List<LoggedPlay>
        {
            Play(new DateTimeOffset(2023, 2, 1, 12, 0, 0, Offset), "a", "Old Flame"),
            Play(new DateTimeOffset(2024, 12, 31, 23, 57, 0, Offset), "b", "Old Flame", seconds: 240),
        };
        var reunited = Sticker(log, "reunited");
        Assert.Equal(log[1].At, reunited.Unlock!.At);
        Assert.Contains("after 22 months away", reunited.Unlock.Description);
        var countdown = Sticker(log, "countdown");
        Assert.Contains("2025 began", countdown.Unlock!.Description);
    }

    [Theory]
    [InlineData("Hey Jude (Live at the Forum)", "Abbey Road", TrackFlags.Live)]
    [InlineData("Song", "Live at Leeds", TrackFlags.Live)]
    [InlineData("Live Forever", "Definitely Maybe", TrackFlags.None)]
    [InlineData("One More Time (Daft Punk Remix)", "Singles", TrackFlags.Remix)]
    [InlineData("Layla (Acoustic)", "Unplugged", TrackFlags.Acoustic)]
    [InlineData("Theme (Instrumental)", "Score", TrackFlags.Instrumental)]
    public void Song_versions_are_read_from_titles(string title, string album, TrackFlags expected)
    {
        var facts = TrackFacts.From(new Track { RatingKey = "1", Title = title }, new Album { RatingKey = "2", Title = album, Year = 1999 }, null);
        Assert.Equal(expected, facts.Flags);
        Assert.Equal(1999, facts.Year);
    }

    [Fact]
    public void Song_details_round_trip_and_remember_songs_plex_no_longer_has()
    {
        var path = Path.Combine(Path.GetTempPath(), $"facts-{Guid.NewGuid():N}.json");
        try
        {
            var store = new TrackFactsStore(path);
            store.Add([new("1", Facts(released: new DateOnly(2024, 5, 1))), new("2", null)]);
            var again = new TrackFactsStore(path);
            Assert.Equal(new DateOnly(2024, 5, 1), again.Snapshot()["1"].Released);
            Assert.False(again.Snapshot().ContainsKey("2"));
            Assert.Equal(["3"], again.Missing(["1", "2", "3", "3"]));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Holographic_stickers_go_to_the_top_album_of_each_finished_month_and_artist_of_each_finished_year()
    {
        var log = new List<LoggedPlay>();
        void Album(DateTimeOffset at, string album, string artist, int plays, int songs)
        {
            for (var i = 0; i < plays; i++) log.Add(Play(at.AddMinutes(i * 4), $"{album}-{i % songs}", artist, album));
        }
        Album(new DateTimeOffset(2025, 3, 5, 12, 0, 0, Offset), "spring", "Band", 12, 4);
        Album(new DateTimeOffset(2025, 3, 9, 12, 0, 0, Offset), "single", "Band", 20, 1);   // one song over and over isn't an album
        Album(new DateTimeOffset(2025, 4, 2, 12, 0, 0, Offset), "thin", "Band", 5, 5);      // too few plays
        Album(new DateTimeOffset(2025, 6, 2, 12, 0, 0, Offset), "summer", "Singer", 30, 6);
        Album(new DateTimeOffset(2026, 10, 2, 12, 0, 0, Offset), "now", "Band", 20, 5);     // this month isn't over
        log.Sort((a, b) => a.At.CompareTo(b.At));

        var holos = Badges.Holos(Badges.Prepare(log), Now);
        var albums = holos.Where(b => b.Kind == HoloKind.AlbumOfTheMonth).ToList();
        Assert.Equal(["summer", "spring"], albums.Select(b => b.Key));
        Assert.Equal(new DateOnly(2025, 3, 1), albums[1].Period);
        var artist = Assert.Single(holos, b => b.Kind == HoloKind.ArtistOfTheYear);
        Assert.Equal(("Band", 2025), (artist.Name, artist.Period.Year));
    }
}
