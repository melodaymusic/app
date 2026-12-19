using CommunityToolkit.Mvvm.ComponentModel;
using MelodayMusic.Core;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Services;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;

namespace MelodayMusic.Services;

public sealed partial class DownloadService : ObservableObject
{
    private readonly DownloadManager _manager;
    public DownloadService(PlexSession session, HttpClient http, NotificationService notifications, ILoggerFactory logs)
    {
        var dispatcher = DispatcherQueue.GetForCurrentThread();
        _manager = new DownloadManager(Path.Combine(AppPaths.Shared, "downloads"), () => session.Client, http,
            PlayerService.IsTranscodeOnly, logs.CreateLogger<DownloadManager>());
        void Refresh() => dispatcher.TryEnqueue(() =>
        {
            OnPropertyChanged(nameof(Remaining));
            OnPropertyChanged(nameof(Count));
            OnPropertyChanged(nameof(TotalBytes));
            Changed?.Invoke(this, EventArgs.Empty);
        });
        _manager.Changed += (_, _) => Refresh();
        session.StateChanged += (_, _) => Refresh();
        _manager.Finished += (done, failed) => dispatcher.TryEnqueue(() =>
        {
            if (failed > 0) notifications.ShowError("Some songs didn't download", failed == 1 ? "1 song couldn't be downloaded." : $"{failed} songs couldn't be downloaded.");
            else if (done > 0 && Remaining == 0) notifications.ShowSuccess("Downloaded", done == 1 ? "1 song is ready to play offline." : $"{done} songs are ready to play offline.");
        });
    }
    public event EventHandler? Changed;
    public int Remaining => _manager.Remaining;
    public int Count => _manager.Count;
    public long TotalBytes => _manager.TotalBytes;
    public IReadOnlyList<Track> Tracks => _manager.Tracks;
    public bool IsDownloaded(Track track) => _manager.IsDownloaded(track);
    public Uri? LocalUri(Track track) => _manager.LocalUri(track);
    public void Download(IEnumerable<Track> tracks) => _manager.Download(tracks);
    public Task RemoveAsync(IEnumerable<Track> tracks) => _manager.RemoveTracksAsync(tracks);
    public Task RemoveAllAsync() => _manager.RemoveAllAsync();
}
