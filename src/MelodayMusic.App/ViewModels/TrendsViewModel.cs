using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MelodayMusic.Controls;
using MelodayMusic.Core.Artwork;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;
using MelodayMusic.Core.Services;
using MelodayMusic.Core.Trends;

namespace MelodayMusic.ViewModels;

public sealed record RecapStat(string Value, string Label);

// One sticker in the Stickers list. When says when it was earned; a sticker still to earn shows how close you've come.
public sealed record StickerTile(string Id, string Name, string Image, string Detail, string When, bool Earned, bool IsNew,
    double Progress = 0, string ProgressText = "", bool HasBar = false)
{
    public static string ImageFor(string id, bool earned) => earned ? $"ms-appx:///Assets/Stickers/{id}.png" : $"ms-appx:///Assets/Stickers/Locked/{id}.png";

    public Uri ImageUri => new(Image);
    public double NameOpacity => Earned ? 1 : 0.75;
    public Microsoft.UI.Xaml.Visibility NewVisibility => IsNew ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
    public Microsoft.UI.Xaml.Visibility WhenVisibility => When.Length == 0 ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;
    public Microsoft.UI.Xaml.Visibility ProgressVisibility => ProgressText.Length == 0 ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;
    public Microsoft.UI.Xaml.Visibility BarVisibility => HasBar ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
    public string AutomationName => $"{Name}, {(IsNew ? "new sticker" : Earned ? When : "not earned yet")}. {Detail} {ProgressText}".Trim();
}

public sealed record StickerGroup(string Title, string Count, IReadOnlyList<StickerTile> Stickers);

// A holographic sticker: an album of the month or artist of the year, with its cover or photo.
public sealed record HoloTile(string Key, string Title, string Period, string Detail, string? Art, MediaItem Target)
{
    public string AutomationName => $"{Title}, {Period}. {Detail}";
}

// What a sticker's details show: the sticker, when it was earned or how close you are, and the songs, albums or artists
// that earned it.
public sealed record StickerDetails(BadgeInfo Info, StickerRecord? Record, string Heading, IReadOnlyList<Track> Tracks, IReadOnlyList<Album> Albums,
    IReadOnlyList<(Artist Artist, string Note)> Artists)
{
    public bool Earned => Record is { Earned: true };
}

public sealed record HighlightTile(string Icon, string Label, string Value, string Detail, string? Art = null)
{
    public Microsoft.UI.Xaml.Visibility ArtVisibility => Art is null ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;
    public Microsoft.UI.Xaml.Visibility IconVisibility => Art is null ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
}

public sealed partial class TrendsViewModel : ObservableObject
{
    private static readonly Dictionary<string, MediaItem> Items = new(StringComparer.Ordinal);
    private readonly ListeningLog _log;
    private readonly TrackFactsStore _facts;
    private readonly PlexSession _session;
    private readonly Core.Settings.SettingsStore _settings;
    // Stickers that were new when this visit began keep their dot until the next visit, even if the album reloads.
    private readonly HashSet<string> _newThisVisit = new(StringComparer.Ordinal);
    private StickerBook _book = StickerBook.Empty;
    private bool _stickersShownThisVisit;
    private int _version;

    public TrendsViewModel(ListeningLog log, TrackFactsStore facts, PlexSession session, Core.Settings.SettingsStore settings)
    {
        _log = log;
        _facts = facts;
        _settings = settings;
        _session = session;
        SelectedPeriod = Periods[0];
    }

    public IReadOnlyList<ChipTab> Periods { get; } =
    [
        new("week", "This Week", "Calendar"),
        new("month", "This Month", "Calendar"),
        new("year", "This Year", "Calendar"),
        new("all", "All Time", "History"),
        new("stickers", "Stickers", "Sticker"),
        new("album", "Sticker Album", "BookOpen"),
    ];

