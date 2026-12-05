using System.Globalization;

namespace MelodayMusic.Core.Trends;

public enum BadgeGroup
{
    When,
    Who,
    What,
    Era,
    How,
}

public sealed record BadgeInfo(string Id, string Name, string Icon, uint Colour, BadgeGroup Group, string HowToEarn);

// Listening stickers. Each is one thing you did, earned once and kept, dated the moment you did it. The ones you
// haven't earned show how close you've come.
public static partial class Badges
{
    public static readonly IReadOnlyList<BadgeInfo> All =
    [
        new("night-owl", "Night Owl", "MoonStar", 0x4B4178, BadgeGroup.When, "Play 10 songs between midnight and 4 am in one night."),
        new("early-bird", "Early Bird", "Sunrise", 0xFFB400, BadgeGroup.When, "Play 10 songs between 5 and 7 am in one morning."),
        new("weekender", "Weekender", "Calendar", 0xFF6E4B, BadgeGroup.When, "Listen for 5 hours over one weekend."),
        new("clockwork", "Clockwork", "AlarmClock", 0xFFC800, BadgeGroup.When, "Listen in the same hour 7 days in a row."),
        new("coffee-break", "Coffee Break", "Coffee", 0xC8502D, BadgeGroup.When, "Fit in 5 quick listens in one day, each under 20 minutes."),
        new("tuned-in", "Tuned In", "Headphones", 0x739BF5, BadgeGroup.When, "Listen for 6 hours in one day."),
        new("marathoner", "Marathoner", "Timer", 0x1E5ADC, BadgeGroup.When, "Keep one listening session going for 3 hours."),
        new("around-the-clock", "Around the Clock", "SunMoon", 0xB987E6, BadgeGroup.When, "Play music in every hour of the day, all 24 of them."),
        new("hot-streak", "Hot Streak", "Flame", 0xEE5005, BadgeGroup.When, "Listen 7 days in a row."),
        new("daily-driver", "Daily Driver", "CalendarDays", 0x8CA584, BadgeGroup.When, "Listen 30 days in a row."),
        new("countdown", "Countdown", "PartyPopper", 0xFF80B9, BadgeGroup.When, "Have music playing as the clock strikes midnight on New Year's Eve."),
        new("explorer", "Explorer", "Compass", 0x2DC8AA, BadgeGroup.Who, "Find 10 artists that are new to you in one week."),
        new("rabbit-hole", "Rabbit Hole", "Rabbit", 0x739648, BadgeGroup.Who, "Play 10 different songs by an artist on the day you first hear them."),
        new("eclectic", "Eclectic", "Shuffle", 0x5AD746, BadgeGroup.Who, "Play 25 songs in a row, each by a different artist."),
        new("reunited", "Reunited", "HeartHandshake", 0xBE0A37, BadgeGroup.Who, "Go back to an artist you haven't played in a year."),
        new("devotee", "Devotee", "MicVocal", 0xDC143C, BadgeGroup.Who, "Play one artist 250 times."),
        new("globetrotter", "Globetrotter", "Earth", 0x009191, BadgeGroup.Who, "Play artists from 20 countries."),
        new("broken-record", "Broken Record", "Repeat1", 0x873769, BadgeGroup.What, "Play the same song 5 times in a row."),
        new("on-repeat", "On Repeat", "Repeat", 0x8732FF, BadgeGroup.What, "Play one song 10 times in one day."),
        new("comfort-zone", "Comfort Zone", "Heart", 0xDC143C, BadgeGroup.What, "Play one song 100 times."),
        new("album-purist", "Album Purist", "Disc3", 0xE1AF46, BadgeGroup.What, "Play a whole album start to finish, in order."),
        new("completionist", "Completionist", "ListChecks", 0xFF9B6E, BadgeGroup.What, "Play 25 different albums start to finish, in order."),
        new("crate-digger", "Crate Digger", "LibraryBig", 0x1E5ADC, BadgeGroup.What, "Play 1,000 different songs."),
        new("ten-thousand", "Ten Thousand", "Trophy", 0xFFC800, BadgeGroup.What, "Play 10,000 songs."),
        new("fresh-finds", "Fresh Finds", "Rocket", 0x1EB4FF, BadgeGroup.Era, "Play a song within a week of its release."),
        new("old-school", "Old School", "Archive", 0xA0731E, BadgeGroup.Era, "Play a song released before 1960."),
        new("time-traveller", "Time Traveller", "History", 0xE1AF46, BadgeGroup.Era, "Play music from 7 different decades in one day."),
        new("genre-hopper", "Genre Hopper", "AudioLines", 0xE11487, BadgeGroup.Era, "Play 10 different genres in one day."),
        new("front-row", "Front Row", "Tickets", 0x960A28, BadgeGroup.Era, "Play a whole live album start to finish."),
        new("unplugged", "Unplugged", "Guitar", 0xC8502D, BadgeGroup.Era, "Play 25 different acoustic songs."),
        new("remix-junkie", "Remix Junkie", "Waves", 0x3CA5E1, BadgeGroup.Era, "Play 50 different remixes."),
        new("wordless", "Wordless", "MicOff", 0x145041, BadgeGroup.Era, "Play an hour of instrumentals in one session."),
        new("movie-night", "Movie Night", "Clapperboard", 0x3C4B55, BadgeGroup.Era, "Play 10 soundtrack songs in one day."),
        new("deck-the-halls", "Deck the Halls", "Snowflake", 0x739BF5, BadgeGroup.Era, "Play 10 holiday songs in December."),
        new("radio-head", "Radio Head", "Radio", 0x3CA5E1, BadgeGroup.How, "Listen to radio for 2 hours in one session."),
        new("made-for-you", "In Good Hands", "Sparkles", 0xE11487, BadgeGroup.How, "Play 100 songs from Meloday and your mixes."),
        new("curator", "The Curator", "ListMusic", 0x23CD9B, BadgeGroup.How, "Play 250 songs from your playlists."),
        new("faithful-listener", "Faithful Listener", "CheckCheck", 0x5AD746, BadgeGroup.How, "Hear 100 songs in a row all the way through, with no skips."),
        new("channel-surfer", "Channel Surfer", "SkipForward", 0x3C4B55, BadgeGroup.How, "Skip 10 songs in a row."),
    ];

