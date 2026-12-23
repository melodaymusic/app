using System.Net;
using System.Text;
using System.Text.Json;
using MelodayMusic.Core.Caching;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;
using MelodayMusic.Core.Radio;
using MelodayMusic.Core.Search;
using Microsoft.Extensions.Logging.Abstractions;

namespace MelodayMusic.Core.Tests;

public class StationDirectoryTests
{
    [Theory]
    [InlineData(StationKind.Genre)]
    [InlineData(StationKind.Style)]
    [InlineData(StationKind.Mood)]
    [InlineData(StationKind.Decade)]
    public void Local_directories_page_through_every_station_beyond_120(StationKind kind)
    {
        var tags = Enumerable.Range(0, 257).Select(i => new TagItem
        {
            RatingKey = i.ToString(), Title = "Tag " + i, FilterValue = i.ToString(), TagKind = TagKind.Genre, Count = 257 - i,
        });
        var stations = StationDirectoryItems.FromTags(kind, tags);
        var loaded = new List<Station>();
        for (var start = 0; start < 300; start += 60)
        {
            var page = StationDirectoryItems.Page(stations, start, 60);
            Assert.Equal(257, page.TotalSize);
            loaded.AddRange(page.Items);
            if (!page.HasMore) break;
        }
        Assert.Equal(257, loaded.Count);
        Assert.Equal(257, loaded.Select(s => s.RatingKey).Distinct().Count());
        Assert.Equal("256", loaded[^1].Tag);
        Assert.All(loaded, s => Assert.Equal(kind, s.StationKind));
    }

    [Fact]
    public void Duplicate_and_unplayable_tags_do_not_become_extra_stations()
    {
        TagItem T(string title, string filter) => new() { RatingKey = title, Title = title, FilterValue = filter, TagKind = TagKind.Mood };
        var stations = StationDirectoryItems.FromTags(StationKind.Mood, [T("Calm", "1"), T("Calm again", "1"), T("ArtistPopular", "2"), T("Empty", "")]);
        Assert.Equal("Calm Radio", Assert.Single(stations).Title);
    }

    [Fact]
    public async Task A_station_list_that_fails_does_not_hide_the_others()
    {
        IReadOnlyList<Station> moods = StationDirectoryItems.FromTags(StationKind.Mood,
            [new() { RatingKey = "1", Title = "Calm", FilterValue = "1", TagKind = TagKind.Mood }]);
        Task<IReadOnlyList<Station>>[] loads = [Task.FromException<IReadOnlyList<Station>>(new PlexUnreachableException("offline")),
            Task.FromResult(moods), Task.FromException<IReadOnlyList<Station>>(new PlexApiException("server error"))];
        var lists = await Task.WhenAll(loads.Select(StationDirectoryItems.OrEmptyAsync));
        Assert.Equal("Calm Radio", Assert.Single(SearchMatch.Rank(lists.SelectMany(s => s), "calm")).Title);
    }

    [Fact]
    public async Task An_expired_sign_in_is_still_reported()
    {
        var load = Task.FromException<IReadOnlyList<Station>>(new PlexUnauthorizedException("expired"));
        await Assert.ThrowsAsync<PlexUnauthorizedException>(() => StationDirectoryItems.OrEmptyAsync(load));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Plex_directories_reach_the_end_with_or_without_server_paging(bool ignoresPaging, bool reportsIgnoredOffset)
    {
        var handler = new DirectoryHandler(ignoresPaging, reportsIgnoredOffset);
        var http = new PlexHttp(new HttpClient(handler), new PlexClientIdentity("test", "1", "test", "test"), NullLogger<PlexHttp>.Instance);
        var client = new PlexServerClient(http, new PlexServer { MachineIdentifier = "station-test" },
            new ServerConnection { Uri = new Uri("https://plex.test/") }, new ResponseCache());
        var loaded = new List<Station>();
        for (var start = 0; ; start += 60)
        {
            var page = await client.GetStationDirectoryPageAsync("/stations/genres", start, 60);
            loaded.AddRange(page.Items);
            if (!page.HasMore) break;
            Assert.True(start < 300, "paging must finish");
        }
        Assert.Equal(257, loaded.Count);
        Assert.Equal(257, loaded.Select(s => s.RatingKey).Distinct().Count());
        Assert.Equal([0, 60, 120, 180, 240], handler.Starts);
    }

    private sealed class DirectoryHandler(bool ignoresPaging, bool reportsIgnoredOffset) : HttpMessageHandler
    {
        public List<int> Starts { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var query = request.RequestUri!.Query.TrimStart('?').Split('&').Select(s => s.Split('=')).ToDictionary(p => p[0], p => p[1]);
            var start = int.Parse(query["X-Plex-Container-Start"]);
            var size = int.Parse(query["X-Plex-Container-Size"]);
            Starts.Add(start);
            var keys = ignoresPaging ? Enumerable.Range(0, 257) : Enumerable.Range(start, Math.Min(size, 257 - start));
            var metadata = keys.Select(i => new { key = "/station/" + i, guid = "tv.plex://station/genre/" + i, title = "Genre " + i });
            var container = new Dictionary<string, object?> { ["Metadata"] = metadata, ["size"] = ignoresPaging ? 257 : Math.Min(size, 257 - start) };
            if (!ignoresPaging) { container["offset"] = start; container["totalSize"] = 257; }
            else if (reportsIgnoredOffset) { container["offset"] = 0; container["totalSize"] = 257; }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { MediaContainer = container }), Encoding.UTF8, "application/json"),
            });
        }
    }
}
