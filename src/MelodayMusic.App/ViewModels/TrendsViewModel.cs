using System.Globalization;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using MelodayMusic.Controls;
using MelodayMusic.Core.Artwork;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;
using MelodayMusic.Core.Services;
using MelodayMusic.Core.Trends;
using MelodayMusic.Services;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace MelodayMusic.ViewModels;

public sealed record NumberStat(string Value, string Label)
{
    public string AutomationName => $"{Label}: {Value}";
}

// Something worth telling about a period: what happened, which song or artist, and when.
public sealed record TrendHighlight(string Title, string Detail, string When, string? Art, string Icon, bool Round = false)
{
    public CornerRadius ArtRadius => Round ? new CornerRadius(40) : (CornerRadius)Application.Current.Resources["MelodayRadiusArtwork"];
    public Visibility DetailVisibility => Helpers.Format.VisibleIfText(Detail);
    public string AutomationName => string.Join(". ", new[] { Title, Detail, When }.Where(s => s.Length > 0));
}

public sealed record ShareRow(string Name, string Percent, double Share, Brush Fill)
{
    public GridLength Filled => new(Math.Max(Share, 0.001), GridUnitType.Star);
    public GridLength Rest => new(Math.Max(1 - Share, 0.001), GridUnitType.Star);
    public string AutomationName => $"{Name}, {Percent}";
}

/// <summary>The songs, albums and artists behind listening-log keys, looked up once and shared by Trends and Monthly Replay.</summary>
public static class TrendItems
{
    private static readonly Dictionary<string, MediaItem> Items = new(StringComparer.Ordinal);

    public static T? Get<T>(string? key) where T : MediaItem => key is null ? null : Items.GetValueOrDefault(key) as T;

    public static async Task FetchAsync(PlexServerClient? client, IEnumerable<string?> keys)
    {
        if (client is null) return;
        var missing = keys.OfType<string>().Where(k => k.Length > 0 && !Items.ContainsKey(k)).Distinct().ToList();
        foreach (var group in missing.Chunk(100))
        {
            try
            {
                foreach (var item in await client.GetItemsAsync(group)) Items[item.RatingKey] = item;
            }
            catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException)
            {
            }
        }
    }
}

/// <summary>One period or month of listening, as TrendReportView shows it. Each fact appears once.</summary>
public sealed partial class TrendsViewModel(ListeningLog log, TrackFactsStore facts, PlexSession session, ArtworkService artwork, ILogger<TrendsViewModel> logger) : ObservableObject
{
    public const int ShortList = 5;
    private const int MostHighlights = 3;
    private const int FewestFreshFinds = 3;
    // Shorter than this, the longest session is a figure in More Numbers rather than a story.
    private static readonly TimeSpan LongSession = TimeSpan.FromHours(1);
    // How long the totals wait for names and colour to arrive with them before showing on their own.
    private static readonly TimeSpan TogetherWithin = TimeSpan.FromMilliseconds(800);

    private static readonly ChipTab GenreTab = new("genres", "Genres");
    private static readonly ChipTab DecadeTab = new("decades", "Decades");
    private static readonly ChipTab HourTab = new("hours", "Time of Day");
    private static readonly ChipTab DayTab = new("days", "Day of the Week");

    private TrendPeriod _period = TrendPeriod.Month;
    private (int Year, int Month)? _month;
    private TrendReport? _report;
    private object? _shown;
    private int _version;

    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool HasData { get; set; }
    [ObservableProperty] public partial string Total { get; set; } = string.Empty;
    [ObservableProperty] public partial string TotalNote { get; set; } = string.Empty;
    [ObservableProperty] public partial string PlaysNote { get; set; } = string.Empty;
    [ObservableProperty] public partial IReadOnlyList<ChartBar>? TimelineBars { get; set; }
    [ObservableProperty] public partial int TimelineLabelEvery { get; set; } = 1;
    [ObservableProperty] public partial Brush? Tint { get; set; }