    private static readonly Dictionary<string, BadgeInfo> ById = All.ToDictionary(b => b.Id);

    private const int AlbumMinimum = 4;
    private static readonly TimeSpan Absence = TimeSpan.FromDays(365);
    // Everything is new in the first weeks of a history, so the discovery stickers wait this long after the first play.
    private static readonly TimeSpan SettleIn = TimeSpan.FromDays(28);

    public static BadgeInfo Info(string id) => ById[id];

    public sealed class Context
    {
        internal List<LoggedPlay> Plays { get; init; } = [];
        internal List<LoggedPlay> Skips { get; init; } = [];
        internal IReadOnlyDictionary<string, TrackFacts> Facts { get; init; } = new Dictionary<string, TrackFacts>();
        internal DateTimeOffset First { get; init; }
        internal Dictionary<string, DateTimeOffset> FirstHeard { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        // Plays that came at least a year after the last play by the same artist, with how long it had been.
        internal Dictionary<LoggedPlay, TimeSpan> Returns { get; init; } = new(ReferenceEqualityComparer.Instance);
    }

    public static Context Prepare(IReadOnlyList<LoggedPlay> plays, IReadOnlyList<LoggedPlay>? skips = null, IReadOnlyDictionary<string, TrackFacts>? facts = null)
    {
        var sorted = plays.Where(p => !p.Skipped).OrderBy(p => p.At).ToList();
        var firstHeard = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        var last = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        var returns = new Dictionary<LoggedPlay, TimeSpan>(ReferenceEqualityComparer.Instance);
        foreach (var p in sorted)
        {
            if (ListeningTrends.ArtistOf(p) is not { } artist) continue;
            firstHeard.TryAdd(artist, p.At);
            if (last.TryGetValue(artist, out var before) && p.At - before >= Absence) returns[p] = p.At - before;
            last[artist] = p.At;
        }
        return new Context
        {
            Plays = sorted,
            Skips = (skips ?? []).OrderBy(p => p.At).ToList(),
            Facts = facts ?? new Dictionary<string, TrackFacts>(),
            First = sorted.Count > 0 ? sorted[0].At : default,
            FirstHeard = firstHeard,
            Returns = returns,
        };
    }

