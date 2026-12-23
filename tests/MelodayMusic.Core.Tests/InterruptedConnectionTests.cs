using System.Net;
using System.Text;
using MelodayMusic.Core.Caching;
using MelodayMusic.Core.Lyrics;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;
using MelodayMusic.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace MelodayMusic.Core.Tests;

public sealed class InterruptedConnectionTests : IDisposable
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan TooLong = TimeSpan.FromSeconds(10);
    private const string Reply = """{"MediaContainer":{"size":0}}""";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "meloday-interrupted-" + Guid.NewGuid().ToString("N"));

    private static PlexServerClient Client(Func<Stream> body, TimeSpan? stallLimit = null)
    {
        var http = new PlexHttp(new HttpClient(new Server(body)), new PlexClientIdentity("test", "1", "test", "10"), NullLogger.Instance) { StallLimit = stallLimit ?? Short };
        return new(http, new PlexServer { MachineIdentifier = "a", AccessToken = "secret" },
            new ServerConnection { Uri = new Uri("https://plex.test/") }, new ResponseCache());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_reply_that_stalls_or_breaks_off_is_reported_as_an_unreachable_server(bool stalls)
    {
        var client = Client(() => new BrokenStream(Reply[..10], stalls));
        await Assert.ThrowsAsync<PlexUnreachableException>(() => client.GetMusicSectionsAsync().WaitAsync(TooLong));
        await Assert.ThrowsAsync<PlexUnreachableException>(() => client.GetImageBytesAsync("/photo").WaitAsync(TooLong));
    }

    [Fact]
    public async Task Leaving_while_a_reply_is_arriving_is_a_cancellation_and_not_an_error()
    {
        using var leave = new CancellationTokenSource(TimeSpan.FromMilliseconds(20));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Client(() => new BrokenStream(Reply[..10], stalls: true), stallLimit: TooLong).GetImageBytesAsync("/photo", leave.Token).WaitAsync(TooLong));
    }

    [Fact]
    public async Task A_slow_reply_that_keeps_arriving_is_read_to_its_end()
    {
        var slow = new StallTimeoutStream(new BrokenStream(Reply, stalls: false, pause: TimeSpan.FromMilliseconds(50), ends: true), TimeSpan.FromSeconds(1));
        using var read = new MemoryStream();
        await slow.CopyToAsync(read).WaitAsync(TooLong);
        Assert.Equal(Reply, Encoding.UTF8.GetString(read.ToArray()));
    }

    [Fact]
    public async Task A_stuck_download_fails_and_the_next_one_still_runs()
    {
        var requests = 0;
        var http = new HttpClient(new Server(() => ++requests == 1 ? new BrokenStream("part", stalls: true) : new MemoryStream("audio"u8.ToArray())));
        var client = Client(() => new MemoryStream());
        var downloads = new DownloadManager(_folder, () => client, http, _ => false, NullLogger<DownloadManager>.Instance) { StallLimit = Short };
        var finished = new TaskCompletionSource<(int Done, int Failed)>();
        downloads.Finished += (done, failed) => finished.TrySetResult((done, failed));
        downloads.Download([Song("1"), Song("2")]);
        Assert.Equal((1, 1), await finished.Task.WaitAsync(TooLong));
        Assert.False(downloads.IsDownloaded("1"));
        Assert.True(downloads.IsDownloaded("2"));
    }

    [Fact]
    public async Task A_lyrics_lookup_that_stalls_is_given_up()
    {
        var lyrics = new LrcLibClient(new HttpClient(new Server(() => new BrokenStream("{", stalls: true))), "1") { Timeout = Short };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lyrics.GetAsync("Artist", "Song", null, TimeSpan.FromMinutes(3)).WaitAsync(TooLong));
    }

    private static Track Song(string key) => new() { RatingKey = key, Title = key, Media = new AudioMediaInfo { PartKey = $"/audio/{key}.mp3", Codec = "mp3" } };

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    private sealed class Server(Func<Stream> body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body()) });
    }

    // Hands over its text a byte at a time, then ends, goes quiet or drops the connection.
    private sealed class BrokenStream(string text, bool stalls, TimeSpan pause = default, bool ends = false) : MemoryStream(Encoding.UTF8.GetBytes(text))
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (pause > TimeSpan.Zero) await Task.Delay(pause, ct);
            if (Position < Length) return await base.ReadAsync(buffer[..1], ct);
            if (stalls) await Task.Delay(Timeout.Infinite, ct);
            return ends ? 0 : throw new HttpIOException(HttpRequestError.ResponseEnded);
        }

        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken ct) => CopyAsync(destination, ct);

        private async Task CopyAsync(Stream destination, CancellationToken ct)
        {
            var one = new byte[1];
            while (await ReadAsync(one, ct) > 0) destination.WriteByte(one[0]);
        }
    }
}