    [ObservableProperty] public partial bool HasTops { get; set; }
    [ObservableProperty] public partial IReadOnlyList<TopChartEntry>? TopArtists { get; set; }
    [ObservableProperty] public partial IReadOnlyList<TopChartEntry>? TopSongs { get; set; }
    [ObservableProperty] public partial IReadOnlyList<TopChartEntry>? TopAlbums { get; set; }
    [ObservableProperty] public partial bool HasMoreTops { get; set; }
    [ObservableProperty] public partial int TopLimit { get; set; } = ShortList;

    [ObservableProperty] public partial bool HasHighlights { get; set; }
    [ObservableProperty] public partial IReadOnlyList<TrendHighlight>? Highlights { get; set; }

    [ObservableProperty] public partial IReadOnlyList<ChipTab> Patterns { get; set; } = [HourTab, DayTab];
    [ObservableProperty] public partial ChipTab SelectedPattern { get; set; } = HourTab;
    [ObservableProperty] public partial string PatternNote { get; set; } = string.Empty;
    [ObservableProperty] public partial bool ShowsGenres { get; set; }
    [ObservableProperty] public partial IReadOnlyList<ShareRow>? Genres { get; set; }
    [ObservableProperty] public partial IReadOnlyList<ChartBar>? PatternBars { get; set; }
    [ObservableProperty] public partial int PatternLabelEvery { get; set; } = 1;

    [ObservableProperty] public partial bool HasFreshFinds { get; set; }
    [ObservableProperty] public partial IReadOnlyList<MediaItem>? FreshFinds { get; set; }
    [ObservableProperty] public partial bool HasCalendar { get; set; }
    [ObservableProperty] public partial IReadOnlyDictionary<DateOnly, double>? CalendarDays { get; set; }
    [ObservableProperty] public partial string CalendarNote { get; set; } = string.Empty;
    [ObservableProperty] public partial IReadOnlyList<NumberStat>? Numbers { get; set; }
    [ObservableProperty] public partial bool HasEstimates { get; set; }

    public void Show(TrendPeriod period)
    {
        (_period, _month) = (period, null);
        _ = LoadAsync();
    }

    public void Show(int year, int month)
    {
        if (_month != (year, month))
        {
            // Another month's figures shouldn't show under this one's name while it loads.
            HasData = IsEmpty = false;
            TopLimit = ShortList;
            _shown = null;
            _report = null;
        }
        _month = (year, month);
        _ = LoadAsync();
    }

    partial void OnSelectedPatternChanged(ChipTab value) => ShowPattern();

    // Loads are started without being awaited, so a failure is logged here instead of vanishing.
    public async Task LoadAsync()
    {
        try
        {
            await LoadCoreAsync();
        }
        catch (Exception ex)
        {
            _shown = null;
            logger.LogError(ex, "Trends failed to load {Period} {Month}", _period, _month);
        }
    }

    private async Task LoadCoreAsync()
    {
        var version = ++_version;
        var now = DateTimeOffset.Now;
        var (period, month) = (_period, _month);
        var plays = log.Plays();
        var known = facts.Snapshot();
        // Coming back to a page with nothing new to show leaves it, and the place in it, alone.
        var stamp = (period, month, now.Date, plays.Count, plays.Count == 0 ? default : plays[^1].At, known.Count, session.Client is null);
        if (stamp.Equals(_shown)) return;

        var (report, calendar, streak) = await Task.Run(() =>
        {
            var today = DateOnly.FromDateTime(now.DateTime);
            var days = ListeningTrends.Daily(plays, today.AddDays(-7 * 53), today);
            var r = month is { } m
                ? ListeningTrends.BuildMonth(plays, m.Year, m.Month, now, log.Skips(), known)
                : ListeningTrends.Build(plays, period, now, log.Skips(), known);
            return (r, days, Streaks(days, today));
        });
        if (version != _version) return;

        var details = DetailsAsync(report);
        await Task.WhenAny(details, Task.Delay(TogetherWithin));
        if (version != _version) return;
        ShowTotals(report);
        var tint = await details;
        if (version != _version) return;
        if ((Tint as SolidColorBrush)?.Color != tint) Tint = tint is { } colour ? new SolidColorBrush(colour) : null;

        _report = report;
        ShowTops(report);
        var sessionShown = ShowHighlights(report);
        ShowNumbers(report, sessionShown);
        ShowPatterns(report);

        HasCalendar = month is null && period == TrendPeriod.Year && !report.IsEmpty;
        CalendarDays = calendar;
        CalendarNote = streak.Current > 1 ? $"{streak.Current:N0} days in a row right now. Your longest run this past year is {streak.Best:N0}."
            : streak.Best > 1 ? $"Your longest run this past year is {streak.Best:N0} days in a row." : "";
        HasEstimates = report.HasEstimates;
        _shown = stamp;
    }