    // Every sticker, worked out from the whole history: when each was earned, or how close you've come.
    public static StickerBook Book(Context c, DateTimeOffset now)
    {
        var results = new Dictionary<string, (StickerUnlock? Unlock, StickerProgress? Progress)>();
        void Set(string id, StickerUnlock? unlock, StickerProgress? progress) => results[id] = (unlock, unlock is null ? progress : null);
        var plays = c.Plays;
        var culture = CultureInfo.CurrentCulture;
        string Date(DateTimeOffset at) => at.ToString("MMMM d, yyyy", culture);
        TrackFacts? F(LoggedPlay p) => c.Facts.GetValueOrDefault(p.Track);
        static DateOnly Day(LoggedPlay p) => DateOnly.FromDateTime(p.At.DateTime);
        var days = plays.GroupBy(Day).Select(g => g.ToList()).ToList();
        var sessions = SessionGroups(plays);

        // Counting within one night, morning, day or session: the first to reach the goal earns it.
        void Windowed(string id, IEnumerable<List<LoggedPlay>> windows, Func<List<LoggedPlay>, int, double> measure, double goal,
            Func<List<LoggedPlay>, double, string> describe, Func<List<LoggedPlay>, StickerEvidence> evidence, Func<double, string> best)
        {
            var (window, end, top) = FirstToReach(windows, measure, goal);
            if (window is not null)
            {
                var used = window.GetRange(0, end);
                Set(id, new StickerUnlock(used[^1].At, describe(used, measure(window, end)), evidence(used)), null);
            }
            else Set(id, null, new StickerProgress(Math.Min(1, top / goal), best(top)));
        }

        // Counting across your whole history: the play that reaches the goal earns it.
        void Running(string id, IEnumerable<LoggedPlay> source, Func<LoggedPlay, double> step, double goal,
            Func<LoggedPlay, string> describe, Func<LoggedPlay, StickerEvidence> evidence, Func<double, string> progress)
        {
            double value = 0;
            foreach (var p in source)
            {
                value = step(p);
                if (value >= goal)
                {
                    Set(id, new StickerUnlock(p.At, describe(p), evidence(p)), null);
                    return;
                }
            }
            Set(id, null, new StickerProgress(Math.Min(1, value / goal), progress(value)));
        }

        // When you listen.
        Windowed("night-owl", plays.Where(p => p.At.Hour < 4).GroupBy(Day).Select(g => g.ToList()), (w, n) => n, 10,
            (w, n) => $"{n:N0} songs between midnight and 4 am, early on {Date(w[0].At)}.",
            w => Songs("Your late-night songs", w, inOrder: true), b => $"Your best night so far: {b:N0} of 10 songs");
        Windowed("early-bird", plays.Where(p => p.At.Hour is 5 or 6).GroupBy(Day).Select(g => g.ToList()), (w, n) => n, 10,
            (w, n) => $"{n:N0} songs between 5 and 7 am on {Date(w[0].At)}.",
            w => Songs("Your early-morning songs", w, inOrder: true), b => $"Your best morning so far: {b:N0} of 10 songs");
        Windowed("weekender", plays.Where(p => p.At.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                .GroupBy(p => Day(p).AddDays(p.At.DayOfWeek == DayOfWeek.Sunday ? -1 : 0)).Select(g => g.ToList()),
            Seconds, 5 * 3600,
            (w, s) => $"Over 5 hours of music the weekend of {Date(w[0].At)}.",
            w => Songs("Your weekend songs", w), b => $"Your best weekend so far: {Hours(b)} of 5 hours");
        Windowed("coffee-break", days, (w, n) => QuickSessions(w, n), 5,
            (w, n) => $"{n:N0} quick listens on {Date(w[0].At)}, each under 20 minutes.",
            w => Songs("Songs from your quick listens", w, inOrder: true), b => $"Your best day so far: {b:N0} of 5 quick listens");
        Windowed("tuned-in", days, Seconds, 6 * 3600,
            (w, s) => $"Over 6 hours of music on {Date(w[0].At)}.",
            w => Songs("What you played that day", w), b => $"Your biggest day so far: {Hours(b)} of 6 hours");
        Windowed("marathoner", sessions, (w, n) => (Finish(w[n - 1]) - w[0].At).TotalSeconds, 3 * 3600,
            (w, s) => $"One session kept going past 3 hours on {Date(w[0].At)}.",
            w => Songs("Your marathon, in order", w, inOrder: true), b => $"Your longest session so far: {Hours(b)} of 3 hours");
        var hoursHeard = new HashSet<int>();
        Running("around-the-clock", plays, p => { hoursHeard.Add(p.At.Hour); return hoursHeard.Count; }, 24,
            p => $"Every hour of the day has had music, the last one at {HourName(p.At.Hour)} on {Date(p.At)}.",
            p => Songs("Songs from each hour", plays.Where(x => x.At <= p.At).GroupBy(x => x.At.Hour).OrderBy(g => g.Key).Select(g => g.First()), inOrder: true),
            v => $"{v:N0} of 24 hours so far");
        Streak("hot-streak", 7);
        Streak("daily-driver", 30);
        Windowed("clockwork", ClockworkRuns(), (w, n) => w.Take(n).Select(Day).Distinct().Count(), 7,
            (w, n) => $"Music around {HourName(w[0].At.Hour)} 7 days in a row, up to {Date(w[^1].At)}.",
            w => Songs("What you played at that hour", w, inOrder: true), b => $"Your best so far: {b:N0} of 7 days in a row");
        var countdown = plays.FirstOrDefault(p =>
        {
            var midnight = new DateTimeOffset(p.At.Year + (p.At.Month == 12 ? 1 : 0), 1, 1, 0, 0, 0, p.At.Offset);
            return p.At <= midnight.AddMinutes(5) && Finish(p) >= midnight.AddMinutes(-5) && (p.At.Month, p.At.Day) is (12, 31) or (1, 1);
        });
        Set("countdown", countdown is null ? null : new StickerUnlock(countdown.At,
                $"You had music on as {countdown.At.Year + (countdown.At.Month == 12 ? 1 : 0)} began.",
                Songs("Your New Year's songs", plays.Where(p => Math.Abs((p.At - countdown.At).TotalMinutes) < 30), inOrder: true)),
            null);

        // Who you listen to.
        var settled = c.First + SettleIn;
        Windowed("explorer", plays.Where(p => p.At >= settled).GroupBy(p => WeekOf(p.At)).Select(g => g.ToList()),
            (w, n) => NewArtists(c, w, n).Count, 10,
            (w, n) => $"{n:N0} artists new to you in the week of {Date(WeekOf(w[0].At))}.",
            w => Artists("Artists that were new to you", w, NewArtists(c, w, w.Count).Select(a => (a, "New that week"))),
            b => $"Your best week so far: {b:N0} of 10 new artists");
        Windowed("rabbit-hole", plays.Where(p => ListeningTrends.ArtistOf(p) is { } a && c.FirstHeard.TryGetValue(a, out var heard)
                    && heard >= settled && Day(p) == DateOnly.FromDateTime(heard.DateTime))
                .GroupBy(p => (ListeningTrends.ArtistOf(p)!.ToLowerInvariant(), Day(p))).Select(g => g.ToList()).OrderBy(w => w[0].At),
            (w, n) => w.Take(n).Select(p => p.Track).Distinct().Count(), 10,
            (w, n) => $"{n:N0} different songs by {w[0].Artist!.Trim()} on {Date(w[0].At)}, the day you found them.",
            w => Songs($"Your first day with {w[0].Artist!.Trim()}", w, inOrder: true), b => $"Your deepest dive so far: {b:N0} of 10 songs");
        Windowed("eclectic", sessions.SelectMany(DifferentArtistRuns), (w, n) => n, 25,
            (w, n) => $"{n:N0} songs in a row by {n:N0} different artists, on {Date(w[0].At)}.",
            w => Songs("Your run, in order", w, inOrder: true), b => $"Your longest run so far: {b:N0} of 25 artists");
        var back = plays.FirstOrDefault(c.Returns.ContainsKey);
        Set("reunited", back is null ? null : new StickerUnlock(back.At,
                $"You came back to {back.Artist!.Trim()} on {Date(back.At)}, after {Gap(c.Returns[back])} away.",
                Songs($"Back with {back.Artist!.Trim()}", plays.Where(p => p.At >= back.At && p.At < back.At.AddDays(1)
                    && string.Equals(ListeningTrends.ArtistOf(p), ListeningTrends.ArtistOf(back), StringComparison.OrdinalIgnoreCase)), inOrder: true)),
            null);
        var perArtist = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Running("devotee", plays.Where(p => ListeningTrends.ArtistOf(p) is not null),
            p => perArtist[ListeningTrends.ArtistOf(p)!] = perArtist.GetValueOrDefault(ListeningTrends.ArtistOf(p)!) + 1, 250,
            p => $"Your 250th play of {p.Artist!.Trim()}, on {Date(p.At)}.",
            p => Songs($"Your songs by {p.Artist!.Trim()}", plays.Where(x => x.At <= p.At && string.Equals(ListeningTrends.ArtistOf(x), ListeningTrends.ArtistOf(p), StringComparison.OrdinalIgnoreCase))),
            _ => perArtist.Count == 0 ? "0 of 250 plays" : $"{perArtist.Max(a => a.Value):N0} of 250 plays of {TopName(perArtist)}");
        var countries = new Dictionary<string, LoggedPlay>(StringComparer.OrdinalIgnoreCase);
        Running("globetrotter", plays.Where(p => F(p) is { Countries.Count: > 0 }),
            p => { foreach (var country in F(p)!.Countries) countries.TryAdd(country, p); return countries.Count; }, 20,
            p => $"Artists from 20 countries, the 20th on {Date(p.At)}.",
            p => Artists("An artist from each country", plays, countries.Where(x => x.Value.Artist is not null)
                .Select(x => (ListeningTrends.ArtistOf(x.Value)!, x.Key))),
            v => $"{v:N0} of 20 countries so far");

        // What you play.
        Windowed("broken-record", sessions.SelectMany(SameSongRuns), (w, n) => n, 5,
            (w, n) => $"{n:N0} plays in a row on {Date(w[0].At)}.", w => Songs("The song on repeat", w),
            b => $"Your best so far: {b:N0} of 5 in a row");
        Windowed("on-repeat", days.SelectMany(d => d.GroupBy(p => p.Track).Select(g => g.ToList())).OrderBy(w => w[^1].At)
                .Where(w => w.Count >= 2), (w, n) => n, 10,
            (w, n) => $"{n:N0} plays of one song on {Date(w[0].At)}.", w => Songs("The song you couldn't stop playing", w),
            b => $"Your best day so far: {b:N0} of 10 plays");
        var perSong = new Dictionary<string, int>(StringComparer.Ordinal);
        Running("comfort-zone", plays, p => perSong[p.Track] = perSong.GetValueOrDefault(p.Track) + 1, 100,
            p => $"Your 100th play of one song, on {Date(p.At)}.", p => Songs("Your comfort song", [p]),
            _ => $"Your most-played song so far: {(perSong.Count == 0 ? 0 : perSong.Max(s => s.Value)):N0} of 100 plays");
        var albums = CompleteAlbums(plays, c.Facts);
        Set("album-purist", albums.Count == 0 ? null : new StickerUnlock(albums[0][^1].At,
            $"Your first whole album, played start to finish on {Date(albums[0][0].At)}.", AlbumEvidence("The album you played through", [albums[0]])), null);
        var wholeAlbums = albums.DistinctBy(a => a[0].Album).ToList();
        Set("completionist", wholeAlbums.Count >= 25 ? new StickerUnlock(wholeAlbums[24][^1].At,
                $"Your 25th whole album, on {Date(wholeAlbums[24][0].At)}.", AlbumEvidence("Albums you played through", wholeAlbums.Take(25).Reverse())) : null,
            new StickerProgress(wholeAlbums.Count / 25.0, $"{wholeAlbums.Count:N0} of 25 albums so far"));
        var liveAlbum = albums.FirstOrDefault(a => a.All(p => F(p)?.Flags.HasFlag(TrackFlags.Live) == true));
        Set("front-row", liveAlbum is null ? null : new StickerUnlock(liveAlbum[^1].At,
            $"A whole live album, start to finish, on {Date(liveAlbum[0].At)}.", AlbumEvidence("The show you played through", [liveAlbum])), null);
        var songs = new HashSet<string>(StringComparer.Ordinal);
        Running("crate-digger", plays, p => { songs.Add(p.Track); return songs.Count; }, 1000,
            p => $"Your 1,000th different song, on {Date(p.At)}.", p => Songs("Song number 1,000", [p]), v => $"{v:N0} of 1,000 songs so far");
        var count = 0;
        Running("ten-thousand", plays, _ => ++count, 10000,
            p => $"Your 10,000th play, on {Date(p.At)}.", p => Songs("Play number 10,000", [p]), v => $"{v:N0} of 10,000 plays so far");

        // Eras and sounds, from the song details Plex keeps.
        var fresh = plays.FirstOrDefault(p => F(p)?.Released is { } r && (Day(p).DayNumber - r.DayNumber) is >= 0 and <= 7);
        Set("fresh-finds", fresh is null ? null : new StickerUnlock(fresh.At,
            $"You played a new release on {Date(fresh.At)}, {Ago(Day(fresh).DayNumber - F(fresh)!.Released!.Value.DayNumber)} after it came out.",
            string.IsNullOrEmpty(fresh.Album) ? Songs("The new release", [fresh]) : new StickerEvidence("The new release", [], [fresh.Album], [])), null);
        var oldest = plays.Where(p => F(p)?.Year is > 1000).MinBy(p => F(p)!.Year);
        var oldSong = plays.FirstOrDefault(p => F(p)?.Year is > 1000 and < 1960);
        Set("old-school", oldSong is null ? null : new StickerUnlock(oldSong.At, $"You played a song from {F(oldSong)!.Year} on {Date(oldSong.At)}.", Songs("Your golden oldie", [oldSong])),
            oldest is null ? null : new StickerProgress(null, $"Your oldest so far is from {F(oldest)!.Year}"));
        Windowed("time-traveller", days.Select(d => d.Where(p => F(p)?.Year is > 1000).ToList()).Where(d => d.Count > 0),
            (w, n) => w.Take(n).Select(p => F(p)!.Year!.Value / 10).Distinct().Count(), 7,
            (w, n) => $"Music from {n:N0} decades on {Date(w[0].At)}, from the {Decades(w, F).First}s to the {Decades(w, F).Last}s.",
            w => Songs("A song from each decade", w.GroupBy(p => F(p)!.Year!.Value / 10).OrderBy(g => g.Key).Select(g => g.First()), inOrder: true),
            b => $"Your best day so far: {b:N0} of 7 decades");
        Windowed("genre-hopper", days.Select(d => d.Where(p => F(p) is { Genres.Count: > 0 }).ToList()).Where(d => d.Count > 0),
            (w, n) => w.Take(n).SelectMany(p => F(p)!.Genres).Distinct(StringComparer.OrdinalIgnoreCase).Count(), 10,
            (w, n) => $"{n:N0} genres on {Date(w[0].At)}.",
            w => Songs("A song from each genre", w.GroupBy(p => F(p)!.Genres[0], StringComparer.OrdinalIgnoreCase).Select(g => g.First()), inOrder: true),
            b => $"Your best day so far: {b:N0} of 10 genres");
        DistinctFlagged("unplugged", TrackFlags.Acoustic, 25, "acoustic song", "Your acoustic songs");
        DistinctFlagged("remix-junkie", TrackFlags.Remix, 50, "remix", "Your remixes");
        Windowed("wordless", sessions.Select(s => s.Where(p => F(p)?.Flags.HasFlag(TrackFlags.Instrumental) == true).ToList()).Where(s => s.Count > 0),
            Seconds, 3600, (w, s) => $"An hour of instrumentals in one session on {Date(w[0].At)}.",
            w => Songs("Your instrumentals, in order", w, inOrder: true), b => $"Your best session so far: {Minutes(b)} of 60 minutes");
        Windowed("movie-night", days.Select(d => d.Where(p => HasGenre(F(p), "soundtrack", "score")).ToList()).Where(d => d.Count > 0),
            (w, n) => n, 10, (w, n) => $"{n:N0} soundtrack songs on {Date(w[0].At)}.",
            w => Songs("Your soundtrack songs", w, inOrder: true), b => $"Your best day so far: {b:N0} of 10 songs");
        Windowed("deck-the-halls", plays.Where(p => p.At.Month == 12 && HasGenre(F(p), "christmas", "holiday")).GroupBy(p => p.At.Year).Select(g => g.ToList()),
            (w, n) => n, 10, (w, n) => $"{n:N0} holiday songs in December {w[0].At.Year}.",
            w => Songs("Your holiday songs", w), b => $"Your best December so far: {b:N0} of 10 songs");

        // How you play.
        Windowed("radio-head", sessions.Select(s => s.Where(p => p.Source == ListenSource.Radio).ToList()).Where(s => s.Count > 0),
            Seconds, 2 * 3600, (w, s) => $"2 hours of radio in one session on {Date(w[0].At)}.",
            w => Songs("What the radio played", w, inOrder: true), b => $"Your best session so far: {Hours(b)} of 2 hours");
        var made = 0;
        Running("made-for-you", plays.Where(p => p.Source is ListenSource.Meloday or ListenSource.Mix), _ => ++made, 100,
            p => $"Your 100th song from Meloday and your mixes, on {Date(p.At)}.", p => Songs("Song number 100", [p]), v => $"{v:N0} of 100 songs so far");
        var listed = 0;
        Running("curator", plays.Where(p => p.Source == ListenSource.Playlist), _ => ++listed, 250,
            p => $"Your 250th song from your playlists, on {Date(p.At)}.", p => Songs("Song number 250", [p]), v => $"{v:N0} of 250 songs so far");
        var watched = plays.Where(p => p.Finished is not null).Concat(c.Skips).OrderBy(p => p.At).ToList();
        Windowed("faithful-listener", Runs(watched, p => !p.Skipped && p.Finished == true), (w, n) => n, 100,
            (w, n) => $"{n:N0} songs in a row heard all the way through, up to {Date(w[^1].At)}.",
            w => Songs("Some of the songs you heard through", w), b => $"Your longest run so far: {b:N0} of 100 songs");
        var heard = plays.Concat(c.Skips).OrderBy(p => p.At).ToList();
        Windowed("channel-surfer", Runs(heard, p => p.Skipped), (w, n) => n, 10,
            (w, n) => $"{n:N0} skips in a row on {Date(w[0].At)}.", w => Songs("The songs you skipped", w, inOrder: true),
            b => $"Your longest run so far: {b:N0} of 10 skips");

        return new StickerBook(All.Select(b => results.TryGetValue(b.Id, out var r)
            ? new StickerRecord(b, r.Unlock, r.Progress) : new StickerRecord(b, null, null)).ToList());

        void Streak(string id, int goal)
        {
            var runs = new List<List<List<LoggedPlay>>>();
            foreach (var day in days)
            {
                if (runs.Count > 0 && Day(runs[^1][^1][0]).AddDays(1) == Day(day[0])) runs[^1].Add(day);
                else runs.Add([day]);
            }
            var hit = runs.FirstOrDefault(r => r.Count >= goal);
            if (hit is not null)
                Set(id, new StickerUnlock(hit[goal - 1][0].At, $"{goal:N0} days in a row with music, from {Date(hit[0][0].At)}.",
                    Songs("What kept the streak going", hit.Take(goal).SelectMany(d => d))), null);
            else Set(id, null, new StickerProgress(runs.Count == 0 ? 0 : runs.Max(r => r.Count) / (double)goal,
                $"Your longest streak so far: {(runs.Count == 0 ? 0 : runs.Max(r => r.Count)):N0} of {goal:N0} days"));
        }

        IEnumerable<List<LoggedPlay>> ClockworkRuns()
        {
            // For every hour, each run of consecutive days with music in that hour, in the order they reached 7 days.
            var found = new List<List<LoggedPlay>>();
            for (var hour = 0; hour < 24; hour++)
            {
                List<LoggedPlay>? run = null;
                DateOnly? last = null;
                foreach (var day in plays.Where(p => p.At.Hour == hour).GroupBy(Day))
                {
                    if (run is null || last?.AddDays(1) != day.Key)
                    {
                        if (run is not null) found.Add(run);
                        run = [];
                    }
                    run.AddRange(day);
                    last = day.Key;
                }
                if (run is not null) found.Add(run);
            }
            return found.OrderBy(r => r.Select(Day).Distinct().Skip(6).Select(d => (DateOnly?)d).FirstOrDefault() ?? DateOnly.MaxValue);
        }

        void DistinctFlagged(string id, TrackFlags flag, int goal, string noun, string heading)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            Running(id, plays.Where(p => F(p)?.Flags.HasFlag(flag) == true), p => { seen.Add(p.Track); return seen.Count; }, goal,
                p => $"Your {Ordinal(goal)} different {noun}, on {Date(p.At)}.",
                p => Songs(heading, plays.Where(x => x.At <= p.At && F(x)?.Flags.HasFlag(flag) == true)),
                v => $"{v:N0} of {goal:N0} {noun}s so far");
        }
    }

