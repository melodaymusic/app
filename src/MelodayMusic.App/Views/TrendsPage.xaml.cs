using MelodayMusic.Services;
using MelodayMusic.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MelodayMusic.Views;

public sealed partial class TrendsPage : Page
{
    private const double SideBySide = 720;
    private static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(2);
    private readonly ListeningService _listening = App.Services.GetRequiredService<ListeningService>();
    private readonly TrackFactsService _facts = App.Services.GetRequiredService<TrackFactsService>();
    private bool _refreshQueued;
    // Stickers pop in one after another the first time the list fills in a visit.
    private static readonly TimeSpan PopStep = TimeSpan.FromMilliseconds(28);
    private static readonly TimeSpan PopLongest = TimeSpan.FromMilliseconds(900);
    private bool _pop;
    private int _popped;
    private bool _opening;

    public TrendsPage()
    {
        ViewModel = new TrendsViewModel(_listening.Log, _facts.Store, App.Services.GetRequiredService<Core.Services.PlexSession>(),
            App.Services.GetRequiredService<Core.Settings.SettingsStore>());
        InitializeComponent();
        Page.Radius = UiScale.BoardRadius;
        ViewModel.StickerAlbumReady += (_, album) => Album.Show(album.Stickers, ViewModel.AlbumSpots, album.Pop);
        Album.SpotsChanged += (_, spots) => ViewModel.SaveAlbumSpots(spots);
        Album.StickerInvoked += OnAlbumSticker;
        ViewModel.StickersFilled += (_, pop) =>
        {
            _pop = pop;
            _popped = 0;
        };
    }

    private void OnStickerPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (!_pop)
        {
            args.Element.Opacity = 1;
            args.Element.RenderTransform = null;
            return;
        }
        var delay = PopStep * _popped++;
        Controls.StickerPop.Play(args.Element, delay < PopLongest ? delay : PopLongest);
    }

    private async void OnStickerClick(object sender, RoutedEventArgs e)
    {
        if (_opening || (sender as FrameworkElement)?.DataContext is not StickerTile tile) return;
        _opening = true;
        try
        {
            var details = await ViewModel.DetailsAsync(tile.Id);
            await StickerDetailDialog.ShowAsync(details);
        }
        finally
        {
            _opening = false;
        }
    }

    private async void OnAlbumSticker(object? sender, string key)
    {
        if (ViewModel.HoloFor(key) is { } holo)
        {
            App.Services.GetRequiredService<LibraryActions>().Open(holo.Target);
            return;
        }
        if (_opening) return;
        _opening = true;
        try
        {
            await StickerDetailDialog.ShowAsync(await ViewModel.DetailsAsync(key));
        }
        finally
        {
            _opening = false;
        }
    }

    private void OnTidy(object sender, RoutedEventArgs e) => Album.Tidy();

    private void OnHoloClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is HoloTile tile) App.Services.GetRequiredService<LibraryActions>().Open(tile.Target);
    }

    public TrendsViewModel ViewModel { get; }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _listening.Log.Changed += OnChanged;
        _facts.Store.Changed += OnChanged;
        ViewModel.BeginVisit();
        _ = ViewModel.LoadAsync();
        _ = _facts.FillAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _listening.Log.Changed -= OnChanged;
        _facts.Store.Changed -= OnChanged;
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            if (_refreshQueued) return;
            _refreshQueued = true;
            await Task.Delay(RefreshAfter);
            _refreshQueued = false;
            await ViewModel.LoadAsync();
        });
    }

    private void OnWhenSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var wide = e.NewSize.Width >= SideBySide;
        Grid.SetColumn(DayPanel, wide ? 1 : 0);
        Grid.SetRow(DayPanel, wide ? 0 : 1);
        Grid.SetColumnSpan(HourPanel, wide ? 1 : 2);
        Grid.SetColumnSpan(DayPanel, wide ? 1 : 2);
    }
}
