using MelodayMusic.Controls;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Trends;
using MelodayMusic.Services;
using MelodayMusic.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MelodayMusic.Views;

/// <summary>The listening report under Trends' periods and on a Monthly Replay month: one layout, so one reads like the other.</summary>
public sealed partial class TrendReportView : UserControl
{
    private const double ThreeAcross = 900;
    private static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(2);
    private readonly ListeningService _listening = App.Services.GetRequiredService<ListeningService>();
    private readonly TrackFactsService _facts = App.Services.GetRequiredService<TrackFactsService>();
    private readonly LibraryActions _actions = App.Services.GetRequiredService<LibraryActions>();
    private bool _refreshQueued;
    private bool _sharing;

    public TrendReportView()
    {
        ViewModel = new TrendsViewModel(_listening.Log, _facts.Store, App.Services.GetRequiredService<Core.Services.PlexSession>(),
            App.Services.GetRequiredService<ArtworkService>(), App.Services.GetRequiredService<ILogger<TrendsViewModel>>());
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _listening.Log.Changed -= OnChanged;
            _facts.Store.Changed -= OnChanged;
            _listening.Log.Changed += OnChanged;
            _facts.Store.Changed += OnChanged;
            _ = _facts.FillAsync();
        };
        Unloaded += (_, _) =>
        {
            _listening.Log.Changed -= OnChanged;
            _facts.Store.Changed -= OnChanged;
        };
    }

    public TrendsViewModel ViewModel { get; }

    public void Show(TrendPeriod period) => ViewModel.Show(period);

    public void Show(int year, int month) => ViewModel.Show(year, month);

    public async Task ShareAsync()
    {
        if (_sharing) return;
        _sharing = true;
        try
        {
            if (await ViewModel.ShareAsync() is { } share) await ShareDialog.ShowAsync(share.Stats, share.Photo, XamlRoot);
        }
        catch (Exception ex)
        {
            App.Services.GetRequiredService<ILogger<TrendsViewModel>>().LogWarning(ex, "Opening the share cards failed");
            App.Services.GetRequiredService<NotificationService>().ShowError("Couldn't make your cards", "Try again in a moment.", autoHide: true);
        }
        finally { _sharing = false; }
    }

    public void ScrollToTop() => Scroller.ChangeView(null, 0, null, disableAnimation: true);

    private void OnChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(async () =>
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        await Task.Delay(RefreshAfter);
        _refreshQueued = false;
        await ViewModel.LoadAsync();
    });

    private async void OnEntryInvoked(object? sender, TopChartEntry entry)
    {
        if (entry.Item is not Track song)
        {
            _actions.Open(entry.Item);
            return;
        }
        var rest = (ViewModel.TopSongs ?? []).Select(e => e.Item).OfType<Track>().SkipWhile(t => t.RatingKey != song.RatingKey).ToList();
        await _actions.PlayAsync(song, rest);
    }

    private string TopsLabel(int limit) => limit > TrendsViewModel.ShortList ? "Show Less" : "Show Top 10";

    private void OnToggleTops(object sender, RoutedEventArgs e) =>
        ViewModel.TopLimit = ViewModel.TopLimit > TrendsViewModel.ShortList ? TrendsViewModel.ShortList : 2 * TrendsViewModel.ShortList;

    private void OnHeadlineSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var wide = e.NewSize.Width >= UiScale.Size(ThreeAcross);
        Grid.SetColumnSpan(TotalPanel, wide ? 1 : 3);
        Grid.SetRow(Timeline, wide ? 0 : 1);
        Grid.SetColumn(Timeline, wide ? 1 : 0);
        Grid.SetColumnSpan(Timeline, wide ? 2 : 3);
    }

    private void OnTopsSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var wide = e.NewSize.Width >= UiScale.Size(ThreeAcross);
        // The rows are empty side by side, and their spacing would still show under the charts.
        Tops.RowSpacing = wide ? 0 : (double)Application.Current.Resources["MelodaySpaceGroup"];
        for (var i = 0; i < Tops.Children.Count; i++)
        {
            var chart = (FrameworkElement)Tops.Children[i];
            Grid.SetColumn(chart, wide ? i : 0);
            Grid.SetColumnSpan(chart, wide ? 1 : 3);
            Grid.SetRow(chart, wide ? 0 : i);
        }
    }
}