    private static (List<LoggedPlay>? Window, int End, double Best) FirstToReach(IEnumerable<List<LoggedPlay>> windows, Func<List<LoggedPlay>, int, double> measure, double goal)
    {
        double best = 0;
        foreach (var w in windows)
        {
            if (w.Count == 0) continue;
            var full = measure(w, w.Count);
            if (full >= goal)
            {
                // Every measure only grows as the window does, so find the play that got there.
                int lo = 1, hi = w.Count;
                while (lo < hi)
                {
                    var mid = (lo + hi) / 2;
                    if (measure(w, mid) >= goal) hi = mid;
                    else lo = mid + 1;
                }
                return (w, lo, full);
            }
            best = Math.Max(best, full);
        }
        return (null, 0, best);
    }

    private static DateTimeOffset Finish(LoggedPlay p) => p.At + TimeSpan.FromSeconds(p.Seconds);
    private static double Seconds(List<LoggedPlay> w, int n) => w.Take(n).Sum(p => (double)p.Seconds);
    private static string Hours(double seconds) => ListeningTrends.Describe(TimeSpan.FromSeconds(seconds));
    private static string Minutes(double seconds) => $"{Math.Floor(seconds / 60):N0}";
    private static DateTimeOffset WeekOf(DateTimeOffset at) => new DateTimeOffset(at.Date, at.Offset).AddDays(-(((int)at.DayOfWeek + 6) % 7));
    private static string Ordinal(int n) => n switch { 25 => "25th", 50 => "50th", _ => $"{n:N0}th" };
    private static string Ago(int days) => days switch { 0 => "the same day", 1 => "a day", _ => $"{days} days" };