    // Looks up everything the report names, then takes the charts' colour from the top artist's photo. Without one they stay neutral.
    private async Task<Windows.UI.Color?> DetailsAsync(TrendReport r)
    {
        await TrendItems.FetchAsync(session.Client, r.TopAlbums.Concat(r.TopSongs).Select(e => (string?)e.Key)
            .Concat(r.TopArtists.Concat(r.FreshFinds).Select(a => a.Example))
            .Concat([r.Milestones.LastOrDefault()?.Play.Track, r.Obsession?.Track, r.Comeback?.Example]));
        var photo = TrendItems.Get<Track>(r.TopArtists.FirstOrDefault()?.Example)?.ArtistThumb;
        if (photo is null || (await artwork.GetVibrantColorAsync(photo) ?? await artwork.GetDominantColorAsync(photo)) is not { } found) return null;
        var c = MelodayPalette.Accent(found, dark: true);
        return Windows.UI.Color.FromArgb(255, (byte)(c >> 16), (byte)(c >> 8), (byte)c);
    }

    /// <summary>What the share cards say about the period on screen, with the art they draw on disk. Null until it has loaded.</summary>
    public async Task<(ShareStats Stats, uint? Photo)?> ShareAsync()
    {
        if (_report is not { IsEmpty: false } r) return null;
        string Span()
        {
            if (_month is { } m) return new DateTime(m.Year, m.Month, 1).ToString("MMMM yyyy", CultureInfo.CurrentCulture);
            return r.Period switch
            {
                TrendPeriod.Week => $"Week of {r.From.ToString("MMMM d", CultureInfo.CurrentCulture)}",
                TrendPeriod.Month => r.From.ToString("MMMM yyyy", CultureInfo.CurrentCulture),
                TrendPeriod.Year => r.From.ToString("yyyy", CultureInfo.InvariantCulture),
                _ => $"Since {r.From.ToString("MMMM yyyy", CultureInfo.CurrentCulture)}",
            };
        }
        // The artist line already names the guests, so a card leaves "(feat. …)" off the title.
        static string Plain(string title) => Guests().Replace(title, "") is { Length: > 0 } t ? t : title;
        async Task<IReadOnlyList<ShareLine>> Lines(IReadOnlyList<TopEntry> from, int pictures, Func<TopEntry, (string Title, string By, string? Art)?> about)
        {
            var lines = new List<ShareLine>();
            foreach (var e in from)
                if (about(e) is var (title, by, art))
                    lines.Add(new ShareLine(title, by, e.Plays, lines.Count < pictures ? await artwork.GetLocalPathAsync(art, 1080) : null));
            return lines;
        }
        var artists = await Lines(r.TopArtists, 1, e => (e.Name, "", TrendItems.Get<Track>(e.Example)?.ArtistThumb));
        var songs = await Lines(r.TopSongs, 1, e => TrendItems.Get<Track>(e.Key) is { } t ? (Plain(t.Title), t.DisplayArtist ?? "", t.DisplayThumb) : null);
        var albums = await Lines(r.TopAlbums, r.TopAlbums.Count, e => TrendItems.Get<Album>(e.Key) is { } a ? (a.Title, a.ArtistTitle ?? "", a.Thumb) : null);
        var photo = TrendItems.Get<Track>(r.TopArtists.FirstOrDefault()?.Example)?.ArtistThumb;
        var listener = CultureInfo.CurrentCulture.TextInfo.ToTitleCase(Persona(r.PeakHour ?? 0));
        return (new ShareStats(Span(), r.Seconds, r.Artists, r.Lineup, artists, songs, albums, r.Hours, listener, Hour(r.PeakHour ?? 0)),
            photo is null ? null : await artwork.GetVibrantColorAsync(photo));
    }

