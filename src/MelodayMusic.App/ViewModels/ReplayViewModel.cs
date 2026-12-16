using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Services;
using MelodayMusic.Core.Trends;
using MelodayMusic.Services;
using Microsoft.Extensions.Logging;

namespace MelodayMusic.ViewModels;

/// <summary>A month in Monthly Replay. The cover says which, so the total is only in its tooltip and accessible name.</summary>
public sealed partial class ReplayMonth(int year, int month) : ObservableObject
{
    public int Year { get; } = year;
    public int Month { get; } = month;
    public string Title => new DateTime(Year, Month, 1).ToString("MMMM yyyy", CultureInfo.CurrentCulture);
    public string AutomationName => $"{Title}, {Total}";

    [ObservableProperty] public partial string? Cover { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AutomationName))] public partial string Total { get; set; } = string.Empty;
}

public sealed partial class ReplayViewModel(ListeningLog log, PlexSession session, ArtworkService artwork, ILogger<ReplayViewModel> logger) : ObservableObject
{
    private object? _shown;
    private int _version;

    [ObservableProperty] public partial bool IsEmpty { get; set; }
    public ObservableCollection<ReplayMonth> Months { get; } = [];

    public async Task LoadAsync()
    {
        var version = ++_version;
        try
        {
            var plays = log.Plays();
            var stamp = (plays.Count, DateTime.Today, session.Client is null);
            if (stamp.Equals(_shown)) return;
            var months = await Task.Run(() => ListeningTrends.Months(plays));
            if (version != _version) return;

            // The months go up straight away, and each cover joins them as it's drawn.
            if (!Months.Select(m => (m.Year, m.Month)).SequenceEqual(months.Select(m => (m.Year, m.Month))))
            {
                Months.Clear();
                foreach (var m in months) Months.Add(new ReplayMonth(m.Year, m.Month));
            }
            for (var i = 0; i < months.Count; i++) Months[i].Total = $"{ListeningTrends.Describe(TimeSpan.FromSeconds(months[i].Seconds))} of music";
            IsEmpty = months.Count == 0;

            await TrendItems.FetchAsync(session.Client, months.SelectMany(m => m.TopArtists).Select(a => a.Example));
            if (version != _version) return;
            var covers = ListeningTrends.Covers(months, a => Photo(a) is not null);
            foreach (var shown in Months.ToList())
            {
                var artist = covers.GetValueOrDefault((shown.Year, shown.Month));
                var path = artist is null ? null : await artwork.GetLocalPathAsync(Photo(artist), 1000);
                var cover = await ReplayCover.RenderAsync(shown.Year, shown.Month, path is null ? null : new CoverPhoto(artist!.Key, path), logger);
                if (version != _version) return;
                shown.Cover = cover;
            }
            _shown = stamp;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Monthly Replay failed to load");
        }
    }

    private static string? Photo(TopEntry artist) => TrendItems.Get<Track>(artist.Example)?.ArtistThumb is { Length: > 0 } thumb ? thumb : null;
}
