using MelodayMusic.Core.Taste;

namespace MelodayMusic.Core.Meloday;

/// <summary>
/// What the listener plays at one part of one day, read from the taste profile. Every play counts by how close it
/// was to this part of the day and this weekday, and how recent it was. A song scores high when it's played a lot
/// now and, more so, when it belongs to now: played at this time more than the listener's music is in general, on
/// several different days rather than in one binge. The same goes for artists, genres, moods and decades.
/// </summary>
public sealed class MelodayMoment
{
    /// <summary>Play weight that pulls a little-played song's lift towards ordinary, so one play doesn't make a habit.</summary>
    public const double Prior = 1.5;

    /// <summary>A play counts towards a habit when it's at least this close to now.</summary>
    public const double HabitCloseness = 0.5;

    private readonly Dictionary<string, Slot> _tracks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Slot> _albums = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Slot> _artists = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Slot> _genres = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Slot> _moods = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Slot> _eras = new(StringComparer.Ordinal);
    private double _now, _all;

    private sealed class Slot
    {
        public double Now;
        public double All;
        public readonly HashSet<int> Days = [];
        public double Score;
    }

    public static MelodayMoment Empty { get; } = new();

    public MelodayPeriod? Period { get; private init; }

    /// <summary>Songs played close to now, best first.</summary>
    public IReadOnlyList<string> Songs { get; private set; } = [];

    /// <summary>Plays close enough to now to count towards a habit.</summary>
    public int NearPlays { get; private set; }

    /// <summary>Different artists among those plays.</summary>
    public int NearArtists { get; private set; }

    public string DominantGenre { get; private set; } = "Eclectic";
    public string DominantMood { get; private set; } = "Vibes";

    /// <summary>How close an hour is to a part of the day: 1 inside it, falling off over the next two hours either side.</summary>
    public static double HourCloseness(int hour, IReadOnlyCollection<int> periodHours)
    {
        var distance = periodHours.Min(h => Math.Min(Math.Abs(hour - h), 24 - Math.Abs(hour - h)));
        return distance switch { 0 => 1, 1 => 0.55, 2 => 0.2, _ => 0.04 };
    }

    /// <summary>How close a weekday is to today: the same day counts most, then the days either side, then the same kind of day.</summary>
    public static double DayCloseness(DayOfWeek played, DayOfWeek today)
    {
        if (played == today) return 1;
        var gap = Math.Abs((int)played - (int)today);
        if (Math.Min(gap, 7 - gap) == 1) return 0.6;
        return IsWeekend(played) == IsWeekend(today) ? 0.45 : 0.2;
    }

    private static bool IsWeekend(DayOfWeek day) => day is DayOfWeek.Saturday or DayOfWeek.Sunday;

    /// <param name="sameDayOnly">Count only plays on today's weekday, for "this part of your Mondays".</param>
    public static MelodayMoment Build(TasteProfile profile, MelodayPeriod period, DateTimeOffset now, bool sameDayOnly = false)
    {
        var moment = new MelodayMoment { Period = period };
        var nearArtists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var today = now.DayOfWeek;
        var closeness = new double[24];
        for (var h = 0; h < 24; h++) closeness[h] = HourCloseness(h, period.Hours);

        foreach (var play in profile.TimedPlays)
        {
            var all = (double)play.Weight;
            var near = closeness[play.Hour] * (sameDayOnly ? (play.Day == today ? 1 : 0) : DayCloseness(play.Day, today));
            var weight = all * near;
            var habit = near >= HabitCloseness;
            if (habit)
            {
                moment.NearPlays++;
                if (play.Artist is { } name) nearArtists.Add(name);
            }
            moment._now += weight;
            moment._all += all;
            Add(moment._tracks, play.Key, weight, all, habit, play.Date);
            if (play.AlbumKey is { Length: > 0 } album) Add(moment._albums, album, weight, all, habit, play.Date);
            if (play.Artist is { } artist) Add(moment._artists, artist, weight, all, habit, play.Date);
            if (profile.TagsOf(play.AlbumKey) is not { } tags) continue;
            foreach (var g in tags.Genres) Add(moment._genres, g, weight, all, habit, play.Date);
            foreach (var m in tags.Moods) Add(moment._moods, m, weight, all, habit, play.Date);
            if (tags.Year is > 1900 and var year) Add(moment._eras, $"{year / 10 * 10}s", weight, all, habit, play.Date);
        }
        moment.NearArtists = nearArtists.Count;
        if (moment._now <= 0) return moment;

        var share = moment._now / moment._all;
        foreach (var slots in new[] { moment._tracks, moment._albums, moment._artists, moment._genres, moment._moods, moment._eras }) Rank(slots, share);
        moment.Songs = moment._tracks.Where(t => t.Value.Score > 0).OrderByDescending(t => t.Value.Score).Select(t => t.Key).ToList();
        moment.DominantGenre = Top(moment._genres) ?? "Eclectic";
        moment.DominantMood = Top(moment._moods) ?? "Vibes";
        return moment;
    }

