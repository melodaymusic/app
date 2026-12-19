using System.Text.Json;
using System.Text.Json.Serialization;
using MelodayMusic.Core;
using MelodayMusic.Core.Meloday;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Pins;
using MelodayMusic.Core.Plex;
using MelodayMusic.Core.Services;
using Microsoft.Extensions.Logging;

namespace MelodayMusic.Services;

/// <summary>
/// Keeps the lists Meloday makes that have no Plex switch of their own (artist, tag and built mixes, radio stations and
/// artist Essentials) on the Plex server as ordinary playlists, so other Plex apps can play them. A kept list is
/// refreshed once a day with a new run of songs. Turning it off stops the updates and leaves the Plex playlist where it is,
/// as the Meloday and Made by Meloday switches do.
/// </summary>
public sealed class KeptOnPlexService : IDisposable
{
    private const int Songs = 100;
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromDays(1);
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    private sealed class Entry
    {
        public string Scope { get; set; } = string.Empty;
        public PinKind Kind { get; set; }
        public string RatingKey { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Thumb { get; set; }
        public string? Data { get; set; }
        public string? PlexKey { get; set; }
        public DateTimeOffset SyncedAt { get; set; }
        public bool HasCover { get; set; }
    }

    private readonly PlexSession _session;
    private readonly LibraryActions _actions;
    private readonly MixService _mixes;
    private readonly StaticCovers _covers;
    private readonly EssentialsService _essentials;
    private readonly NotificationService _notifications;
    private readonly ILogger<KeptOnPlexService> _log;
    private readonly string _path = Path.Combine(AppPaths.Root, "made", "kept-on-plex.json");
    private readonly SemaphoreSlim _syncing = new(1, 1);
    private readonly Timer _timer;
    private readonly List<Entry> _entries;

    public KeptOnPlexService(PlexSession session, LibraryActions actions, MixService mixes, StaticCovers covers, EssentialsService essentials, NotificationService notifications, ILogger<KeptOnPlexService> log)
    {
        _session = session;
        _actions = actions;
        _mixes = mixes;
        _covers = covers;
        _essentials = essentials;
        _notifications = notifications;
        _log = log;
        _entries = Load();
        _timer = new Timer(_ => _ = RefreshDueAsync(), null, TimeSpan.FromMinutes(2), TimeSpan.FromHours(1));
    }

    public event EventHandler? Changed;

    private string Scope => $"{_session.Server?.MachineIdentifier}|{_session.Section?.Key}";

    /// <summary>True for the made lists that can only be kept on Plex from here.</summary>
    public static bool CanKeep(MediaItem item)
    {
        item = LibraryActions.Real(item);
        return item switch
        {
            Station { IsBuilder: true } or Station { StationKind: StationKind.Meloday or StationKind.Flagship } => false,
            ArtistMix or TagMix or BuiltMix or Station => ItemRefs.KindOf(item) is not null,
            Playlist p => EssentialsService.IsEssentials(p),
            _ => false,
        };
    }

    public bool IsKept(MediaItem item)
    {
        item = LibraryActions.Real(item);
        var scope = Scope;
        lock (_entries) return _entries.Any(e => e.Scope == scope && e.RatingKey == item.RatingKey);
    }

    /// <summary>The Plex playlists this keeps, so playlist lists can leave them out rather than show each list twice.</summary>
    public IReadOnlySet<string> ManagedPlexKeys
    {
        get
        {
            var scope = Scope;
            lock (_entries) return _entries.Where(e => e.Scope == scope && e.PlexKey is not null).Select(e => e.PlexKey!).ToHashSet();
        }
    }

    public async Task SetKeptAsync(MediaItem item, bool on)
    {
        item = LibraryActions.Real(item);
        if (!CanKeep(item) || ItemRefs.KindOf(item) is not { } kind || _session.Server is null) return;
        var scope = Scope;
        Entry? entry;
        lock (_entries)
        {
            entry = _entries.FirstOrDefault(e => e.Scope == scope && e.RatingKey == item.RatingKey);
            if (!on)
            {
                if (entry is null) return;
                _entries.Remove(entry);
            }
            else if (entry is null)
            {
                entry = new Entry { Scope = scope, Kind = kind, RatingKey = item.RatingKey, Title = ItemRefs.TitleOf(item), Thumb = item.Thumb, Data = ItemRefs.DataOf(item) };
                _entries.Add(entry);
            }
        }
        Save();
        Changed?.Invoke(this, EventArgs.Empty);
        if (!on)
        {
            _notifications.ShowInfo("No longer kept on Plex", $"The {entry!.Title} playlist stays on Plex but won't be updated.");
            return;
        }
        var ok = await SyncAsync(entry!, item).ConfigureAwait(false);
        if (ok) _notifications.ShowInfo("Kept on Plex", $"{entry!.Title} is a Plex playlist now, with a fresh run of songs every day.");
        else _notifications.ShowError("Couldn't keep this on Plex", "Check your Plex connection. Meloday tries again within the hour.");
    }

    public Task SetKeptAsync(MediaItem item) => SetKeptAsync(item, !IsKept(item));

    /// <summary>Pushes every kept list for this library again now. Returns how many were pushed.</summary>
    public async Task<int> SyncAllAsync()
    {
        List<Entry> due;
        var scope = Scope;
        lock (_entries) due = _entries.Where(e => e.Scope == scope).ToList();
        var pushed = 0;
        foreach (var entry in due)
            if (await SyncAsync(entry, null).ConfigureAwait(false)) pushed++;
        return pushed;
    }

    private async Task RefreshDueAsync()
    {
        if (!_session.IsReady) return;
        var scope = Scope;
        var now = DateTimeOffset.UtcNow;
        List<Entry> kept;
        lock (_entries) kept = _entries.Where(e => e.Scope == scope).ToList();
        foreach (var entry in kept)
        {
            // A list deleted in another Plex app comes back at the next hourly check, until Keep on Plex is turned off.
            if (now - entry.SyncedAt >= RefreshEvery || !entry.HasCover || _session.Client is { } client && await GoneAsync(client, entry).ConfigureAwait(false))
                await SyncAsync(entry, null).ConfigureAwait(false);
        }
    }

    private async Task<bool> GoneAsync(PlexServerClient client, Entry entry)
    {
        try { return await PlexPlaylistSync.GoneAsync(client, entry.PlexKey).ConfigureAwait(false); }
        catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException)
        {
            _log.LogInformation("Kept on Plex: couldn't check {Title} on Plex: {Message}", entry.Title, ex.Message);
            return false;
        }
    }

