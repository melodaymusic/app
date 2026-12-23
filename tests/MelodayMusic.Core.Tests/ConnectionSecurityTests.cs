using System.Net;
using MelodayMusic.Core.Caching;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;
using MelodayMusic.Core.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace MelodayMusic.Core.Tests;

public class ConnectionSecurityTests
{
    [Fact]
    public void New_users_start_with_secure_connections_and_remote_control_off()
    {
        var settings = new AppSettings();
        Assert.Equal(InsecureConnections.Never, settings.AllowInsecureConnections);
        Assert.False(settings.RemoteControl);
    }

    [Fact]
    public void Cached_http_cannot_override_https_or_the_explicit_policy()
    {
        var local = new ServerConnection { Uri = new("http://192.168.1.10:32400"), IsLocal = true };
        var remote = new ServerConnection { Uri = new("http://203.0.113.10:32400") };
        var secure = new ServerConnection { Uri = new("https://secure.plex.direct:32400") };
        Assert.Equal([secure], ConnectionSelector.Order([local, remote, secure], local.Uri));
        Assert.Equal([secure, local], ConnectionSelector.Order([local, remote, secure], local.Uri, InsecureConnections.OnSameNetwork));
        Assert.Equal([secure, local, remote], ConnectionSelector.Order([local, remote, secure], local.Uri, InsecureConnections.Always));
    }

    [Theory]
    [InlineData("ftp://192.168.1.10", false)]
    [InlineData("https://user:password@server.test", false)]
    [InlineData("https://server.test", true)]
    public void Unsupported_schemes_and_embedded_credentials_are_rejected(string uri, bool allowed) =>
        Assert.Equal(allowed, ConnectionSecurity.Allows(new ServerConnection { Uri = new(uri) }, InsecureConnections.Always));

    [Fact]
    public async Task Http_is_not_even_probed_when_https_works()
    {
        var recorder = new Recorder();
        using var transport = new HttpClient(recorder);
        var http = new PlexHttp(transport, new PlexClientIdentity("test", "1", "test", "10"), NullLogger.Instance);
        var secure = new ServerConnection { Uri = new("https://secure.test:32400") };
        var plain = new ServerConnection { Uri = new("http://192.168.1.10:32400"), IsLocal = true };
        var selected = await new ConnectionSelector(http, NullLogger<ConnectionSelector>.Instance)
            .SelectAsync(new PlexServer { MachineIdentifier = "machine", AccessToken = "secret", Connections = [plain, secure] },
                plain.Uri, insecure: InsecureConnections.Always);
        Assert.Same(secure, selected);
        Assert.Equal(["https"], recorder.Schemes);
    }

    [Fact]
    public async Task Http_is_only_probed_after_https_fails_when_explicitly_allowed()
    {
        var recorder = new Recorder { RejectHttps = true };
        using var transport = new HttpClient(recorder);
        var http = new PlexHttp(transport, new PlexClientIdentity("test", "1", "test", "10"), NullLogger.Instance);
        var plain = new ServerConnection { Uri = new("http://192.168.1.10:32400"), IsLocal = true };
        var server = new PlexServer { MachineIdentifier = "machine", AccessToken = "secret",
            Connections = [plain, new ServerConnection { Uri = new("https://secure.test:32400") }] };
        var selector = new ConnectionSelector(http, NullLogger<ConnectionSelector>.Instance);
        Assert.Null(await selector.SelectAsync(server, plain.Uri));
        Assert.Equal(["https"], recorder.Schemes);
        recorder.Schemes.Clear();
        Assert.Same(plain, await selector.SelectAsync(server, plain.Uri, insecure: InsecureConnections.OnSameNetwork));
        Assert.Equal(["https", "http"], recorder.Schemes);
    }

    [Theory]
    [InlineData("/library/photo", "secret")]
    [InlineData("https://plex.test:32400/library/photo", "secret")]
    [InlineData("https://PLEX.test:32400/library/photo", "secret")]
    [InlineData("https://plex.test/library/photo", null)]
    [InlineData("http://plex.test:32400/library/photo", null)]
    [InlineData("https://images.test/library/photo", null)]
    public async Task The_server_token_is_only_sent_to_the_connected_server(string address, string? token)
    {
        var recorder = new Recorder();
        using var transport = new HttpClient(recorder);
        var http = new PlexHttp(transport, new PlexClientIdentity("test", "1", "test", "10"), NullLogger.Instance);
        var client = new PlexServerClient(http, new PlexServer { MachineIdentifier = "machine", AccessToken = "secret" },
            new ServerConnection { Uri = new("https://plex.test:32400") }, new ResponseCache());
        await client.GetImageBytesAsync(address);
        await client.GetHubItemsAsync(address, 0, 10);
        Assert.Equal([token, token], recorder.Tokens);
        var song = client.BuildDirectPlayUri(new Track { RatingKey = "1", Media = new AudioMediaInfo { PartKey = address } });
        Assert.Equal(token is not null, song?.Query.Contains("X-Plex-Token=secret") == true);
    }

    [Theory]
    [InlineData("/library/parts/1/file.flac", true)]
    [InlineData("library/parts/1/file.flac?download=0", true)]
    [InlineData("https://plex.test:32400/library/parts/1/file.flac", true)]
    [InlineData("https://music.test/file.flac", false)]
    [InlineData("http://plex.test:32400/library/parts/1/file.flac", false)]
    [InlineData("file:///music/file.flac", false)]
    [InlineData(@"\\music\share\file.flac", false)]
    [InlineData(@"C:\Music\file.flac", false)]
    public void Songs_only_play_directly_from_the_connected_server(string address, bool direct)
    {
        var http = new PlexHttp(new HttpClient(), new PlexClientIdentity("test", "1", "test", "10"), NullLogger.Instance);
        var client = new PlexServerClient(http, new PlexServer { MachineIdentifier = "machine", AccessToken = "secret" },
            new ServerConnection { Uri = new("https://plex.test:32400") }, new ResponseCache());
        var track = new Track { RatingKey = "1", Media = new AudioMediaInfo { PartKey = address } };
        Assert.Equal(direct, client.BuildDirectPlayUri(track) is { Scheme: "https", Host: "plex.test", Port: 32400 });
        Assert.Equal(direct, client.BuildDirectPlayUri(track) is not null);
        Assert.Equal("plex.test", client.BuildTranscodeUri(track, 320, "session").Host);
    }

    [Theory]
    [InlineData(true, null, "account")]
    [InlineData(false, null, null)]
    [InlineData(false, "shared", "shared")]
    public async Task The_account_token_is_only_used_for_the_accounts_own_servers(bool owned, string? own, string? expected)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new[] { new { provides = "server", clientIdentifier = "machine", owned, accessToken = own } });
        using var transport = new HttpClient(new Answer(json));
        var http = new PlexHttp(transport, new PlexClientIdentity("test", "1", "test", "10"), NullLogger.Instance);
        Assert.Equal(expected, Assert.Single(await new PlexTvClient(http).GetServersAsync("account")).AccessToken);
    }

    private sealed class Answer(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
    }

    private sealed class Recorder : HttpMessageHandler
    {
        public bool RejectHttps { get; init; }
        public List<string?> Tokens { get; } = [];
        public List<string> Schemes { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Schemes.Add(request.RequestUri!.Scheme);
            Tokens.Add(request.Headers.TryGetValues("X-Plex-Token", out var values) ? values.Single() : null);
            if (RejectHttps && request.RequestUri.Scheme == "https") throw new HttpRequestException("TLS failed");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent("""{"MediaContainer":{"machineIdentifier":"machine"}}""") });
        }
    }
}
