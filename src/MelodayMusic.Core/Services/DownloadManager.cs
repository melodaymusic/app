using System.Collections.Concurrent;
using System.Text.Json;

using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;
using Microsoft.Extensions.Logging;

namespace MelodayMusic.Core.Services;

public sealed class DownloadedTrack
{
    public required Track Track { get; init; }
    public required string FileName { get; init; }
    public long Bytes { get; init; }
    public string? ServerId { get; init; }
    public bool IdentityAmbiguous { get; set; }
    public DateTimeOffset DownloadedAt { get; init; }
}

public sealed class DownloadManager
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };
    private readonly string _folder;
    private string IndexPath => Path.Combine(_folder, "index.json");

    private readonly Func<PlexServerClient?> _client;
    private readonly Func<string, bool> _transcodeOnly;
    private readonly HttpClient _http;
    private readonly ILogger<DownloadManager> _log;
    private readonly ConcurrentDictionary<string, DownloadedTrack> _items = new();
    private readonly ConcurrentQueue<Request> _waiting = new();
    private readonly ConcurrentDictionary<string, byte> _pending = new();
    private readonly HashSet<string> _ambiguousFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private int _running;

    internal TimeSpan StallLimit { get; init; } = TimeSpan.FromSeconds(60);

    private sealed record Request(Track Track, PlexServerClient Client, string Key);

    public DownloadManager(string folder, Func<PlexServerClient?> client, HttpClient http,
        Func<string, bool> transcodeOnly, ILogger<DownloadManager> log)
    {
        _folder = folder;
        _client = client;
        _http = http;
        _transcodeOnly = transcodeOnly;
        _log = log;
        Load();
    }

    public event EventHandler? Changed;
    public event Action<int, int>? Finished;
    public int Remaining => _pending.Count;
    private IEnumerable<DownloadedTrack> Visible => _items.Values.Where(i =>
        !string.IsNullOrWhiteSpace(i.ServerId) && i.ServerId == _client()?.Server.MachineIdentifier
        && !_ambiguousFiles.Contains(i.FileName) && File.Exists(Path.Combine(_folder, i.FileName)));
    public int Count => Visible.Count();
    public long TotalBytes => Visible.Sum(i => i.Bytes);
    public IReadOnlyList<Track> Tracks => Visible.OrderByDescending(i => i.DownloadedAt).Select(i => i.Track).ToList();

    // Length prefixes avoid separator collisions; filenames never contain server-supplied paths.
    private static string Key(string server, string ratingKey) => $"{server.Length}:{server}{ratingKey}";
    private static string FileStem(string key) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)));
    private string? ActiveKey(string ratingKey) => _client()?.Server.MachineIdentifier is { Length: > 0 } server ? Key(server, ratingKey) : null;
    public bool IsDownloaded(string ratingKey) => ActiveKey(ratingKey) is { } key && _items.TryGetValue(key, out var item)
        && !_ambiguousFiles.Contains(item.FileName) && File.Exists(Path.Combine(_folder, item.FileName));
    private string? TrackKey(Track track) => track.ServerId is { Length: > 0 } server ? Key(server, track.RatingKey) : ActiveKey(track.RatingKey);
    public bool IsDownloaded(Track track) => LocalUri(track) is not null;

    public Uri? LocalUri(Track track)
    {
        if (TrackKey(track) is not { } key || !_items.TryGetValue(key, out var item)) return null;
        if (_ambiguousFiles.Contains(item.FileName)) return null;
        var path = Path.Combine(_folder, item.FileName);
        return File.Exists(path) ? new Uri(path) : null;
    }

    public void Download(IEnumerable<Track> tracks)
    {
        // Capture both credentials/connection and identity before queueing, never at dequeue time.
        if (_client() is not { } client || string.IsNullOrWhiteSpace(client.Server.MachineIdentifier)) return;
        var added = 0;
        foreach (var track in tracks)
        {
            if (track.ServerId is { Length: > 0 } source && source != client.Server.MachineIdentifier) continue;
            var key = Key(client.Server.MachineIdentifier, track.RatingKey);
            if ((_items.TryGetValue(key, out var existing) && !_ambiguousFiles.Contains(existing.FileName)
                && File.Exists(Path.Combine(_folder, existing.FileName))) || !_pending.TryAdd(key, 0)) continue;
            _waiting.Enqueue(new Request(track, client, key));
            added++;
        }
        if (added == 0) return;
        Changed?.Invoke(this, EventArgs.Empty);
        if (Interlocked.Exchange(ref _running, 1) == 0) _ = Task.Run(RunAsync);
    }

    private async Task RunAsync()
    {
        var done = 0;
        var failed = 0;
        try
        {
            while (_waiting.TryDequeue(out var request))
            {
                if (await DownloadOneAsync(request).ConfigureAwait(false)) done++;
                else failed++;
                _pending.TryRemove(request.Key, out _);
                await SaveAsync().ConfigureAwait(false);
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
            if (!_waiting.IsEmpty && Interlocked.Exchange(ref _running, 1) == 0) _ = Task.Run(RunAsync);
        }
        await SaveAsync().ConfigureAwait(false);
        Finished?.Invoke(done, failed);
    }

    private async Task<bool> DownloadOneAsync(Request request)
    {
        var track = request.Track;
        var client = request.Client;
        try
        {
            if (track.Media?.PartKey is null && await client.GetTrackAsync(track.RatingKey).ConfigureAwait(false) is { } full) track = full;
            var transcode = track.Media?.Codec is { } codec && _transcodeOnly(codec) || track.Media?.PartKey is null;
            var uri = transcode
                ? client.BuildTranscodeUri(track, 320, "download-" + Guid.NewGuid().ToString("N"))
                : client.BuildDirectPlayUri(track);
            if (uri is null) return false;
            var extension = transcode ? ".mp3" : Extension(track);
            var name = FileStem(request.Key) + extension;
            Directory.CreateDirectory(_folder);
            var path = Path.Combine(_folder, name);
            var temp = path + ".part";
            using (var reply = new CancellationTokenSource(StallLimit))
            using (var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, reply.Token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                await using var source = new StallTimeoutStream(await response.Content.ReadAsStreamAsync().ConfigureAwait(false), StallLimit);
                await using var target = File.Create(temp);
                await source.CopyToAsync(target).ConfigureAwait(false);
            }
            File.Move(temp, path, overwrite: true);
            _items[request.Key] = new DownloadedTrack
            {
                Track = track,
                FileName = name,
                Bytes = new FileInfo(path).Length,
                ServerId = client.Server.MachineIdentifier,
                DownloadedAt = DateTimeOffset.UtcNow,
            };
            track.ServerId = client.Server.MachineIdentifier;
            _log.LogInformation("Downloaded {Track}", track.Title);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException or PlexException)
        {
            _log.LogWarning("Couldn't download {Track}: {Message}", track.Title, ex.Message);
            return false;
        }
    }

    private static string Extension(Track track)
    {
        var fromPart = Path.GetExtension(track.Media?.PartKey?.Split('?')[0] ?? string.Empty);
        if (fromPart is { Length: > 1 and <= 6 } && fromPart[1..].All(char.IsAsciiLetterOrDigit)) return fromPart.ToLowerInvariant();
        var format = track.Media?.Container ?? track.Media?.Codec ?? "audio";
        return "." + (format.Length <= 5 && format.All(char.IsAsciiLetterOrDigit) ? format.ToLowerInvariant() : "audio");
    }

    public Task RemoveAsync(IEnumerable<string> ratingKeys) => RemoveKeysAsync(ratingKeys.Select(ActiveKey).OfType<string>().ToList());
    public Task RemoveTracksAsync(IEnumerable<Track> tracks) => RemoveKeysAsync(tracks.Select(TrackKey).OfType<string>().ToList());

    private async Task RemoveKeysAsync(IEnumerable<string> keys)
    {
        foreach (var key in keys)
        {
            if (!_items.TryRemove(key, out var item)) continue;
            try
            {
                if (!_items.Values.Any(i => string.Equals(i.FileName, item.FileName, StringComparison.OrdinalIgnoreCase)))
                    File.Delete(Path.Combine(_folder, item.FileName));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogDebug("Download of {Track} couldn't be removed yet: {Message}", item.Track.Title, ex.Message);
            }
        }
        await SaveAsync().ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public Task RemoveAllAsync() => RemoveKeysAsync(_items.Keys.ToList());

    private void Load()
    {
        try
        {
            if (!File.Exists(IndexPath)) return;
            var items = JsonSerializer.Deserialize<List<DownloadedTrack>>(File.ReadAllText(IndexPath), Options) ?? [];
            var valid = items.Where(i => i?.Track is not null && !string.IsNullOrWhiteSpace(i.Track.RatingKey)
                && !string.IsNullOrWhiteSpace(i.FileName) && Path.GetFileName(i.FileName) == i.FileName).ToList();
            if (valid.Count != items.Count) FileRecovery.Preserve(IndexPath);
            foreach (var group in valid.GroupBy(i => i.FileName, StringComparer.OrdinalIgnoreCase))
                if (group.Select(i => i.ServerId).Distinct(StringComparer.Ordinal).Count() > 1) _ambiguousFiles.Add(group.Key);
            foreach (var item in valid)
            {
                // Unknown legacy identity is quarantined in the index, never attributed to the current server.
                // Keep original filenames: migration requires no audio copy or redownload.
                if (item.IdentityAmbiguous || item.Track.ServerId is { Length: > 0 } source && source != item.ServerId) _ambiguousFiles.Add(item.FileName);
                else item.Track.ServerId = item.ServerId;
                var key = !string.IsNullOrWhiteSpace(item.ServerId) ? Key(item.ServerId, item.Track.RatingKey)
                    : "legacy:" + item.FileName;
                _items.TryAdd(key, item);
            }
            foreach (var item in valid)
                if (_ambiguousFiles.Contains(item.FileName)) item.IdentityAmbiguous = true;
            // Do not delete unindexed audio: an interrupted write or damaged index may be recoverable.
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            FileRecovery.Preserve(IndexPath);
            _log.LogWarning(ex, "Downloads list couldn't be read");
        }
    }

    private async Task SaveAsync()
    {
        await _saveGate.WaitAsync().ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_folder);
            var json = JsonSerializer.Serialize(_items.Values.ToList(), Options);
            var temp = IndexPath + ".tmp";
            await File.WriteAllTextAsync(temp, json).ConfigureAwait(false);
            File.Move(temp, IndexPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _log.LogWarning(ex, "Downloads list couldn't be saved");
        }
        finally
        {
            _saveGate.Release();
        }
    }
}