    private static string Gap(TimeSpan gap)
    {
        var years = (int)(gap.TotalDays / 365.25);
        if (years >= 2) return $"{years} years";
        var months = (int)(gap.TotalDays / 30.44);
        return months >= 13 ? $"{months} months" : "a year";
    }

    private static string TopName(Dictionary<string, int> counts) => counts.MaxBy(a => a.Value).Key;

    private static (int First, int Last) Decades(List<LoggedPlay> w, Func<LoggedPlay, TrackFacts?> facts)
    {
        var decades = w.Select(p => facts(p)!.Year!.Value / 10 * 10).ToList();
        return (decades.Min(), decades.Max());
    }

    private static bool HasGenre(TrackFacts? facts, params string[] words) =>
        facts is not null && facts.Genres.Any(g => words.Any(w => g.Contains(w, StringComparison.OrdinalIgnoreCase)));

    private static List<string> NewArtists(Context c, List<LoggedPlay> week, int n)
    {
        var start = WeekOf(week[0].At);
        return week.Take(n).Select(ListeningTrends.ArtistOf).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(a => c.FirstHeard.TryGetValue(a, out var heard) && heard >= start).ToList();
    }

    // Quick listens: sessions under 20 minutes, among the first n plays of a day.
    private static double QuickSessions(List<LoggedPlay> day, int n) =>
        SessionGroups(day.GetRange(0, n)).Count(s => Finish(s[^1]) - s[0].At < TimeSpan.FromMinutes(20));

