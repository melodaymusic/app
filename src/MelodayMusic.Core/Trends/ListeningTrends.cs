namespace MelodayMusic.Core.Trends;

public enum TrendPeriod
{
    Week,
    Month,
    Year,
    AllTime,
}

public sealed record TopEntry(string Key, string Name, int Plays, double Seconds)
{
    public string? Example { get; init; }
    // Where this sat in the last full period before this one; null when it wasn't played then.
    public int? PreviousRank { get; init; }
}

// A share of the listening time, such as a genre or a decade.
public sealed record ShareEntry(string Name, double Seconds, double Share);

// The top artist up close: how much of the period was theirs and when you first played them.
public sealed record ArtistSpotlight(TopEntry Artist, double Share, int Songs, DateTimeOffset FirstHeard, bool NewThisPeriod, string? TopSong, int TopSongPlays);

// A round number of plays reached in this period, such as your 1,000th song.
public sealed record Milestone(int Number, LoggedPlay Play);

// The most times one song was played in a single day.
public sealed record SongDay(string Track, string Artist, DateOnly Day, int Plays);

// An artist you went back to after a long time away.
public sealed record Comeback(string Artist, string Example, TimeSpan Gap, DateTimeOffset At);

// One month in Replay: how much was played, and its leading artists for the cover.
public sealed record MonthSummary(int Year, int Month, int Plays, double Seconds, IReadOnlyList<TopEntry> TopArtists);

public sealed record TrendBar(string Label, string Detail, double Seconds);

public sealed record TrendReport(
    TrendPeriod Period,
    DateTimeOffset From,
    DateTimeOffset To,
    int Plays,
    double Seconds,
    int Artists,
    int Albums,
    int Songs,
    int ActiveDays,
    int NewArtists,
    int? PreviousPlays,
    double? PreviousSeconds,
    IReadOnlyList<TopEntry> TopArtists,
    IReadOnlyList<TopEntry> TopAlbums,
    IReadOnlyList<TopEntry> TopSongs,
    IReadOnlyList<string> Discovered,
    double[] Hours,
    double[] Weekdays,
    IReadOnlyList<TrendBar> Timeline,
    IReadOnlyDictionary<ListenSource, int> Sources,
    (DateTimeOffset Start, TimeSpan Length)? LongestSession,
    (DateOnly Day, double Seconds)? BiggestDay,
    bool HasEstimates)
{
    public IReadOnlyList<TopEntry> FreshFinds { get; init; } = [];
    // More names than the top ten, for the festival poster among the share cards.
    public IReadOnlyList<string> Lineup { get; init; } = [];
    // A finished month seen in Replay, rather than one still going.
    public bool IsComplete { get; init; }
    // Whether the period before had any plays to rank against.
    public bool HasPreviousRanks { get; init; }
    public ArtistSpotlight? Spotlight { get; init; }
    // Genres and decades by listening time, from the song details Plex gives. Empty until those are read.
    public IReadOnlyList<ShareEntry> Genres { get; init; } = [];
    public IReadOnlyList<ShareEntry> Decades { get; init; } = [];
    public int? MedianYear { get; init; }
    public int? OldestYear { get; init; }
    public int Countries { get; init; }
    public int NewSongs { get; init; }
    public IReadOnlyList<Milestone> Milestones { get; init; } = [];
    public SongDay? Obsession { get; init; }
    public Comeback? Comeback { get; init; }
    public int Skips { get; init; }
    // Plays where we know whether the song was heard through, and how many were.
    public int FinishKnown { get; init; }
    public int Finished { get; init; }
    public bool IsEmpty => Plays == 0;
    public int? PeakHour => IsEmpty ? null : Array.IndexOf(Hours, Hours.Max());
    public DayOfWeek? PeakDay => IsEmpty ? null : (DayOfWeek)((Array.IndexOf(Weekdays, Weekdays.Max()) + 1) % 7);
    public double? Change => PreviousSeconds is > 0 and var before ? (Seconds - before) / before : null;
}

