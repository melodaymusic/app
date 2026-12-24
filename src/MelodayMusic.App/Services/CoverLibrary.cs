using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;
using MelodayMusic.Core.Services;
using Microsoft.Extensions.Logging;

namespace MelodayMusic.Services;

/// <summary>An artist or album whose Plex pictures a designed cover can use.</summary>
public sealed record CoverArtist(string Key, string Name, string? Photo, string? Backdrop);

/// <summary>
/// The pictures the cover designer offers for one playlist or collection: its artists, most songs first, and its albums in order,
/// plus any artist found by name. Plex is asked once per list and the answers are kept while the designer is open.
/// </summary>
public sealed class CoverLibrary(PlexServerClient client, PlexSession session, MediaItem item, ILogger log)
{
    private const int MostSongs = 300, MostBackdrops = 24;
    private Task<(List<CoverArtist> Artists, List<CoverArtist> Albums)>? _items;
    private readonly Dictionary<string, string?> _backdrops = new(StringComparer.Ordinal);

    public async Task<IReadOnlyList<CoverArtist>> ArtistsAsync() => (await Items().ConfigureAwait(true)).Artists;

    public async Task<IReadOnlyList<CoverArtist>> AlbumsAsync() => (await Items().ConfigureAwait(true)).Albums;

    private Task<(List<CoverArtist> Artists, List<CoverArtist> Albums)> Items() => _items ??= LoadAsync();

    private async Task<(List<CoverArtist>, List<CoverArtist>)> LoadAsync()
    {
        try
        {
            if (item is MusicCollection)
            {
                var children = await client.GetCollectionItemsAsync(item.RatingKey).ConfigureAwait(false);
                var albums = children.OfType<Album>().Where(a => a.Thumb is { Length: > 0 }).Select(a => new CoverArtist(a.RatingKey, a.Title, a.Thumb, null)).ToList();
                var artists = children.OfType<Artist>().Select(a => new CoverArtist(a.RatingKey, a.Title, a.Thumb, a.Art))
                    .Concat(children.OfType<Album>().Select(a => new CoverArtist(a.ArtistRatingKey ?? a.ArtistThumb ?? a.RatingKey, a.ArtistTitle ?? a.Title, a.ArtistThumb, null)))
                    .Where(a => a.Photo is { Length: > 0 } && !Various(a.Name))
                    .DistinctBy(a => a.Key)
                    .ToList();
                return (artists, albums);
            }
            var tracks = (await client.GetPlaylistItemsAsync(item.RatingKey, 0, MostSongs).ConfigureAwait(false)).Items;
            var byArtist = tracks
                .Where(t => t.ArtistThumb is { Length: > 0 } && !Various(t.ArtistTitle))
                .Select((t, i) => (Track: t, Index: i))
                .GroupBy(x => x.Track.ArtistRatingKey ?? x.Track.ArtistThumb!)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.First().Index)
                .Select(g => new CoverArtist(g.Key, g.First().Track.ArtistTitle ?? g.First().Track.DisplayArtist, g.First().Track.ArtistThumb, null))
                .ToList();
            var byAlbum = tracks
                .Where(t => t.AlbumThumb is { Length: > 0 })
                .DistinctBy(t => t.AlbumRatingKey ?? t.AlbumThumb)
                .Select(t => new CoverArtist(t.AlbumRatingKey ?? t.AlbumThumb!, t.AlbumTitle ?? t.Title, t.AlbumThumb, null))
                .ToList();
            return (byArtist, byAlbum);
        }
        catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException)
        {
            log.LogInformation("Cover designer: the pictures in {Title} couldn't be listed ({Message})", item.Title, ex.Message);
            _items = null;
            return ([], []);
        }
    }

    /// <summary>The same artists with their backdrops, which Plex only gives with each artist's own details.</summary>
    public async Task<IReadOnlyList<CoverArtist>> WithBackdropsAsync(IReadOnlyList<CoverArtist> artists)
    {
        using var gate = new SemaphoreSlim(6);
        var missing = artists.Take(MostBackdrops).Where(a => a.Backdrop is null && !_backdrops.ContainsKey(a.Key)).ToList();
        await Task.WhenAll(missing.Select(async a =>
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var art = (await client.GetArtistAsync(a.Key).ConfigureAwait(false))?.Art;
                lock (_backdrops) _backdrops[a.Key] = art is { Length: > 0 } ? art : null;
            }
            catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException)
            {
                lock (_backdrops) _backdrops[a.Key] = null;
            }
            finally { gate.Release(); }
        })).ConfigureAwait(true);
        lock (_backdrops)
            return artists.Select(a => a.Backdrop is not null ? a : a with { Backdrop = _backdrops.GetValueOrDefault(a.Key) }).ToList();
    }

    public async Task<IReadOnlyList<CoverArtist>> SearchArtistsAsync(string query)
    {
        if (session.Section?.Key is not { } section) return [];
        try
        {
            var found = await client.SearchAsync(query, section, 12).ConfigureAwait(true);
            return found.Artists.Where(a => a.Thumb is { Length: > 0 }).Select(a => new CoverArtist(a.RatingKey, a.Title, a.Thumb, a.Art)).ToList();
        }
        catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException)
        {
            log.LogInformation("Cover designer: artist search failed ({Message})", ex.Message);
            return [];
        }
    }

    private static bool Various(string? name) => string.Equals(name, "Various Artists", StringComparison.OrdinalIgnoreCase);
}