    [ObservableProperty] public partial ChipTab SelectedPeriod { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool HasData { get; set; }
    [ObservableProperty] public partial string Summary { get; set; } = string.Empty;
    [ObservableProperty] public partial string RecapEyebrow { get; set; } = string.Empty;
    [ObservableProperty] public partial string RecapTime { get; set; } = string.Empty;
    [ObservableProperty] public partial string ChangeText { get; set; } = string.Empty;
    [ObservableProperty] public partial string ChangeIcon { get; set; } = "ArrowUp";
    [ObservableProperty] public partial bool HasChange { get; set; }
    [ObservableProperty] public partial bool IsStickerList { get; set; }
    [ObservableProperty] public partial bool IsStickerAlbum { get; set; }
    [ObservableProperty] public partial bool IsOverview { get; set; } = true;
    [ObservableProperty] public partial string StickersTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string TopArtistsNote { get; set; } = string.Empty;
    [ObservableProperty] public partial string TopAlbumsNote { get; set; } = string.Empty;
    [ObservableProperty] public partial string TopSongsNote { get; set; } = string.Empty;
    [ObservableProperty] public partial IReadOnlyList<ChartBar>? HourBars { get; set; }
    [ObservableProperty] public partial IReadOnlyList<ChartBar>? DayBars { get; set; }
    [ObservableProperty] public partial IReadOnlyList<ChartBar>? TimelineBars { get; set; }
    [ObservableProperty] public partial int TimelineLabelEvery { get; set; } = 1;
    [ObservableProperty] public partial string TimelineTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string HourNote { get; set; } = string.Empty;
    [ObservableProperty] public partial string DayNote { get; set; } = string.Empty;
    [ObservableProperty] public partial IReadOnlyDictionary<DateOnly, double>? CalendarDays { get; set; }
    [ObservableProperty] public partial string CalendarNote { get; set; } = string.Empty;
    [ObservableProperty] public partial string DiscoveredText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasDiscovered { get; set; }
    [ObservableProperty] public partial string Footnote { get; set; } = string.Empty;
    [ObservableProperty] public partial string? LeadArt { get; set; }
    [ObservableProperty] public partial string LeadName { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasLead { get; set; }
    [ObservableProperty] public partial string FreshNote { get; set; } = string.Empty;

    public uint CalendarColour { get; } = Shade("Turquoise");

    public ObservableCollection<RecapStat> Recap { get; } = [];
    public ObservableCollection<StickerGroup> StickerGroups { get; } = [];
    public ObservableCollection<HoloTile> AlbumHolos { get; } = [];
    public ObservableCollection<HoloTile> ArtistHolos { get; } = [];
    [ObservableProperty] public partial bool HasAlbumHolos { get; set; }
    [ObservableProperty] public partial bool HasArtistHolos { get; set; }

    // Raised after the stickers list fills; true the first time in a visit, when the stickers should pop in.
    public event EventHandler<bool>? StickersFilled;

    // Raised with what goes in the Sticker Album, and whether the stickers should pop in (the first time in a visit).
    public event EventHandler<(IReadOnlyList<Controls.AlbumSticker> Stickers, bool Pop)>? StickerAlbumReady;
    private bool _albumShownThisVisit;
    public ObservableCollection<HighlightTile> Highlights { get; } = [];
    public ObservableCollection<MediaItem> TopArtists { get; } = [];
    public ObservableCollection<MediaItem> TopAlbums { get; } = [];
    public ObservableCollection<MediaItem> TopSongs { get; } = [];
    public ObservableCollection<MediaItem> FreshFinds { get; } = [];

    private static uint Shade(string family) => MelodayPalette.Families.First(f => f.Name == family).Original;

    private static uint HourColour(int hour) => hour switch
    {
        < 5 => Shade("Violet"),
        < 8 => Shade("Coral"),
        < 12 => Shade("Amber"),
        < 17 => Shade("Azure"),
        < 20 => Shade("Persimmon"),
        _ => Shade("Magenta"),
    };

    private TrendPeriod Period => SelectedPeriod?.Key switch
    {
        "month" => TrendPeriod.Month,
        "year" => TrendPeriod.Year,
        "all" or "stickers" or "album" => TrendPeriod.AllTime,
        _ => TrendPeriod.Week,
    };

    partial void OnSelectedPeriodChanged(ChipTab value) => _ = LoadAsync();

    public async Task LoadAsync()
    {
        var version = ++_version;
        var period = Period;
        var now = DateTimeOffset.Now;
        var (report, calendar, streak) = await Task.Run(() =>
        {
            var plays = _log.Plays();
            var today = DateOnly.FromDateTime(now.DateTime);
            var days = ListeningTrends.Daily(plays, today.AddDays(-7 * 53), today);
            return (ListeningTrends.Build(plays, period, now, _log.Skips(), _facts.Snapshot()), days, Streaks(days, today));
        });
        if (version != _version) return;
        IsStickerList = SelectedPeriod?.Key == "stickers";
        IsStickerAlbum = SelectedPeriod?.Key == "album";
        IsOverview = !IsStickerList && !IsStickerAlbum;
        if (!IsOverview)
        {
            ShowStickers(report);
            await ResolveHolosAsync(report, now, version);
            if (version == _version && IsStickerAlbum) FillStickerAlbum();
            return;
        }
        Apply(report, calendar, streak, now);
        await ResolveAsync(report, version);
    }

    private void Apply(TrendReport r, IReadOnlyDictionary<DateOnly, double> calendar, (int Current, int Best) streak, DateTimeOffset now)
    {
        var name = PeriodName(r.Period);
        IsEmpty = r.IsEmpty;
        HasData = !r.IsEmpty;
        Summary = r.IsEmpty ? $"Nothing played {name.ToLowerInvariant()} yet" : $"{SelectedPeriod.Label} · {Time(r.Seconds)} · {Count(r.Plays, "song")}";
        RecapEyebrow = r.Period == TrendPeriod.AllTime ? $"Since {r.From:MMMM yyyy}" : $"{SelectedPeriod.Label} so far";
        RecapTime = Time(r.Seconds);
        HasChange = r.Change is not null;
        if (r.Change is { } change)
        {
            ChangeIcon = change >= 0 ? "ArrowUp" : "ArrowDown";
            var against = r.Period switch { TrendPeriod.Week => "this time last week", TrendPeriod.Month => "this time last month", _ => "this time last year" };
            ChangeText = Math.Abs(change) < 0.005 ? $"Level with {against}" : $"{Math.Abs(change):P0} {(change >= 0 ? "more" : "less")} than {against}";
        }

        Recap.Clear();
        Recap.Add(new($"{r.Plays:N0}", r.Plays == 1 ? "Song played" : "Songs played"));
        Recap.Add(new($"{r.Artists:N0}", r.Artists == 1 ? "Artist" : "Artists"));
        Recap.Add(new($"{r.Albums:N0}", r.Albums == 1 ? "Album" : "Albums"));
        if (r.Period != TrendPeriod.AllTime) Recap.Add(new($"{r.NewArtists:N0}", r.NewArtists == 1 ? "New artist" : "New artists"));
        Recap.Add(new($"{r.ActiveDays:N0}", r.ActiveDays == 1 ? "Day listened" : "Days listened"));

        TopArtistsNote = r.TopArtists.FirstOrDefault() is { } a ? $"{a.Name} leads with {Count(a.Plays, "play")} and {Time(a.Seconds)}" : "";
        TopAlbumsNote = r.TopAlbums.FirstOrDefault() is { } al ? $"Your number one was played {Count(al.Plays, "time")}" : "";
        TopSongsNote = r.TopSongs.FirstOrDefault() is { } s ? $"Your number one was played {Count(s.Plays, "time")}" : "";

        string Hour(int h) => new DateTime(2000, 1, 1, h, 0, 0).ToString("h tt").ToLowerInvariant();
        HourBars = r.Hours.Select((s, h) => new ChartBar(h % 6 == 0 ? Hour(h) : "", $"{Hour(h)}: {Time(s)}", s, HourColour(h))).ToList();
        DayBars = r.Weekdays.Select((s, d) =>
        {
            var day = (DayOfWeek)((d + 1) % 7);
            return new ChartBar(day.ToString()[..3], $"{day}s: {Time(s)}", s, d >= 5 ? Shade("Hot Pink") : Shade("Sky Blue"));
        }).ToList();
        HourNote = r.PeakHour is { } peak ? $"You listen most around {Hour(peak)}" : "";
        DayNote = r.PeakDay is { } peakDay ? $"{peakDay}s are your biggest day" : "";

        TimelineTitle = r.Period switch
        {
            TrendPeriod.Week => "Day by Day",
            TrendPeriod.Month => "Day by Day",
            TrendPeriod.Year => "Month by Month",
            _ => "Year by Year",
        };
        TimelineBars = r.Timeline.Select(b => new ChartBar(b.Label, $"{b.Detail}: {Time(b.Seconds)}", b.Seconds, Shade("Turquoise"))).ToList();
        TimelineLabelEvery = r.Timeline.Count switch { > 20 => 7, > 12 => (int)Math.Ceiling(r.Timeline.Count / 8.0), _ => 1 };

        Highlights.Clear();
        if (r.LongestSession is { } session)
            Highlights.Add(new("Timer", "Longest session", ListeningTrends.Describe(session.Length), session.Start.ToString("dddd, MMMM d")));
        if (r.BiggestDay is { } big)
            Highlights.Add(new("Flame", "Biggest day", Time(big.Seconds), big.Day.ToString("dddd, MMMM d")));
        if (r.TopSongs.FirstOrDefault() is { } top)
            Highlights.Add(new("Repeat", "On repeat", Count(top.Plays, "play"), Items.TryGetValue(top.Key, out var song) ? song.Title : top.Name));
        var sources = r.Sources.Where(s => s.Value > 0).OrderByDescending(s => s.Value).FirstOrDefault();
        if (r.Plays > 0 && sources.Value > 0)
        {
            var share = (double)sources.Value / r.Plays;
            Highlights.Add(new(SourceIcon(sources.Key), "Mostly from", SourceName(sources.Key), $"{share:P0} of your songs"));
        }

        CalendarDays = calendar;
        CalendarNote = streak.Current > 0
            ? $"{streak.Current:N0}-day streak going · longest this past year {streak.Best:N0} days"
            : streak.Best > 0 ? $"Longest streak this past year: {streak.Best:N0} days. Play something today to start a new one." : "";

        HasDiscovered = r.Period != TrendPeriod.AllTime && r.Discovered.Count > 0;
        FreshNote = r.NewArtists == 1 ? "1 artist you'd never played before" : $"{r.NewArtists:N0} artists you'd never played before";
        DiscoveredText = r.NewArtists switch
        {
            0 => "",
            _ when r.NewArtists > r.Discovered.Count => $"{string.Join(", ", r.Discovered)} and {r.NewArtists - r.Discovered.Count:N0} more",
            _ => string.Join(", ", r.Discovered),
        };

        Footnote = r.HasEstimates
            ? "Kept on this PC. Songs from your Plex history before Meloday Music kept count are timed at a typical song's length."
            : "Kept on this PC from what you play.";
    }

    public void BeginVisit()
    {
        _newThisVisit.Clear();
        _stickersShownThisVisit = false;
        _albumShownThisVisit = false;
    }

    private void FillStickerAlbum()
    {
        var stickers = new List<Controls.AlbumSticker>();
        var earned = _book.Records.Where(r => r.Earned).ToList();
        foreach (var r in earned)
            stickers.Add(new Controls.AlbumSticker(r.Info.Id, $"{r.Info.Name}\n{r.Unlock!.Description}\nEarned {r.Unlock.When}", StickerTile.ImageFor(r.Info.Id, true), null, Controls.StickerShape.Sticker));
        foreach (var b in AlbumHolos)
            stickers.Add(new Controls.AlbumSticker(b.Key, $"{b.Title}\nAlbum of the Month, {b.Period} · {b.Detail}", null, b.Art, Controls.StickerShape.AlbumHolo));
        foreach (var b in ArtistHolos)
            stickers.Add(new Controls.AlbumSticker(b.Key, $"{b.Title}\nArtist of the Year, {b.Period} · {b.Detail}", null, b.Art, Controls.StickerShape.ArtistHolo));
        Summary = $"Sticker Album · {earned.Count} of {Badges.All.Count} stickers" + (stickers.Count > earned.Count ? $" · {stickers.Count - earned.Count} holographic" : "");
        StickerAlbumReady?.Invoke(this, (stickers, !_albumShownThisVisit));
        _albumShownThisVisit = true;
    }

    public IReadOnlyDictionary<string, (double X, double Y)> AlbumSpots =>
        _settings.Current.StickerAlbumSpots.Where(s => s.Value is { Length: 2 })
            .ToDictionary(s => s.Key, s => (s.Value[0], s.Value[1]), StringComparer.Ordinal);

    public void SaveAlbumSpots(IReadOnlyDictionary<string, (double X, double Y)> spots)
    {
        _settings.Current.StickerAlbumSpots = spots.ToDictionary(s => s.Key, s => new[] { Math.Round(s.Value.X, 4), Math.Round(s.Value.Y, 4) });
        _settings.Save();
    }

    public HoloTile? HoloFor(string key) => AlbumHolos.Concat(ArtistHolos).FirstOrDefault(b => b.Key == key);

    private static readonly IReadOnlyDictionary<BadgeGroup, string> GroupTitles = new Dictionary<BadgeGroup, string>
    {
        [BadgeGroup.When] = "When You Listen",
        [BadgeGroup.Who] = "Who You Listen To",
        [BadgeGroup.What] = "What You Play",
        [BadgeGroup.Era] = "Eras and Sounds",
        [BadgeGroup.How] = "How You Play",
    };

    private static StickerTile TileFor(StickerRecord r, bool isNew)
    {
        if (r.Unlock is { } unlock)
            return new StickerTile(r.Info.Id, r.Info.Name, StickerTile.ImageFor(r.Info.Id, true), unlock.Description, $"Earned {unlock.When}", true, isNew);
        return new StickerTile(r.Info.Id, r.Info.Name, StickerTile.ImageFor(r.Info.Id, false), r.Info.HowToEarn, string.Empty, false, false,
            r.Progress?.Fraction ?? 0, r.Progress?.Text ?? string.Empty, r.Progress?.Fraction is not null);
    }

    private void ShowStickers(TrendReport report)
    {
        _book = report.Stickers;
        var records = _book.Records;
        var seen = _settings.Current.SeenStickers.ToHashSet(StringComparer.Ordinal);
        var fresh = records.Where(r => r.Earned && !seen.Contains(r.Info.Id)).Select(r => r.Info.Id).ToList();
        _newThisVisit.UnionWith(fresh);
        if (fresh.Count > 0)
        {
            _settings.Current.SeenStickers = [.. seen.Concat(fresh).Order(StringComparer.Ordinal)];
            _settings.Save();
        }

        StickerGroups.Clear();
        foreach (var group in records.GroupBy(r => r.Info.Group))
        {
            var stickers = group.OrderByDescending(r => r.Earned).ThenByDescending(r => r.Progress?.Fraction ?? 0).Select(r => TileFor(r, _newThisVisit.Contains(r.Info.Id))).ToList();
            StickerGroups.Add(new StickerGroup(GroupTitles[group.Key], $"{stickers.Count(p => p.Earned)} of {stickers.Count}", stickers));
        }

        var earned = _book.Earned;
        StickersTitle = $"{earned} of {Badges.All.Count} Stickers";
        Summary = earned == 0 ? "Stickers · Play some music to earn your first sticker"
            : $"Stickers · {earned} of {Badges.All.Count} collected" + (_newThisVisit.Count > 0 ? $" · {_newThisVisit.Count} new" : "");
        StickersFilled?.Invoke(this, !_stickersShownThisVisit);
        _stickersShownThisVisit = true;
    }

    private async Task ResolveHolosAsync(TrendReport report, DateTimeOffset now, int version)
    {
        if (report.BadgeContext is not { } context) return;
        var holos = await Task.Run(() => Badges.Holos(context, now));
        await FetchAsync(holos.Select(b => b.Kind == HoloKind.AlbumOfTheMonth ? b.Key : b.ExampleTrack));
        if (version != _version) return;
        AlbumHolos.Clear();
        ArtistHolos.Clear();
        foreach (var b in holos)
        {
            if (b.Kind == HoloKind.AlbumOfTheMonth && Items.GetValueOrDefault(b.Key) is Album album)
                AlbumHolos.Add(new HoloTile($"album:{b.Period:yyyy-MM}", album.Title, b.Period.ToString("MMMM yyyy"), Count(b.Plays, "play"), album.Thumb, album));
            else if (b.Kind == HoloKind.ArtistOfTheYear && Items.GetValueOrDefault(b.ExampleTrack) is Track { ArtistRatingKey: { Length: > 0 } artistKey } track)
                ArtistHolos.Add(new HoloTile($"artist:{b.Period.Year}", b.Name, b.Period.Year.ToString(), Count(b.Plays, "play"), track.ArtistThumb,
                    new Artist { RatingKey = artistKey, Title = b.Name, Thumb = track.ArtistThumb }));
        }
        HasAlbumHolos = AlbumHolos.Count > 0;
        HasArtistHolos = ArtistHolos.Count > 0;
    }

    public async Task<StickerDetails> DetailsAsync(string id)
    {
        var info = Badges.Info(id);
        var record = _book.Records.FirstOrDefault(r => r.Info.Id == id);
        if (record?.Unlock is not { } unlock)
            return new StickerDetails(info, record, string.Empty, [], [], []);
        var evidence = unlock.Evidence;
        await FetchAsync(evidence.Tracks.Concat(evidence.Albums).Concat(evidence.Artists.Select(a => a.ExampleTrack)));
        var tracks = evidence.Tracks.Select(k => Items.GetValueOrDefault(k)).OfType<Track>().ToList();
        var albums = evidence.Albums.Select(k => Items.GetValueOrDefault(k)).OfType<Album>().ToList();
        var artists = evidence.Artists
            .Select(a => Items.GetValueOrDefault(a.ExampleTrack) is Track { ArtistRatingKey: { Length: > 0 } key } t
                ? (new Artist { RatingKey = key, Title = a.Name, Thumb = t.ArtistThumb }, a.Note) : ((Artist, string)?)null)
            .OfType<(Artist, string)>().ToList();
        return new StickerDetails(info, record, evidence.Heading, tracks, albums, artists);
    }

    private async Task FetchAsync(IEnumerable<string> keys)
    {
        if (_session.Client is not { } client) return;
        var missing = keys.Where(k => !string.IsNullOrEmpty(k) && !Items.ContainsKey(k)).Distinct().ToList();
        if (missing.Count == 0) return;
        try
        {
            foreach (var item in await client.GetItemsAsync(missing)) Items[item.RatingKey] = item;
        }
        catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException)
        {
        }
    }

    private async Task ResolveAsync(TrendReport r, int version)
    {
        if (_session.Client is not { } client)
        {
            TopArtists.Clear();
            TopAlbums.Clear();
            TopSongs.Clear();
            return;
        }
        var keys = r.TopAlbums.Select(a => a.Key)
            .Concat(r.TopSongs.Select(s => s.Key))
            .Concat(r.TopArtists.Select(a => a.Example).OfType<string>())
            .Concat(r.FreshFinds.Select(a => a.Example).OfType<string>())
            .Where(k => !Items.ContainsKey(k)).Distinct().ToList();
        if (keys.Count > 0)
        {
            try
            {
                foreach (var item in await client.GetItemsAsync(keys)) Items[item.RatingKey] = item;
            }
            catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException)
            {
            }
        }
        if (version != _version) return;

        Fill(TopAlbums, r.TopAlbums.Select(a => Items.GetValueOrDefault(a.Key)).OfType<Album>());
        Fill(TopSongs, r.TopSongs.Select(s => Items.GetValueOrDefault(s.Key)).OfType<Track>());
        static IEnumerable<Artist> Artists(IEnumerable<TopEntry> entries) => entries.Select(a => a.Example is { } k && Items.GetValueOrDefault(k) is Track { ArtistRatingKey: { Length: > 0 } artistKey } t
            ? new Artist { RatingKey = artistKey, Title = a.Name, Thumb = t.ArtistThumb }
            : null).OfType<Artist>().DistinctBy(a => a.RatingKey);
        Fill(TopArtists, Artists(r.TopArtists));
        Fill(FreshFinds, Artists(r.FreshFinds));
        var lead = TopArtists.OfType<Artist>().FirstOrDefault();
        HasLead = lead is not null;
        LeadArt = lead?.Thumb;
        LeadName = lead?.Title ?? string.Empty;
        if (r.TopSongs.FirstOrDefault() is { } top && Items.TryGetValue(top.Key, out var song))
        {
            var index = Highlights.ToList().FindIndex(h => h.Label == "On repeat");
            if (index >= 0) Highlights[index] = Highlights[index] with { Detail = $"{song.Title} · {((Track)song).DisplayArtist}", Art = song.Thumb };
        }
    }

    private static void Fill(ObservableCollection<MediaItem> target, IEnumerable<MediaItem> items)
    {
        target.Clear();
        foreach (var item in items) target.Add(item);
    }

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

    private static string PeriodName(TrendPeriod p) => p switch
    {
        TrendPeriod.Week => "This week",
        TrendPeriod.Month => "This month",
        TrendPeriod.Year => "This year",
        _ => "Ever",
    };

    private static string Time(double seconds) => ListeningTrends.Describe(TimeSpan.FromSeconds(seconds));
    private static string Count(int n, string one) => $"{n:N0} {(n == 1 ? one : one + "s")}";

    private static string SourceName(ListenSource s) => s switch
    {
        ListenSource.Meloday => "Meloday",
        ListenSource.Mix => "Your mixes",
        ListenSource.Radio => "Radio",
        _ => "Your library",
    };

    private static string SourceIcon(ListenSource s) => s switch
    {
        ListenSource.Meloday => "Sparkles",
        ListenSource.Mix => "Sparkles",
        ListenSource.Radio => "Radio",
        _ => "Library",
    };
}
