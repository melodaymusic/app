using System.Diagnostics;
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using MelodayMusic.Core;
using MelodayMusic.Core.Settings;
using MelodayMusic.Core.Updates;
using Microsoft.Extensions.Logging;

namespace MelodayMusic.Services;

public enum UpdateStage { UpToDate, Checking, Available, Downloading, Ready }

/// <summary>
/// Keeps Meloday up to date from its own GitHub releases. It only says when there's a new version: downloading and installing
/// wait for the listener. The installer runs only if it matches the checksum GitHub publishes for it.
/// </summary>
public sealed partial class UpdateService : ObservableObject
{
    private static readonly TimeSpan FirstCheck = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(12);
    private static readonly TimeSpan Stalled = TimeSpan.FromSeconds(60);
    private static string Folder => Path.Combine(AppPaths.Shared, "updates");

    private readonly SettingsStore _settings;
    private readonly HttpClient _http;
    private readonly ILogger _log;

    public UpdateService(SettingsStore settings, HttpClient http, ILogger<UpdateService> log)
    {
        _settings = settings;
        _http = http;
        _log = log;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(HasUpdate), nameof(CanCheck), nameof(IsDownloading))]
    public partial UpdateStage Stage { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial int Percent { get; private set; }

    public AppRelease? Release { get; private set; }
    public bool HasUpdate => Stage is UpdateStage.Available or UpdateStage.Downloading or UpdateStage.Ready;
    public bool IsDownloading => Stage == UpdateStage.Downloading;
    public bool CanCheck => Stage == UpdateStage.UpToDate;

    public string? Problem { get; private set; }

    public string StatusText => Problem ?? Stage switch
    {
        UpdateStage.Checking => "Checking…",
        UpdateStage.Available => $"Version {Release!.Version} is out ({Helpers.Format.Bytes(Release.Size)}).",
        UpdateStage.Downloading => $"Downloading version {Release!.Version}: {Percent}%",
        UpdateStage.Ready => $"Version {Release!.Version} is ready to install.",
        _ when App.Version.EndsWith("-local", StringComparison.Ordinal) => Release is null
            ? $"Local build {App.Version}." : $"Local build {App.Version}. Latest published release: {Release.Version}.",
        _ => Release is null ? "Get new versions without leaving Meloday." : "You're up to date.",
    };

    /// <summary>Looks for a new version now and then for as long as the app is open, while the setting is on.</summary>
    public async void Start()
    {
        await Task.Delay(FirstCheck);
        while (true)
        {
            if (_settings.Current.CheckForUpdates && Stage is UpdateStage.UpToDate or UpdateStage.Available) await CheckAsync(quiet: true);
            await Task.Delay(CheckEvery);
        }
    }

    public Task CheckAsync() => CheckAsync(quiet: false);

    private async Task CheckAsync(bool quiet)
    {
        if (Stage is UpdateStage.Checking or UpdateStage.Downloading or UpdateStage.Ready) return;
        var before = Stage;
        Say(null);
        if (!quiet) Stage = UpdateStage.Checking;
        try
        {
            var latest = await LatestAsync();
            if (latest is null) throw new InvalidDataException("The latest release has no installer to trust");
            Release = latest;
            var newer = latest.IsNewerThan(App.Version);
            var downloaded = newer && await Task.Run(() => TidyAsync(latest));
            if (!newer) await Task.Run(() => TidyAsync(null));
            Stage = !newer ? UpdateStage.UpToDate : downloaded ? UpdateStage.Ready : UpdateStage.Available;
            OnPropertyChanged(nameof(StatusText));
            _log.LogInformation("Updates: latest is {Latest}, this is {Version}", latest.Version, App.Version);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException)
        {
            _log.LogInformation("Updates: couldn't check: {Message}", ex.Message);
            Stage = before;
            if (!quiet) Say("Couldn't check for updates. Try again in a little while.");
        }
    }

    private async Task<AppRelease?> LatestAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var request = Request(new Uri(AppRelease.LatestUrl));
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await _http.SendAsync(request, timeout.Token);
        response.EnsureSuccessStatusCode();
        return AppRelease.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
    }

    // GitHub turns away requests without a User-Agent, so it gets the app's name and nothing else.
    private static HttpRequestMessage Request(Uri address)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.UserAgent.ParseAdd("MelodayMusic");
        return request;
    }

    public async Task DownloadAsync()
    {
        if (Stage != UpdateStage.Available || Release is not { } release) return;
        Say(null);
        Percent = 0;
        Stage = UpdateStage.Downloading;
        var partial = PathOf(release) + ".part";
        try
        {
            var progress = new Progress<int>(percent => Percent = percent);
            await Task.Run(async () =>
            {
                Directory.CreateDirectory(Folder);
                await FetchAsync(release, partial, progress);
                await using (var file = File.OpenRead(partial))
                    if (!await IsGenuineAsync(file, release)) throw new InvalidDataException("The download doesn't match its checksum");
                File.Move(partial, PathOf(release), overwrite: true);
            });
            _log.LogInformation("Updates: {Version} downloaded and checked", release.Version);
            Stage = UpdateStage.Ready;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException)
        {
            _log.LogWarning("Updates: the download failed: {Message}", ex.Message);
            Remove(partial);
            Stage = UpdateStage.Available;
            Say("The download didn't finish. Check your connection and disk space, then try again.");
        }
    }

    private async Task FetchAsync(AppRelease release, string path, IProgress<int> progress)
    {
        using var stall = new CancellationTokenSource(Stalled);
        using var request = Request(release.Installer);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token);
        response.EnsureSuccessStatusCode();
        await using var from = await response.Content.ReadAsStreamAsync(stall.Token);
        await using var to = File.Create(path);
        var buffer = new byte[128 * 1024];
        long done = 0;
        var shown = 0;
        int read;
        while ((read = await from.ReadAsync(buffer, stall.Token)) > 0)
        {
            stall.CancelAfter(Stalled);
            await to.WriteAsync(buffer.AsMemory(0, read), stall.Token);
            done += read;
            if (done > release.Size) throw new InvalidDataException("The download is bigger than the release says");
            var percent = (int)(done * 100 / release.Size);
            if (percent > shown) progress.Report(shown = percent);
        }
    }

    /// <summary>Starts the installer and quits. The installer waits for Meloday to finish closing, then opens the new version.</summary>
    public async Task InstallAsync()
    {
        if (Stage != UpdateStage.Ready || Release is not { } release) return;
        try
        {
            // Nothing can replace the file while this is open, so the file that was checked is the one that runs.
            await using var file = new FileStream(PathOf(release), FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!await Task.Run(() => IsGenuineAsync(file, release))) throw new InvalidDataException("The installer doesn't match its checksum");
            using var installer = Process.Start(new ProcessStartInfo(PathOf(release), "/SILENT /NORESTART /UPDATE") { UseShellExecute = false });
            _log.LogInformation("Updates: installing {Version}", release.Version);
            App.MainWindow?.Quit();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _log.LogWarning("Updates: the installer didn't start: {Message}", ex.Message);
            Remove(PathOf(release));
            Stage = UpdateStage.Available;
            Say("Couldn't start the installer. Download it again.");
        }
    }

    private void Say(string? problem)
    {
        Problem = problem;
        OnPropertyChanged(nameof(StatusText));
    }

    private static string PathOf(AppRelease release) => Path.Combine(Folder, release.FileName);

    private static async Task<bool> IsGenuineAsync(Stream file, AppRelease release) =>
        file.Length == release.Size && Convert.ToHexString(await SHA256.HashDataAsync(file)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase);

    /// <summary>Deletes installers that aren't needed any more. True when the wanted one is already here and intact.</summary>
    private static async Task<bool> TidyAsync(AppRelease? wanted)
    {
        if (!Directory.Exists(Folder)) return false;
        foreach (var file in Directory.EnumerateFiles(Folder))
            if (Path.GetFileName(file) != wanted?.FileName) Remove(file);
        if (wanted is null || !File.Exists(PathOf(wanted))) return false;
        await using (var file = File.OpenRead(PathOf(wanted)))
            if (await IsGenuineAsync(file, wanted)) return true;
        Remove(PathOf(wanted));
        return false;
    }

    private static void Remove(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
