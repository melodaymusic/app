using System.Net;
using MelodayMusic.Core.Security;
using MelodayMusic.Core.Weather;
using MelodayMusic.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace MelodayMusic.Core.Tests;

public class WeatherServiceTests
{
    private const string Forecast = """{"current":{"temperature_2m":3.4,"weather_code":61,"is_day":0}}""";
    private sealed class Secret : ISecretStore
    {
        public string? Value;
        public string? Load() => Value;
        public void Save(string value) => Value = value;
        public void Clear() => Value = null;
        public bool HasSecret => Value is not null;
    }
    private sealed class Time : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class Server : HttpMessageHandler
    {
        public int Calls;
        public string Body = Forecast;
        public bool Block, Fail;
        public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Started.TrySetResult();
            if (Block) await Release.Task.WaitAsync(ct);
            return new(Fail ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK) { Content = new StringContent(Body) };
        }
    }
    private static LocationStore Location()
    {
        var location = new LocationStore(new Secret());
        location.Set(Place.Rough("A", 40, -60));
        return location;
    }
    private static WeatherService Service(Server server, LocationStore location, Time? time = null, TimeSpan? timeout = null) =>
        new(new HttpClient(server), location, NullLogger<WeatherService>.Instance, time, timeout);

    [Fact]
    public async Task Changed_or_removed_locations_discard_outstanding_results_and_can_request_immediately()
    {
        foreach (var remove in new[] { false, true })
        {
            var server = new Server { Block = true };
            var location = Location();
            var service = Service(server, location);
            var request = service.NowAsync();
            await server.Started.Task;
            location.Set(remove ? null : Place.Rough("B", 50, -70));
            server.Release.TrySetResult();
            Assert.Null(await request);
            Assert.Equal(!remove, await service.NowAsync() is not null);
            Assert.Equal(remove ? 1 : 2, server.Calls);
        }
    }

    [Fact]
    public async Task Concurrent_requests_share_the_result_and_failures_retry_after_the_backoff()
    {
        var server = new Server { Block = true };
        var time = new Time();
        var service = Service(server, Location(), time);
        var first = service.NowAsync();
        var second = service.NowAsync();
        await server.Started.Task;
        server.Release.TrySetResult();
        Assert.Equal(await first, await second);
        Assert.Equal(1, server.Calls);
        time.Now += TimeSpan.FromHours(3);
        server.Fail = true;
        Assert.NotNull(await service.NowAsync()); // Retain recent weather during an outage.
        Assert.NotNull(await service.NowAsync());
        Assert.Equal(2, server.Calls);
        time.Now += TimeSpan.FromHours(4);
        Assert.Null(await service.NowAsync()); // Never keep it indefinitely.
        time.Now += TimeSpan.FromMinutes(21);
        server.Fail = false;
        Assert.NotNull(await service.NowAsync());
        Assert.Equal(4, server.Calls);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"current\":null}")]
    [InlineData("{\"current\":{\"temperature_2m\":null,\"weather_code\":61}}")]
    [InlineData("{\"current\":{\"temperature_2m\":300,\"weather_code\":61}}")]
    [InlineData("{\"current\":{\"temperature_2m\":3,\"weather_code\":\"rain\"}}")]
    [InlineData("{broken")]
    public async Task Invalid_weather_is_unavailable_and_can_be_retried(string body)
    {
        var server = new Server { Body = body };
        var time = new Time();
        var service = Service(server, Location(), time);
        Assert.Null(await service.NowAsync());
        time.Now += TimeSpan.FromMinutes(21);
        server.Body = Forecast;
        Assert.NotNull(await service.NowAsync());
    }

    [Fact]
    public async Task A_hung_request_times_out_and_releases_the_gate()
    {
        var server = new Server { Block = true };
        var location = Location();
        var service = Service(server, location, timeout: TimeSpan.FromMilliseconds(50));
        Assert.Null(await service.NowAsync().WaitAsync(TimeSpan.FromSeconds(5)));
        location.Set(Place.Rough("B", 50, -70));
        server.Block = false;
        Assert.NotNull(await service.NowAsync());
    }
}
