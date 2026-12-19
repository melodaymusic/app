using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;

namespace MelodayMusic.Core.Plex;

public static class PlexPlaylistSync
{
    /// <summary>True when the saved playlist is no longer on Plex, such as after it was deleted in another Plex app.</summary>
    public static async Task<bool> GoneAsync(PlexServerClient client, string? savedKey, CancellationToken ct = default)
    {
        if (savedKey is null) return true;
        // The response cache would keep answering with the deleted playlist, so ask Plex itself.
        using var _ = PlexServerClient.Uncached();
        try { return await client.GetPlaylistAsync(savedKey, ct).ConfigureAwait(false) is null; }
        catch (PlexApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound) { return true; }
    }

    private static async Task<List<Track>> AllItemsAsync(PlexServerClient client, string key, CancellationToken ct)
    {
        var items = new List<Track>();
        for (var start = 0; ;)
        {
            var page = await client.GetPlaylistItemsAsync(key, start, 200, ct).ConfigureAwait(false);
            items.AddRange(page.Items);
            if (page.Items.Count == 0 && page.TotalSize is { } expected && items.Count < expected)
                throw new IOException("Plex returned an incomplete playlist.");
            if (page.Items.Count == 0 || page.TotalSize is { } total && items.Count >= total) break;
            if (page.Offset != start) throw new IOException("Plex returned an unexpected playlist page.");
            start += page.Items.Count;
        }
        return items;
    }

    public static async Task<string?> SyncAsync(PlexServerClient client, string? savedKey, string title, string description,
        IReadOnlyList<Track> tracks, string? coverPath, CancellationToken ct = default, Action<string>? created = null)
    {
        using var uncached = PlexServerClient.Uncached();
        // Generated/kept playlists contain songs once; callers also dedupe alternate releases.
        var keys = tracks.Select(t => t.RatingKey).Distinct(StringComparer.Ordinal).ToList();
        // These callers refresh generated lists; an unavailable generation must not erase a good Plex copy.
        if (keys.Count == 0) return savedKey;
        Playlist? playlist = null;
        if (savedKey is not null)
        {
            try { playlist = await client.GetPlaylistAsync(savedKey, ct).ConfigureAwait(false); }
            catch (PlexApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound) { }
        }
        if (playlist is null)
        {
            if (keys.Count == 0) return null;
            playlist = await client.CreatePlaylistAsync(title, keys, ct).ConfigureAwait(false)
                ?? throw new IOException("Plex did not create the playlist.");
            // Persist the identity before metadata/cover work, which can fail independently.
            created?.Invoke(playlist.RatingKey);
        }
        else
        {
            var existing = await AllItemsAsync(client, playlist.RatingKey, ct).ConfigureAwait(false);
            if (!existing.Select(t => t.RatingKey).SequenceEqual(keys))
            {
                var have = existing.Select(t => t.RatingKey).ToHashSet();
                var missing = keys.Where(k => !have.Contains(k)).ToList();
                if (missing.Count > 0) await client.AddToPlaylistAsync(playlist.RatingKey, missing, ct).ConfigureAwait(false);
                var wanted = keys.ToHashSet();
                var kept = new HashSet<string>();
                foreach (var item in existing)
                    if ((!wanted.Contains(item.RatingKey) || !kept.Add(item.RatingKey)) && item.PlaylistItemId is { } id)
                        await client.RemovePlaylistItemAsync(playlist.RatingKey, id, ct).ConfigureAwait(false);
                var updated = await AllItemsAsync(client, playlist.RatingKey, ct).ConfigureAwait(false);
                var ids = updated.Where(t => t.PlaylistItemId is not null).GroupBy(t => t.RatingKey).ToDictionary(g => g.Key, g => g.First().PlaylistItemId!);
                string? after = null;
                foreach (var key in keys)
                {
                    if (!ids.TryGetValue(key, out var id)) throw new IOException("Plex did not return all playlist items.");
                    await client.MovePlaylistItemAsync(playlist.RatingKey, id, after, ct).ConfigureAwait(false);
                    after = id;
                }
            }
        }
        await client.EditPlaylistAsync(playlist.RatingKey, title, description, ct).ConfigureAwait(false);
        if (coverPath is not null && File.Exists(coverPath))
            await client.SetPlaylistCoverAsync(playlist.RatingKey, await File.ReadAllBytesAsync(coverPath, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
        return playlist.RatingKey;
    }
}
