using MelodayMusic.Core.Models;
using MelodayMusic.Helpers;
using MelodayMusic.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Navigation;

namespace MelodayMusic.Views;

public sealed partial class StationListPage : Page
{
    private IncrementalCollection<Station>? _stations;
    public StationListPage()
    {
        InitializeComponent();
        State.RetryRequested += async (_, _) => await RetryAsync();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not StationDirectory directory) return;
        Header.Title = directory.Title;
        _stations?.Cancel();
        var service = App.Services.GetRequiredService<StationService>();
        var stations = new IncrementalCollection<Station>((start, size, ct) => service.GetDirectoryPageAsync(directory, start, size, ct), 60);
        _stations = stations;
        State.IsLoading = true;
        State.IsEmpty = false;
        State.ErrorMessage = null;
        LoadError.Visibility = Visibility.Collapsed;
        stations.LoadFailed += (_, _) =>
        {
            if (!ReferenceEquals(_stations, stations)) return;
            if (stations.Count == 0) State.ErrorMessage = "Couldn't load these stations. Check your connection and try again.";
            else LoadError.Visibility = Visibility.Visible;
        };
        stations.PageLoaded += (_, _) =>
        {
            if (!ReferenceEquals(_stations, stations)) return;
            var total = stations.TotalCount ?? stations.Count;
            Header.Subtitle = total == 1 ? "1 station" : $"{total} stations";
            State.IsEmpty = stations.Count == 0;
            State.ErrorMessage = null;
            LoadError.Visibility = Visibility.Collapsed;
        };
        Grid.ItemsSource = stations;
        await stations.LoadFirstPageAsync();
        if (!ReferenceEquals(_stations, stations)) return;
        State.IsLoading = false;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _stations?.Cancel();
        _stations = null;
        Grid.ItemsSource = null;
        base.OnNavigatedFrom(e);
    }

    private async Task RetryAsync()
    {
        if (_stations is not { } stations || stations.IsLoading) return;
        State.ErrorMessage = null;
        State.IsLoading = stations.Count == 0;
        LoadError.Visibility = Visibility.Collapsed;
        await stations.RetryAsync();
        if (ReferenceEquals(_stations, stations)) State.IsLoading = false;
    }

    private async void OnRetryClick(object sender, RoutedEventArgs e) => await RetryAsync();

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Station station) App.Services.GetRequiredService<LibraryActions>().Open(station);
    }
}