    private async Task<bool> SyncAsync(Entry entry, MediaItem? item)
    {
        if (_session.Client is not { } client) return false;
        item ??= ItemRefs.ToItem(entry.Kind, entry.RatingKey, entry.Title, entry.Thumb, entry.Data);
        if (item is null) return false;
        await _syncing.WaitAsync().ConfigureAwait(false);
        try
        {
            // Mixes and stations are endless, so the Plex copy is a long run from them; a fixed list like Essentials goes over whole.
            IReadOnlyList<Track> tracks = item switch
            {
                BuiltMix built => await _mixes.SampleAsync(built, Songs).ConfigureAwait(false),
                ArtistMix or TagMix or Station => await _mixes.FirstTracksAsync(item, batches: 5).ConfigureAwait(false) ?? [],
                _ => await _actions.ResolveTracksAsync(item).ConfigureAwait(false),
            };
            tracks = MelodayText.Dedupe(tracks).Take(Songs).ToList();
            if (tracks.Count == 0)
            {
                _log.LogInformation("Kept on Plex: {Title} had no songs to push", entry.Title);
                return false;
            }
            var description = item is Playlist
                ? $"{entry.Title}, kept on Plex by Meloday Music."
                : $"A run from the {entry.Title} mix, kept on Plex by Meloday Music and refreshed every day.";
            // Every kept list goes to Plex with the cover Meloday draws for it, so it looks the same in other Plex apps.
            var cover = await CoverAsync(item).ConfigureAwait(false);
            if (cover is null) _log.LogInformation("Kept on Plex: {Title} has no cover to send", entry.Title);
            var key = await PlexPlaylistSync.SyncAsync(client, entry.PlexKey, entry.Title, description, tracks, cover, created: key =>
            {
                lock (_entries) entry.PlexKey = key;
                Save();
            }).ConfigureAwait(false);
            lock (_entries)
            {
                entry.PlexKey = key ?? entry.PlexKey;
                if (item is Playlist && cover is not null) entry.Thumb = cover;
                entry.SyncedAt = DateTimeOffset.UtcNow;
                // A list that went over without its cover is pushed again at the next hourly check rather than a day later.
                if (key is not null) entry.HasCover = cover is not null;
            }
            Save();
            _log.LogInformation("Kept on Plex: {Title} pushed with {Count} songs{Cover}", entry.Title, tracks.Count, cover is null ? "" : " and its cover");
            return key is not null;
        }
        catch (Exception ex) when (ex is PlexException or IOException or HttpRequestException or TaskCanceledException)
        {
            _log.LogWarning(ex, "Kept on Plex: {Title} couldn't be updated", entry.Title);
            return false;
        }
        finally
        {
            _syncing.Release();
        }
    }

    private async Task<string?> CoverAsync(MediaItem item)
    {
        try
        {
            var cover = item is Playlist essentials
                ? await _essentials.CoverAsync(essentials).ConfigureAwait(false)
                : await _covers.GetAsync(item).ConfigureAwait(false);
            if (cover is null && item.Thumb is { } thumb && Path.IsPathRooted(thumb)) cover = thumb;
            return cover is not null && File.Exists(cover) ? cover : null;
        }
        catch (Exception ex) when (ex is PlexException or IOException or HttpRequestException or TaskCanceledException)
        {
            _log.LogInformation("Kept on Plex: the cover couldn't be drawn: {Message}", ex.Message);
            return null;
        }
    }

    private List<Entry> Load()
    {
        try
        {
            return File.Exists(_path) ? JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(_path), Options) ?? [] : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Kept on Plex: the list couldn't be read");
            return [];
        }
    }

    private void Save()
    {
        string json;
        lock (_entries) json = JsonSerializer.Serialize(_entries, Options);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Kept on Plex: the list couldn't be saved");
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        _syncing.Dispose();
    }
}