public static class ListeningTrends
{
    public static readonly TimeSpan SessionGap = TimeSpan.FromMinutes(20);
    private const int TopCount = 10;
    private const int CoverArtists = 12;
    private const int LineupCount = 21;

    public static (DateTimeOffset From, DateTimeOffset To) Range(TrendPeriod period, DateTimeOffset now, DateTimeOffset? first = null)
    {
        var today = new DateTimeOffset(now.Date, now.Offset);
        var from = period switch
        {
            TrendPeriod.Week => today.AddDays(-(((int)now.DayOfWeek + 6) % 7)),
            TrendPeriod.Month => new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, now.Offset),
            TrendPeriod.Year => new DateTimeOffset(now.Year, 1, 1, 0, 0, 0, now.Offset),
            _ => first is { } f && f < now ? new DateTimeOffset(f.Date, f.Offset) : today,
        };
        return (from, now);
    }

    public static (DateTimeOffset From, DateTimeOffset To)? Previous(TrendPeriod period, DateTimeOffset from, DateTimeOffset to)
    {
        var start = period switch
        {
            TrendPeriod.Week => from.AddDays(-7),
            TrendPeriod.Month => from.AddMonths(-1),
            TrendPeriod.Year => from.AddYears(-1),
            _ => (DateTimeOffset?)null,
        };
        return start is { } s ? (s, s + (to - from)) : null;
    }

    // The last full period before the one starting at from, for ranking against.
    public static (DateTimeOffset From, DateTimeOffset To)? PreviousFull(TrendPeriod period, DateTimeOffset from) => period switch
    {
        TrendPeriod.Week => (from.AddDays(-7), from),
        TrendPeriod.Month => (from.AddMonths(-1), from),
        TrendPeriod.Year => (from.AddYears(-1), from),
        _ => null,
    };

    public static TrendReport Build(IReadOnlyList<LoggedPlay> log, TrendPeriod period, DateTimeOffset now,
        IReadOnlyList<LoggedPlay>? skips = null, IReadOnlyDictionary<string, TrackFacts>? facts = null)
    {
        (log, skips) = Split(log, skips);
        var (from, to) = Range(period, now, log.Count > 0 ? log[0].At : null);
        return Report(log, skips, facts, period, from, to, Previous(period, from, to), complete: false);
    }

    // One calendar month, finished or still going, for Replay.
    public static TrendReport BuildMonth(IReadOnlyList<LoggedPlay> log, int year, int month, DateTimeOffset now,
        IReadOnlyList<LoggedPlay>? skips = null, IReadOnlyDictionary<string, TrackFacts>? facts = null)
    {
        (log, skips) = Split(log, skips);
        var from = new DateTimeOffset(year, month, 1, 0, 0, 0, now.Offset);
        var end = from.AddMonths(1).AddTicks(-1);
        if (end < now) return Report(log, skips, facts, TrendPeriod.Month, from, end, (from.AddMonths(-1), from), complete: true);
        return Report(log, skips, facts, TrendPeriod.Month, from, now, Previous(TrendPeriod.Month, from, now), complete: false);
    }

    // Every month with any listening, newest first.
    public static IReadOnlyList<MonthSummary> Months(IReadOnlyList<LoggedPlay> log)
    {
        return log.Where(p => !p.Skipped).GroupBy(p => (p.At.Year, p.At.Month))
            .OrderByDescending(g => g.Key.Year).ThenByDescending(g => g.Key.Month)
            .Select(g =>
            {
                var plays = g.ToList();
                return new MonthSummary(g.Key.Year, g.Key.Month, plays.Count, plays.Sum(p => (double)p.Seconds), TopArtists(plays, CoverArtists));
            }).ToList();
    }

    // Who goes on each month's cover: the month's top artist, or the next one down when they're already on an earlier month of the
    // same year. Months are taken oldest first, so a finished month keeps its cover as new ones arrive.
    public static IReadOnlyDictionary<(int Year, int Month), TopEntry> Covers(IReadOnlyList<MonthSummary> months, Func<TopEntry, bool> hasPhoto)
    {
        var covers = new Dictionary<(int Year, int Month), TopEntry>();
        foreach (var year in months.GroupBy(m => m.Year))
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var month in year.OrderBy(m => m.Month))
            {
                var pictured = month.TopArtists.Where(hasPhoto).ToList();
                if ((pictured.FirstOrDefault(a => !used.Contains(a.Key)) ?? pictured.FirstOrDefault()) is not { } artist) continue;
                used.Add(artist.Key);
                covers[(month.Year, month.Month)] = artist;
            }
        }
        return covers;
    }

    private static (IReadOnlyList<LoggedPlay> Log, IReadOnlyList<LoggedPlay>? Skips) Split(IReadOnlyList<LoggedPlay> log, IReadOnlyList<LoggedPlay>? skips)
    {
        if (log.Any(p => p.Skipped))
        {
            skips = (skips ?? []).Concat(log.Where(p => p.Skipped)).ToList();
            log = log.Where(p => !p.Skipped).ToList();
        }
        for (var i = 1; i < log.Count; i++)
            if (log[i].At < log[i - 1].At) return (log.OrderBy(p => p.At).ToList(), skips);
        return (log, skips);
    }

    private static TrendReport Report(IReadOnlyList<LoggedPlay> log, IReadOnlyList<LoggedPlay>? skips, IReadOnlyDictionary<string, TrackFacts>? facts,
        TrendPeriod period, DateTimeOffset from, DateTimeOffset to, (DateTimeOffset From, DateTimeOffset To)? before, bool complete)
    {
        var plays = log.Where(p => p.At >= from && p.At <= to).ToList();

        int? previousPlays = null;
        double? previousSeconds = null;
        if (before is { } b)
        {
            var earlier = log.Where(p => p.At >= b.From && p.At < b.To).ToList();
            previousPlays = earlier.Count;
            previousSeconds = earlier.Sum(p => (double)p.Seconds);
        }

        var known = new HashSet<string>(log.Where(p => p.At < from).Select(p => ArtistOf(p)).OfType<string>(), StringComparer.OrdinalIgnoreCase);
        var discovered = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in plays)
            if (ArtistOf(p) is { } a && seen.Add(a) && !known.Contains(a)) discovered.Add(a);

        var hours = new double[24];
        var weekdays = new double[7];
        foreach (var p in plays)
        {
            hours[p.At.Hour] += p.Seconds;
            weekdays[((int)p.At.DayOfWeek + 6) % 7] += p.Seconds;
        }

        var days = plays.GroupBy(p => DateOnly.FromDateTime(p.At.DateTime)).Select(g => (Day: g.Key, Seconds: g.Sum(p => (double)p.Seconds))).ToList();
        var biggest = days.Count == 0 ? ((DateOnly, double)?)null : days.MaxBy(d => d.Seconds);

        IReadOnlyList<TopEntry> topArtists = TopArtists(plays, TopCount);
        IReadOnlyList<TopEntry> topAlbums = TopAlbums(plays, TopCount);
        IReadOnlyList<TopEntry> topSongs = TopSongs(plays, TopCount);

        var hasRanks = false;
        if (PreviousFull(period, from) is { } full)
        {
            var then = log.Where(p => p.At >= full.From && p.At < full.To).ToList();
            if (then.Count > 0)
            {
                hasRanks = true;
                topArtists = Ranked(topArtists, TopArtists(then, int.MaxValue), StringComparer.OrdinalIgnoreCase);
                topAlbums = Ranked(topAlbums, TopAlbums(then, int.MaxValue), StringComparer.Ordinal);
                topSongs = Ranked(topSongs, TopSongs(then, int.MaxValue), StringComparer.Ordinal);
            }
        }

        var sources = plays.GroupBy(p => p.Source).ToDictionary(g => g.Key, g => g.Count());
        var longest = LongestSession(plays);

        var report = new TrendReport(period, from, to, plays.Count, plays.Sum(p => (double)p.Seconds),
            seen.Count, plays.Select(p => p.Album).Where(a => !string.IsNullOrEmpty(a)).Distinct().Count(),
            plays.Select(p => p.Track).Distinct().Count(), days.Count, discovered.Count,
            previousPlays, previousSeconds, topArtists, topAlbums, topSongs, discovered.Take(TopCount).ToList(),
            hours, weekdays, Timeline(plays, period, from, to), sources, longest, biggest,
            plays.Any(p => p.Estimated));

        var fresh = new HashSet<string>(discovered, StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<TopEntry> freshFinds = period == TrendPeriod.AllTime ? [] : TopArtists(plays.Where(p => ArtistOf(p) is { } a && fresh.Contains(a)).ToList(), TopCount);

        var knownSongs = new HashSet<string>(log.Where(p => p.At < from).Select(p => p.Track), StringComparer.Ordinal);
        var periodSkips = (skips ?? []).Count(p => p.At >= from && p.At <= to);
        var finishKnown = plays.Where(p => p.Finished is not null).ToList();

        return Sound(report with
        {
            FreshFinds = freshFinds,
            Lineup = TopArtists(plays, LineupCount).Select(a => a.Name).ToList(),
            IsComplete = complete,
            HasPreviousRanks = hasRanks,
            Spotlight = Spotlight(log, plays, topArtists.FirstOrDefault(), from),
            NewSongs = period == TrendPeriod.AllTime ? 0 : plays.Select(p => p.Track).Distinct(StringComparer.Ordinal).Count(t => !knownSongs.Contains(t)),
            Milestones = Milestones(log, from, to),
            Obsession = Obsession(plays),
            Comeback = Comeback(log, from, to),
            Skips = periodSkips,
            FinishKnown = finishKnown.Count,
            Finished = finishKnown.Count(p => p.Finished == true),
        }, plays, facts);
    }

    private static TrendReport Sound(TrendReport report, List<LoggedPlay> plays, IReadOnlyDictionary<string, TrackFacts>? facts)
    {
        if (facts is not { Count: > 0 }) return report;
        var genres = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var decades = new Dictionary<int, double>();
        var years = new List<int>();
        var countries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        double genreSeconds = 0, decadeSeconds = 0;
        foreach (var p in plays)
        {
            if (!facts.TryGetValue(p.Track, out var f)) continue;
            var tags = f.Genres.Where(g => !string.IsNullOrWhiteSpace(g)).Take(3).ToList();
            if (tags.Count > 0)
            {
                genreSeconds += p.Seconds;
                foreach (var g in tags)
                {
                    var key = g.Trim();
                    names.TryAdd(key, key);
                    genres[key] = genres.GetValueOrDefault(key) + (double)p.Seconds / tags.Count;
                }
            }
            if (f.Year is { } year && year >= 1900 && year <= report.To.Year + 1)
            {
                decadeSeconds += p.Seconds;
                decades[year / 10 * 10] = decades.GetValueOrDefault(year / 10 * 10) + p.Seconds;
                years.Add(year);
            }
            foreach (var c in f.Countries) countries.Add(c);
        }
        years.Sort();
        return report with
        {
            Genres = genreSeconds <= 0 ? [] : genres.OrderByDescending(g => g.Value).Take(6)
                .Select(g => new ShareEntry(names[g.Key], g.Value, g.Value / genreSeconds)).ToList(),
            Decades = decadeSeconds <= 0 ? [] : decades.OrderBy(d => d.Key).Select(d => new ShareEntry($"{d.Key}s", d.Value, d.Value / decadeSeconds)).ToList(),
            MedianYear = years.Count == 0 ? null : years[years.Count / 2],
            OldestYear = years.Count == 0 ? null : years[0],
            Countries = countries.Count,
        };
    }

    private static IReadOnlyList<TopEntry> Ranked(IReadOnlyList<TopEntry> now, IReadOnlyList<TopEntry> then, StringComparer comparer)
    {
        var ranks = new Dictionary<string, int>(comparer);
        for (var i = 0; i < then.Count; i++) ranks.TryAdd(then[i].Key, i + 1);
        return now.Select(e => e with { PreviousRank = ranks.TryGetValue(e.Key, out var rank) ? rank : null }).ToList();
    }

    private static List<TopEntry> TopArtists(List<LoggedPlay> plays, int count) =>
        plays.Where(p => ArtistOf(p) is not null)
            .GroupBy(p => ArtistOf(p)!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new TopEntry(g.Key, g.First().Artist!.Trim(), g.Count(), g.Sum(p => (double)p.Seconds))
            {
                Example = g.GroupBy(p => p.Track).OrderByDescending(t => t.Count()).First().Key,
            })
            .OrderByDescending(e => e.Plays).ThenByDescending(e => e.Seconds).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .Take(count).ToList();

    private static List<TopEntry> TopAlbums(List<LoggedPlay> plays, int count) =>
        plays.Where(p => !string.IsNullOrEmpty(p.Album))
            .GroupBy(p => p.Album!)
            .Select(g => new TopEntry(g.Key, g.First().Artist ?? "", g.Count(), g.Sum(p => (double)p.Seconds)))
            .OrderByDescending(e => e.Plays).ThenByDescending(e => e.Seconds).ThenBy(e => e.Key, StringComparer.Ordinal)
            .Take(count).ToList();

    private static List<TopEntry> TopSongs(List<LoggedPlay> plays, int count) =>
        plays.GroupBy(p => p.Track)
            .Select(g => new TopEntry(g.Key, g.First().Artist ?? "", g.Count(), g.Sum(p => (double)p.Seconds)))
            .OrderByDescending(e => e.Plays).ThenByDescending(e => e.Seconds).ThenBy(e => e.Key, StringComparer.Ordinal)
            .Take(count).ToList();

    private static ArtistSpotlight? Spotlight(IReadOnlyList<LoggedPlay> log, List<LoggedPlay> plays, TopEntry? top, DateTimeOffset from)
    {
        if (top is null) return null;
        var total = plays.Sum(p => (double)p.Seconds);
        var theirs = plays.Where(p => string.Equals(ArtistOf(p), top.Key, StringComparison.OrdinalIgnoreCase)).ToList();
        var first = log.First(p => string.Equals(ArtistOf(p), top.Key, StringComparison.OrdinalIgnoreCase)).At;
        var song = theirs.GroupBy(p => p.Track).OrderByDescending(g => g.Count()).First();
        return new ArtistSpotlight(top, total > 0 ? top.Seconds / total : 0, theirs.Select(p => p.Track).Distinct().Count(),
            first, first >= from, song.Key, song.Count());
    }

    // Round numbers of plays: every one of these, then every 5,000.
    private static readonly int[] MilestoneSteps = [1, 100, 250, 500, 1000, 2500, 5000];

    internal static bool IsMilestone(int n) => MilestoneSteps.Contains(n) || (n > 5000 && n % 5000 == 0);

    private static IReadOnlyList<Milestone> Milestones(IReadOnlyList<LoggedPlay> log, DateTimeOffset from, DateTimeOffset to)
    {
        var found = new List<Milestone>();
        for (var i = 0; i < log.Count; i++)
        {
            if (log[i].At > to) break;
            if (log[i].At >= from && IsMilestone(i + 1)) found.Add(new Milestone(i + 1, log[i]));
        }
        return found;
    }

    private static SongDay? Obsession(List<LoggedPlay> plays)
    {
        var best = plays.GroupBy(p => (Day: DateOnly.FromDateTime(p.At.DateTime), p.Track))
            .Select(g => (g.Key.Day, g.Key.Track, Artist: g.First().Artist ?? "", Plays: g.Count()))
            .OrderByDescending(g => g.Plays).ThenBy(g => g.Day).FirstOrDefault();
        return best.Plays >= 3 ? new SongDay(best.Track, best.Artist, best.Day, best.Plays) : null;
    }

    // Long enough away that going back is worth a mention.
    public static readonly TimeSpan ComebackGap = TimeSpan.FromDays(90);

    private static Comeback? Comeback(IReadOnlyList<LoggedPlay> log, DateTimeOffset from, DateTimeOffset to)
    {
        var last = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        Comeback? best = null;
        foreach (var p in log)
        {
            if (p.At > to) break;
            if (ArtistOf(p) is not { } artist) continue;
            if (p.At >= from && last.TryGetValue(artist, out var before) && p.At - before is var gap && gap >= ComebackGap && (best is null || gap > best.Gap))
                best = new Comeback(p.Artist!.Trim(), p.Track, gap, p.At);
            last[artist] = p.At;
        }
        return best;
    }

    public static IReadOnlyDictionary<DateOnly, double> Daily(IReadOnlyList<LoggedPlay> log, DateOnly from, DateOnly to)
    {
        var days = new Dictionary<DateOnly, double>();
        foreach (var p in log)
        {
            var day = DateOnly.FromDateTime(p.At.DateTime);
            if (day < from || day > to) continue;
            days[day] = days.GetValueOrDefault(day) + p.Seconds;
        }
        return days;
    }

    internal static string? ArtistOf(LoggedPlay p)
    {
        var name = p.Artist?.Trim();
        return string.IsNullOrEmpty(name) || name.Equals("Various Artists", StringComparison.OrdinalIgnoreCase) ? null : name;
    }

    private static (DateTimeOffset, TimeSpan)? LongestSession(List<LoggedPlay> plays)
    {
        (DateTimeOffset Start, TimeSpan Length)? best = null;
        DateTimeOffset? start = null;
        DateTimeOffset end = default;
        foreach (var p in plays)
        {
            if (start is null || p.At - end > SessionGap) start = p.At;
            end = p.At + TimeSpan.FromSeconds(p.Seconds);
            var length = end - start.Value;
            if (best is null || length > best.Value.Length) best = (start.Value, length);
        }
        return best;
    }

    private static IReadOnlyList<TrendBar> Timeline(List<LoggedPlay> plays, TrendPeriod period, DateTimeOffset from, DateTimeOffset to)
    {
        var bars = new List<TrendBar>();
        switch (period)
        {
            case TrendPeriod.Week:
            case TrendPeriod.Month:
            {
                var byDay = plays.GroupBy(p => DateOnly.FromDateTime(p.At.DateTime)).ToDictionary(g => g.Key, g => g.Sum(p => (double)p.Seconds));
                var first = DateOnly.FromDateTime(from.DateTime);
                var count = period == TrendPeriod.Week ? 7 : DateTime.DaysInMonth(from.Year, from.Month);
                for (var i = 0; i < count; i++)
                {
                    var day = first.AddDays(i);
                    bars.Add(new TrendBar(period == TrendPeriod.Week ? day.ToString("ddd") : day.Day.ToString(),
                        day.ToString("dddd, MMMM d"), byDay.GetValueOrDefault(day)));
                }
                break;
            }
            case TrendPeriod.Year:
            {
                var byMonth = plays.GroupBy(p => p.At.Month).ToDictionary(g => g.Key, g => g.Sum(p => (double)p.Seconds));
                for (var m = 1; m <= 12; m++)
                {
                    var month = new DateTime(from.Year, m, 1);
                    bars.Add(new TrendBar(month.ToString("MMM"), month.ToString("MMMM yyyy"), byMonth.GetValueOrDefault(m)));
                }
                break;
            }
            default:
            {
                var byYear = plays.GroupBy(p => p.At.Year).ToDictionary(g => g.Key, g => g.Sum(p => (double)p.Seconds));
                for (var y = from.Year; y <= to.Year; y++)
                    bars.Add(new TrendBar(y.ToString(), y.ToString(), byYear.GetValueOrDefault(y)));
                break;
            }
        }
        return bars;
    }

    public static string Describe(TimeSpan time)
    {
        var minutes = (long)Math.Floor(time.TotalMinutes);
        if (minutes >= 6000) return $"{minutes / 60:N0}h";
        return minutes >= 60 ? $"{minutes / 60}h {minutes % 60}m" : $"{minutes}m";
    }
}