    private void ShowTotals(TrendReport r)
    {
        IsEmpty = r.IsEmpty;
        HasData = !r.IsEmpty;
        Total = Time(r.Seconds);
        TotalNote = r.Period == TrendPeriod.AllTime && !r.IsComplete
            ? $"of music since {r.From.ToString("MMMM yyyy", CultureInfo.CurrentCulture)}"
            : "of music" + Compared(r);
        var fresh = r.Period == TrendPeriod.AllTime || r.NewArtists == 0 ? ""
            : r.NewArtists == r.Artists ? ", all new to you"
            : $", {r.NewArtists:N0} new to you";
        PlaysNote = $"{Count(r.Plays, "play")} across {Count(r.Artists, "artist")}{fresh}";
        TimelineLabelEvery = r.Timeline.Count switch { > 20 => 7, > 12 => (int)Math.Ceiling(r.Timeline.Count / 8.0), _ => 1 };
        TimelineBars = Keep(TimelineBars, r.Timeline.Select(b => new ChartBar(b.Label, $"{b.Detail}: {Time(b.Seconds)}", b.Seconds, Time(b.Seconds))));
    }

    private static string Compared(TrendReport r)
    {
        if (r.Change is not { } change) return "";
        var against = r.IsComplete ? r.From.AddMonths(-1).ToString("MMMM", CultureInfo.CurrentCulture)
            : r.Period switch { TrendPeriod.Week => "this time last week", TrendPeriod.Month => "this time last month", _ => "this time last year" };
        if (r.PreviousSeconds is < 60) return $", up from almost nothing {(r.IsComplete ? "in " : "")}{against}";
        return Math.Abs(change) < 0.005 ? $", the same as {against}" : $", {Math.Abs(change):P0} {(change >= 0 ? "more" : "less")} than {against}";
    }

