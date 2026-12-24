using System.Net;
using System.Text;
using System.Text.Json;
using MelodayMusic.Core.Caching;
using MelodayMusic.Core.Meloday;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Mutes;
using MelodayMusic.Core.Plex;
using MelodayMusic.Core.Services;
using MelodayMusic.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace MelodayMusic.Core.Tests;

public class DislikesTests
{
    [Fact]
    public async Task All_pages_of_dislikes_are_loaded_and_changing_scope_cannot_reuse_another_librarys_exclusions()
    {
        var session = new PlexSession(null!, null!, null!, null!, null!, null!, NullLogger<PlexSession>.Instance);
        var server = new Server();
        var client = new PlexServerClient(new PlexHttp(new HttpClient(server), new PlexClientIdentity("test", "1", "test", "test"), NullLogger<PlexHttp>.Instance),
            new PlexServer { MachineIdentifier = "a" }, new ServerConnection { Uri = new Uri("https://plex.test/") }, new ResponseCache());
        // Only the session boundary is faked; the Plex client, pagination and exclusion service are production code.
        typeof(PlexSession).GetProperty(nameof(PlexSession.Client))!.SetValue(session, client);
        typeof(PlexSession).GetProperty(nameof(PlexSession.Section))!.SetValue(session, new MusicSection { Key = "one" });
        var service = new Dislikes(session, new MuteStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json")), new DupeStore(), NullLogger<Dislikes>.Instance);
        var first = await service.GetAsync();
        Assert.Equal(2001, first.Tracks.Count);
        Assert.Contains("one-2000", first.Tracks);
        Assert.False(first.Allows(new Track { RatingKey = "one-2000" }));
        typeof(PlexSession).GetProperty(nameof(PlexSession.Section))!.SetValue(session, new MusicSection { Key = "two" });
        var second = await service.GetAsync();
        Assert.NotSame(first, second);
        Assert.Contains("two-2000", second.Tracks);
        Assert.DoesNotContain("one-2000", second.Tracks);
    }

    private sealed class Server : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            var query = uri.Query.TrimStart('?').Split('&').Select(x => x.Split('=', 2)).ToDictionary(x => x[0], x => Uri.UnescapeDataString(x[1]));
            var start = int.Parse(query["X-Plex-Container-Start"]);
            var size = int.Parse(query["X-Plex-Container-Size"]);
            var type = query["type"] switch { "10" => "track", "9" => "album", _ => "artist" };
            var library = uri.AbsolutePath.Split('/')[3];
            var metadata = Enumerable.Range(0, 2001).Skip(start).Take(size)
                .Select(i => new { ratingKey = library + "-" + i, type, title = "Excluded", userRating = 1 });
            var json = JsonSerializer.Serialize(new { MediaContainer = new { offset = start, totalSize = 2001, Metadata = metadata } });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
