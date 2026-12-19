using System.Net;
using System.Text;
using System.Text.Json;
using MelodayMusic.Core.Caching;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;
using Microsoft.Extensions.Logging.Abstractions;

namespace MelodayMusic.Core.Tests;

public sealed class PlexPlaylistSyncTests
{
    private static Track Song(string key) => new() { RatingKey = key, Title = key };
    private static PlexServerClient Client(PlaylistServer server) => new(
        new PlexHttp(new HttpClient(server), new PlexClientIdentity("test", "1", "test", "test"), NullLogger<PlexHttp>.Instance),
        new PlexServer { MachineIdentifier = "server" }, new ServerConnection { Uri = new Uri("https://plex.test/") }, new ResponseCache());

    [Fact]
    public async Task Edits_and_reorders_every_page_of_a_large_playlist()
    {
        var server = new PlaylistServer(Enumerable.Range(1, 425).Select(i => i.ToString()));
        var desired = Enumerable.Range(75, 425).Reverse().Select(i => Song(i.ToString())).ToList();
        Assert.Equal("list", await PlexPlaylistSync.SyncAsync(Client(server), "list", "Title", "Description", desired, null));
        Assert.Equal(desired.Select(t => t.RatingKey), server.Items.Select(t => t.Key));
        Assert.Contains(400, server.Starts);
        Assert.Equal(74, server.Added);
        Assert.Equal(74, server.Removed);
        Assert.Equal(0, server.Created);
        Assert.True(server.MinimumCount > 0);
    }

    [Fact]
    public async Task Generated_playlists_keep_each_song_once_and_retries_resume_partial_edits()
    {
        var server = new PlaylistServer(["a", "a", "b", "old"]);
        var desired = new[] { Song("c"), Song("b"), Song("a"), Song("a") };
        server.FailMove = true;
        await Assert.ThrowsAnyAsync<PlexException>(() => PlexPlaylistSync.SyncAsync(Client(server), "list", "Title", "Description", desired, null));
        server.FailMove = false;
        await PlexPlaylistSync.SyncAsync(Client(server), "list", "Title", "Description", desired, null);
        Assert.Equal(new[] { "c", "b", "a" }, server.Items.Select(t => t.Key));
        Assert.Equal(1, server.Added);
        Assert.True(server.MinimumCount > 0);
    }

    [Fact]
    public async Task Replacement_identity_is_saved_before_metadata_failure_so_retry_does_not_create_a_copy()
    {
        var server = new PlaylistServer([]) { Exists = false, FailEdit = true };
        string? saved = "deleted";
        await Assert.ThrowsAnyAsync<PlexException>(() => PlexPlaylistSync.SyncAsync(Client(server), saved, "Title", "Description", [Song("a")], null,
            created: key => saved = key));
        Assert.Equal("list", saved);
        server.FailEdit = false;
        await PlexPlaylistSync.SyncAsync(Client(server), saved, "Title", "Description", [Song("a")], null);
        Assert.Equal(1, server.Created);
        Assert.Single(server.Items);
    }

    [Fact]
    public async Task Missing_playlist_is_reported_but_transport_failures_are_not_treated_as_deletion()
    {
        var server = new PlaylistServer([]) { Exists = false };
        Assert.True(await PlexPlaylistSync.GoneAsync(Client(server), "deleted"));
        server.FailRead = true;
        await Assert.ThrowsAnyAsync<PlexException>(() => PlexPlaylistSync.GoneAsync(Client(server), "deleted"));
        Assert.Equal(0, server.Created);
    }

    private sealed class PlaylistServer : HttpMessageHandler
    {
        public List<(string Key, string Id)> Items;
        private int _next;
        public bool Exists = true, FailMove, FailEdit, FailRead;
        public int Created, Added, Removed, MinimumCount = int.MaxValue;
        public List<int> Starts = [];
        public PlaylistServer(IEnumerable<string> keys) => Items = keys.Select(k => (k, (++_next).ToString())).ToList();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = request.RequestUri.Query.TrimStart('?').Split('&').Where(x => x.Contains('='))
                .Select(x => x.Split('=', 2)).ToDictionary(x => x[0], x => Uri.UnescapeDataString(x[1]));
            object Playlist() => new { MediaContainer = new { Metadata = new[] { new { ratingKey = "list", type = "playlist", title = "Title" } } } };
            HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
            HttpResponseMessage response;
            if (FailRead && request.Method == HttpMethod.Get) response = new(HttpStatusCode.ServiceUnavailable);
            else if (path == "/playlists" && request.Method == HttpMethod.Post)
            {
                Created++; Exists = true;
                foreach (var key in query["uri"].Split('/').Last().Split(',')) Items.Add((key, (++_next).ToString()));
                response = Json(Playlist());
            }
            else if (path == "/playlists/list" || path == "/playlists/deleted")
            {
                response = !Exists || path.EndsWith("deleted") ? new(HttpStatusCode.NotFound)
                    : FailEdit && request.Method == HttpMethod.Put ? new(HttpStatusCode.ServiceUnavailable) : Json(Playlist());
            }
            else if (path == "/playlists/list/items" && request.Method == HttpMethod.Get)
            {
                var start = int.Parse(query["X-Plex-Container-Start"]); Starts.Add(start);
                var page = Items.Skip(start).Take(int.Parse(query["X-Plex-Container-Size"]))
                    .Select(t => new { ratingKey = t.Key, playlistItemID = t.Id, type = "track", title = t.Key }).ToList();
                response = Json(new { MediaContainer = new { offset = start, size = page.Count, totalSize = Items.Count, Metadata = page } });
            }
            else if (path == "/playlists/list/items" && request.Method == HttpMethod.Put)
            {
                foreach (var key in query["uri"].Split('/').Last().Split(',')) { Items.Add((key, (++_next).ToString())); Added++; }
                response = new(HttpStatusCode.OK);
            }
            else if (path.EndsWith("/move"))
            {
                if (FailMove) response = new(HttpStatusCode.ServiceUnavailable);
                else
                {
                    var item = Items.Single(t => t.Id == path.Split('/')[4]); Items.Remove(item);
                    var after = query.GetValueOrDefault("after");
                    Items.Insert(after is null ? 0 : Items.FindIndex(t => t.Id == after) + 1, item);
                    response = new(HttpStatusCode.OK);
                }
            }
            else if (request.Method == HttpMethod.Delete)
            {
                Removed += Items.RemoveAll(t => t.Id == path.Split('/').Last());
                MinimumCount = Math.Min(MinimumCount, Items.Count);
                response = new(HttpStatusCode.OK);
            }
            else throw new InvalidOperationException(request.Method + " " + path);
            return Task.FromResult(response);
        }
    }
}
