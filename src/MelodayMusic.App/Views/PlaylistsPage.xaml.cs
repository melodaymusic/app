using MelodayMusic.Core.Models;
using MelodayMusic.Helpers;
using MelodayMusic.Services;
using MelodayMusic.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;

namespace MelodayMusic.Views;

public sealed partial class PlaylistsPage : Page
{
    public PlaylistsPage()
    {
        ViewModel = App.Services.GetRequiredService<PlaylistsViewModel>();
        InitializeComponent();
        LibraryLayout.Attach(Layout, Grid, ItemList);
    }

    private async void OnNewPlaylist(object sender, RoutedEventArgs e)
    {
        var tracks = App.Services.GetRequiredService<PlayerService>().Queue.Items.Select(i => i.Track).ToList();
        if (tracks.Count > 0)
        {
            await PlaylistDialogs.FromQueueAsync(tracks);
            return;
        }
        var dialog = Dialogs.Create("New Playlist", XamlRoot);
        dialog.Content = Dialogs.Text("Add music to your queue, or choose Add to playlist from a song, album or artist.");
        dialog.CloseButtonText = "Close";
        Dialogs.PreferClose(dialog);
        await dialog.ShowAsync();
    }

    private void OnImport(object sender, RoutedEventArgs e) => _ = PlaylistShareDialogs.ImportAsync();

    private void OnFileOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Import playlist";
    }

    private async void OnFileDropped(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        if (items.OfType<Windows.Storage.StorageFile>().FirstOrDefault() is { Path.Length: > 0 } file) await PlaylistShareDialogs.ImportAsync(file.Path);
    }

    public PlaylistsViewModel ViewModel { get; }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.ApplySort(e.Parameter as string);
        await ViewModel.EnsureLoadedAsync(App.Services.GetRequiredService<ShellViewModel>().LibraryVersion);
    }

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is MediaItem item) App.Services.GetRequiredService<LibraryActions>().Open(item);
    }

    private async void OnRetry(object? sender, EventArgs e) => await ViewModel.ReloadAsync();
}