    // Stretches of plays in one session where no artist comes up twice.
    private static IEnumerable<List<LoggedPlay>> DifferentArtistRuns(List<LoggedPlay> session)
    {
        var run = new List<LoggedPlay>();
        var artists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in session)
        {
            var artist = ListeningTrends.ArtistOf(p);
            if (artist is null || !artists.Add(artist))
            {
                if (run.Count > 0) yield return run;
                run = [];
                artists.Clear();
                if (artist is null) continue;
                artists.Add(artist);
            }
            run.Add(p);
        }
        if (run.Count > 0) yield return run;
    }

    // Stretches of plays in one session that are all the same song.
    private static IEnumerable<List<LoggedPlay>> SameSongRuns(List<LoggedPlay> session)
    {
        var run = new List<LoggedPlay>();
        foreach (var p in session)
        {
            if (run.Count > 0 && run[^1].Track != p.Track)
            {
                if (run.Count > 1) yield return run;
                run = [];
            }
            run.Add(p);
        }
        if (run.Count > 1) yield return run;
    }

    // Unbroken stretches of plays that match, where no more than a session's gap passes between one and the next.
    private static IEnumerable<List<LoggedPlay>> Runs(List<LoggedPlay> sequence, Func<LoggedPlay, bool> matches)
    {
        var run = new List<LoggedPlay>();
        foreach (var p in sequence)
        {
            if (!matches(p) || (run.Count > 0 && p.At - Finish(run[^1]) > ListeningTrends.SessionGap))
            {
                if (run.Count > 0) yield return run;
                run = [];
                if (!matches(p)) continue;
            }
            run.Add(p);
        }
        if (run.Count > 0) yield return run;
    }

    // Albums of four or more songs played through in track order with nothing left out, each with its plays.
    internal static List<List<LoggedPlay>> CompleteAlbums(List<LoggedPlay> plays, IReadOnlyDictionary<string, TrackFacts> facts)
    {
        var complete = new List<List<LoggedPlay>>();
        var run = new List<LoggedPlay>();
        var last = -1;
        int? size = null;
        void Close()
        {
            if (size is >= AlbumMinimum && run.Count == size) complete.Add(run);
        }
        foreach (var p in plays)
        {
            var f = facts.GetValueOrDefault(p.Track);
            var position = f?.Number is { } n ? (f.Disc ?? 1) * 1000 + n : -1;
            if (run.Count > 0 && p.Album == run[0].Album && position > last && position >= 0)
            {
                run.Add(p);
                last = position;
                continue;
            }
            Close();
            run = string.IsNullOrEmpty(p.Album) || position < 0 ? [] : [p];
            last = position;
            size = f?.AlbumTracks;
        }
        Close();
        return complete;
    }

    private static string HourName(int hour) =>
        new DateTime(2000, 1, 1, hour, 0, 0).ToString("h tt", CultureInfo.InvariantCulture).ToLowerInvariant();
}