    private void ShowTops(TrendReport r)
    {
        IEnumerable<TopChartEntry> Rank(IReadOnlyList<TopEntry> from, Func<TopEntry, (MediaItem? Item, string Title, string Artist, string Plays, string Note)> about)
        {
            var place = 0;
            for (var i = 0; i < from.Count; i++)
            {
                var (item, title, artist, plays, note) = about(from[i]);
                if (item is null) continue;
                yield return new TopChartEntry(++place, item, title, artist, plays, note,
                    from[i].PreviousRank is { } was ? was - (i + 1) : null, r.HasPreviousRanks && from[i].PreviousRank is null);
            }
        }

        TopArtists = Keep(TopArtists, Rank(r.TopArtists, e =>
        {
            var lead = r.Spotlight is { } s && s.Artist.Key == e.Key ? s : null;
            var since = lead is null ? ""
                : lead.NewThisPeriod && r.Period != TrendPeriod.AllTime ? "New to you"
                : $"First played {lead.FirstHeard.ToString("MMM d, yyyy", CultureInfo.CurrentCulture)}";
            return (ArtistOf(e), e.Name, "", lead is null ? Count(e.Plays, "play") : $"{Count(e.Plays, "play")}, {Time(e.Seconds)}", since);
        }));
        TopSongs = Keep(TopSongs, Rank(r.TopSongs, e => TrendItems.Get<Track>(e.Key) is { } t
            ? (t, t.Title, t.DisplayArtist ?? "", Count(e.Plays, "play"), "") : default));
        TopAlbums = Keep(TopAlbums, Rank(r.TopAlbums, e => TrendItems.Get<Album>(e.Key) is { } a
            ? (a, a.Title, a.ArtistTitle ?? "", Count(e.Plays, "play"), "") : default));
        var lists = new[] { TopArtists, TopSongs, TopAlbums };
        HasTops = lists.Any(l => l.Count > 0);
        HasMoreTops = lists.Any(l => l.Count > ShortList);

        var shown = TopArtists.Select(a => a.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fresh = r.FreshFinds.Where(f => !shown.Contains(f.Name)).Select(ArtistOf).OfType<MediaItem>().DistinctBy(a => a.RatingKey).ToList();
        HasFreshFinds = fresh.Count >= FewestFreshFinds;
        if (FreshFinds is null || !FreshFinds.Select(f => f.RatingKey).SequenceEqual(fresh.Select(f => f.RatingKey))) FreshFinds = fresh;
    }

    private static Artist? ArtistOf(TopEntry e) => TrendItems.Get<Track>(e.Example) is { ArtistRatingKey: { Length: > 0 } key } t
        ? new Artist { RatingKey = key, Title = e.Name, Thumb = t.ArtistThumb } : null;

    // The few best stories of the period, most special first. Returns whether the longest session is one of them.
    private bool ShowHighlights(TrendReport r)
    {
        var all = new List<TrendHighlight>();
        var sessionAt = -1;
        string Day(DateTimeOffset at) => at.ToString(r.Period == TrendPeriod.AllTime ? "MMMM d, yyyy" : "dddd, MMMM d", CultureInfo.CurrentCulture);
        // A song that has left the library can't be named, so there's no story to tell about it.
        if (r.Milestones.LastOrDefault() is { } milestone && TrackName(milestone.Play.Track) is { } milestoneSong)
            all.Add(new($"Your {Ordinal(milestone.Number)} play", milestoneSong, Day(milestone.Play.At), ArtFor(milestone.Play.Track), "Trophy"));
        if (r.Obsession is { } obsession && TrackName(obsession.Track) is { } obsessionSong)
            all.Add(new($"{obsession.Plays:N0} plays in one day", obsessionSong, Day(new DateTimeOffset(obsession.Day.ToDateTime(TimeOnly.MinValue))), ArtFor(obsession.Track), "Repeat"));
        if (r.Comeback is { } comeback)
            all.Add(new($"Back to {comeback.Artist}", $"Your first play of theirs in {Gap(comeback.Gap)}", Day(comeback.At),
                TrendItems.Get<Track>(comeback.Example)?.ArtistThumb, "MicVocal", Round: true));
        if (r.LongestSession is { } session && session.Length >= LongSession)
        {
            sessionAt = all.Count;
            all.Add(new($"{ListeningTrends.Describe(session.Length)} in one sitting", "Your longest session", $"{Day(session.Start)}, from {session.Start.ToString("t", CultureInfo.CurrentCulture)}", null, "Timer"));
        }
        Highlights = Keep(Highlights, all.Take(MostHighlights));
        HasHighlights = Highlights.Count > 0;
        return sessionAt is >= 0 and < MostHighlights;
    }

    private void ShowNumbers(TrendReport r, bool sessionShown)
    {
        var days = DateOnly.FromDateTime(r.To.DateTime).DayNumber - DateOnly.FromDateTime(r.From.DateTime).DayNumber + 1;
        var numbers = new List<NumberStat>
        {
            new($"{r.Songs:N0}", r.Songs == 1 ? "Different song" : "Different songs"),
            new($"{r.Albums:N0}", r.Albums == 1 ? "Album" : "Albums"),
            new(r.Period == TrendPeriod.AllTime ? $"{r.ActiveDays:N0}" : $"{r.ActiveDays:N0} of {days:N0}", "Days with music"),
        };
        if (r.NewSongs > 0 && r.Period != TrendPeriod.AllTime) numbers.Add(new($"{r.NewSongs:N0}", r.NewSongs == 1 ? "Song heard for the first time" : "Songs heard for the first time"));
        if (r.BiggestDay is { } big)
            numbers.Add(new(Time(big.Seconds), $"Biggest day, {big.Day.ToString(r.Period == TrendPeriod.AllTime ? "MMMM d, yyyy" : "MMMM d", CultureInfo.CurrentCulture)}"));
        if (!sessionShown && r.LongestSession is { } session) numbers.Add(new(ListeningTrends.Describe(session.Length), "Longest session"));
        if (r.FinishKnown >= 10)
        {
            numbers.Add(new(Percent((double)r.Finished / r.FinishKnown), "Heard all the way through"));
            numbers.Add(new($"{r.Skips:N0}", r.Skips == 1 ? "Song skipped" : "Songs skipped"));
        }
        if (r.OldestYear is { } oldest) numbers.Add(new(oldest.ToString(CultureInfo.InvariantCulture), "Oldest release"));
        if (r.Countries >= 2) numbers.Add(new($"{r.Countries:N0}", "Countries your artists come from"));
        var source = r.Sources.Where(s => s.Value > 0).OrderByDescending(s => s.Value).FirstOrDefault();
        if (source.Value > 0) numbers.Add(new(Percent((double)source.Value / r.Plays), $"Played from {SourceName(source.Key)}"));
        Numbers = Keep(Numbers, numbers);
    }

    private void ShowPatterns(TrendReport r)
    {
        var tabs = new List<ChipTab>();
        if (r.Genres.Count > 0) tabs.Add(GenreTab);
        if (r.Decades.Count > 0) tabs.Add(DecadeTab);
        tabs.AddRange([HourTab, DayTab]);
        var first = PatternBars is null && Genres is null;
        if (!Patterns.SequenceEqual(tabs)) Patterns = tabs;
        if (first || !tabs.Contains(SelectedPattern)) SelectedPattern = tabs[0];
        ShowPattern();
    }

    // One chart at a time, with what it says in a line above it.
    private void ShowPattern()
    {
        if (_report is not { IsEmpty: false } r || SelectedPattern is null) return;
        ShowsGenres = SelectedPattern == GenreTab;
        if (ShowsGenres)
        {
            var fill = Tint ?? (Brush)Application.Current.Resources["MelodayAccentBrush"];
            Genres = r.Genres.Select(g => new ShareRow(GenreName(g.Name), Percent(g.Share), g.Share, fill)).ToList();
            PatternNote = r.Genres.Count > 0 ? $"{GenreName(r.Genres[0].Name)} led the way, at {Percent(r.Genres[0].Share)} of your listening." : "";
            return;
        }
        IEnumerable<ChartBar> bars;
        if (SelectedPattern == DecadeTab)
        {
            bars = r.Decades.Select(d => new ChartBar(d.Name, $"{d.Name}: {Time(d.Seconds)} ({Percent(d.Share)})", d.Seconds, Percent(d.Share)));
            PatternLabelEvery = 1;
            PatternNote = r.MedianYear is { } year && r.Decades.MaxBy(d => d.Seconds) is { } lead ? $"Mostly the {lead.Name}. Half of what you played came out in {year} or later." : "";
        }
        else if (SelectedPattern == DayTab)
        {
            bars = r.Weekdays.Select((s, d) =>
            {
                var day = (DayOfWeek)((d + 1) % 7);
                return new ChartBar(CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName(day), $"{DayName(day)}: {Time(s)}", s, Time(s));
            });
            PatternLabelEvery = 1;
            PatternNote = r.PeakDay is { } peakDay ? $"You listen most on {DayName(peakDay)}s." : "";
        }
        else
        {
            bars = r.Hours.Select((s, h) => new ChartBar(h % 6 == 0 ? Hour(h) : "", $"{Hour(h)}: {Time(s)}", s, Hour(h)));
            PatternLabelEvery = 6;
            PatternNote = r.PeakHour is { } peak ? $"{Persona(peak)}. You listen most around {Hour(peak)}." : "";
        }
        PatternBars = Keep(PatternBars, bars);
    }

    private static string Hour(int h) => new DateTime(2000, 1, 1, h, 0, 0).ToString("h tt", CultureInfo.CurrentCulture).ToLowerInvariant();
    private static string DayName(DayOfWeek day) => CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(day);

    // The list already shown when the new one is the same, so the page doesn't rebuild what hasn't changed.
    private static IReadOnlyList<T> Keep<T>(IReadOnlyList<T>? shown, IEnumerable<T> next)
    {
        var list = next.ToList();
        return shown is not null && shown.Count == list.Count && shown.Zip(list).All(p => Same(p.First, p.Second)) ? shown : list;
    }

    // Artists are made afresh on every load, so a chart's lines compare by which item they're about rather than by the object.
    private static bool Same(object? a, object? b) => a is TopChartEntry x && b is TopChartEntry y
        ? x.Item.RatingKey == y.Item.RatingKey && x with { Item = y.Item } == y
        : Equals(a, b);

    private static string Persona(int hour) => hour switch
    {
        < 5 => "Late-night listener",
        < 9 => "Early riser",
        < 12 => "Morning person",
        < 17 => "Afternoon listener",
        < 21 => "Evening listener",
        _ => "Night owl",
    };

    private static string? ArtFor(string key) => TrendItems.Get<Track>(key)?.DisplayThumb;

    private static string? TrackName(string key) => TrendItems.Get<Track>(key) is { } t ? $"{t.Title} by {t.DisplayArtist}" : null;

    // Plex writes some genres as "Alternative r&b" and "Edm".
    private static string GenreName(string name) => Acronym().Replace(WordStart().Replace(name, m => m.Value.ToUpperInvariant()), m => m.Value.ToUpperInvariant());

    [GeneratedRegex(@"(?<![\w'’])(?!(?:and|of|the|n)\b)\p{Ll}")] private static partial Regex WordStart();
    [GeneratedRegex(@"\b(?:edm|idm|ebm|uk|us|dj)\b", RegexOptions.IgnoreCase)] private static partial Regex Acronym();
    [GeneratedRegex(@"\s*[\(\[](?:feat|ft|featuring|with)\b[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)] private static partial Regex Guests();

    private static string Gap(TimeSpan gap)
    {
        var days = gap.TotalDays;
        if (days >= 730) return $"{(int)(days / 365):N0} years";
        if (days >= 365) return "over a year";
        return $"{(int)(days / 30.4)} months";
    }

    private static string Ordinal(int n)
    {
        var suffix = (n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return n == 1 ? "first" : $"{n:N0}{suffix}";
    }

    private static string Percent(double share) => share is > 0 and < 0.01 ? "under 1%" : share.ToString("P0", CultureInfo.CurrentCulture);

    private static (int Current, int Best) Streaks(IReadOnlyDictionary<DateOnly, double> days, DateOnly today)
    {
        var best = 0;
        var run = 0;
        var previous = DateOnly.MinValue;
        foreach (var day in days.Where(d => d.Value > 0).Select(d => d.Key).Order())
        {
            run = previous != DateOnly.MinValue && day == previous.AddDays(1) ? run + 1 : 1;
            best = Math.Max(best, run);
            previous = day;
        }
        var current = previous >= today.AddDays(-1) ? run : 0;
        return (current, best);
    }

    private static string Time(double seconds) => ListeningTrends.Describe(TimeSpan.FromSeconds(seconds));
    private static string Count(int n, string one) => $"{n:N0} {(n == 1 ? one : one + "s")}";

    private static string SourceName(ListenSource s) => s switch
    {
        ListenSource.Meloday => "Meloday",
        ListenSource.Mix => "your mixes",
        ListenSource.Radio => "radio",
        ListenSource.Playlist => "your playlists",
        _ => "your library",
    };
}
