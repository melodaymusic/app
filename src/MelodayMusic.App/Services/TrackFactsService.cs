using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;
using MelodayMusic.Core.Services;
using MelodayMusic.Core.Trends;
using Microsoft.Extensions.Logging;

namespace MelodayMusic.Services;

// Reads the release years, genres and countries behind the songs in the listening log, for the genres and decades in Trends.
// Runs in the background a batch at a time and keeps what it learns, so each song is only asked about once.
public sealed class TrackFactsService
{
    private const int Batch = 500;
    private readonly TrackFactsStore _store;
    private readonly ListeningLog _log;
    private readonly PlexSession _session;
    private readonly ILogger<TrackFactsService> _logger;
    private int _running;

    public TrackFactsService(TrackFactsStore store, ListeningLog log, PlexSession session, ILogger<TrackFactsService> logger)
    {
        _store = store;
        _log = log;
        _session = session;
        _logger = logger;
    }

    public TrackFactsStore Store => _store;

    public async Task FillAsync()
    {
        if (!_session.IsReady || _session.Client is not { } client) return;
        if (Interlocked.Exchange(ref _running, 1) == 1) return;
        try
        {
            var missing = _store.Missing(_log.Plays().Concat(_log.Skips()).Select(p => p.Track));
            if (missing.Count == 0) return;
            var albums = new Dictionary<string, Album?>(StringComparer.Ordinal);
            var artists = new Dictionary<string, Artist?>(StringComparer.Ordinal);
            foreach (var chunk in missing.Chunk(Batch))
            {
                var tracks = (await Items(client, chunk).ConfigureAwait(false)).OfType<Track>().DistinctBy(t => t.RatingKey).ToDictionary(t => t.RatingKey, StringComparer.Ordinal);
                await Fetch(client, tracks.Values.Select(t => t.AlbumRatingKey), albums).ConfigureAwait(false);
                await Fetch(client, tracks.Values.Select(t => t.ArtistRatingKey), artists).ConfigureAwait(false);
                var facts = chunk.Select(key => new KeyValuePair<string, TrackFacts?>(key, tracks.TryGetValue(key, out var t)
                    ? TrackFacts.From(t, t.AlbumRatingKey is { } a ? albums.GetValueOrDefault(a) : null, t.ArtistRatingKey is { } r ? artists.GetValueOrDefault(r) : null)
                    : null));
                _store.Add(facts, notify: false);
            }
            _logger.LogInformation("Trends: read details for {Songs} songs", missing.Count);
            _store.Notify();
        }
        catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException)
        {
            _logger.LogInformation("Trends: song details unavailable ({Message})", ex.Message);
            _store.Notify();
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    // Plex answers a request for keys it no longer has with an error, so one bad group doesn't stop the rest;
    // its songs are kept as unknown and not asked about again.
    private static async Task<List<MediaItem>> Items(PlexServerClient client, IEnumerable<string> keys)
    {
        var items = new List<MediaItem>();
        foreach (var group in keys.Chunk(50))
        {
            try { items.AddRange(await client.GetItemsAsync(group).ConfigureAwait(false)); }
            catch (PlexException ex) when (ex is not PlexUnauthorizedException) { }
        }
        return items;
    }

    private static async Task Fetch<T>(PlexServerClient client, IEnumerable<string?> keys, Dictionary<string, T?> into) where T : MediaItem
    {
        var wanted = keys.OfType<string>().Where(k => k.Length > 0 && !into.ContainsKey(k)).Distinct().ToList();
        if (wanted.Count == 0) return;
        var found = (await Items(client, wanted).ConfigureAwait(false)).OfType<T>().DistinctBy(i => i.RatingKey).ToDictionary(i => i.RatingKey, StringComparer.Ordinal);
        foreach (var key in wanted) into[key] = found.GetValueOrDefault(key);
    }
}