    private static void Add(Dictionary<string, Slot> into, string key, double now, double all, bool habit, int date)
    {
        if (!into.TryGetValue(key, out var slot)) into[key] = slot = new Slot();
        slot.Now += now;
        slot.All += all;
        if (habit) slot.Days.Add(date);
    }

    // Score = strength now (log-scaled against the strongest) x how much it belongs to now x how much of a habit it is
    // x whether it's played at this time at all (so when nothing is near, nothing scores high).
    private static void Rank(Dictionary<string, Slot> slots, double share)
    {
        if (slots.Count == 0) return;
        var strongest = slots.Values.Max(s => s.Now);
        if (strongest <= 0) return;
        foreach (var slot in slots.Values)
        {
            if (slot.Now <= 0) continue;
            var strength = Math.Log(1 + slot.Now) / Math.Log(1 + strongest);
            var lift = (slot.Now + Prior * share) / (slot.All + Prior) / share;
            var belongs = Math.Clamp((lift - 0.8) / 1.7, 0, 1);
            var habit = Math.Min(slot.Days.Count / 4.0, 1);
            var present = Math.Min(1, slot.Now / slot.All / 0.25); // played at this time at all, not only hours away
            slot.Score = strength * (0.4 + 0.6 * belongs) * (0.7 + 0.3 * habit) * present;
        }
    }

    private static string? Top(Dictionary<string, Slot> slots) =>
        slots.Count == 0 ? null : slots.MaxBy(s => s.Value.Score) is { Value.Score: > 0 } best ? best.Key : null;

    private static double Score(Dictionary<string, Slot> slots, string? key) =>
        key is not null && slots.TryGetValue(key.Trim(), out var slot) ? slot.Score : 0;

    /// <summary>How much this song belongs to now, 0 to 1.</summary>
    public double Track(string key) => Score(_tracks, key);

    public double Artist(string? name) => Score(_artists, name);

    public double Genre(string genre) => Score(_genres, genre);

    public double Mood(string mood) => Score(_moods, mood);

    public double Era(int? year) => year is > 1900 and var y ? Score(_eras, $"{y / 10 * 10}s") : 0;

    /// <summary>The best of a song's genres and moods for now, with moods counting a little less.</summary>
    public double Tags(IEnumerable<string> genres, IEnumerable<string> moods) =>
        Math.Max(genres.Select(Genre).DefaultIfEmpty(0).Max(), 0.8 * moods.Select(Mood).DefaultIfEmpty(0).Max());

    public double Album(string? key) => Score(_albums, key);

    /// <summary>The albums that most belong to now, best first.</summary>
    public IReadOnlyList<string> TopAlbums(int count) =>
        _albums.Where(a => a.Value.Score > 0).OrderByDescending(a => a.Value.Score).Take(count).Select(a => a.Key).ToList();

    /// <summary>The artists that most belong to now, best first.</summary>
    public IReadOnlyList<string> TopArtists(int count) =>
        _artists.Where(a => a.Value.Score > 0).OrderByDescending(a => a.Value.Score).Take(count).Select(a => a.Key).ToList();

    /// <summary>How many different days the song was played close to now.</summary>
    public int Habit(string key) => _tracks.TryGetValue(key, out var slot) ? slot.Days.Count : 0;
}
