using MelodayMusic.Core.Weather;
using Microsoft.Extensions.Logging;

namespace MelodayMusic.Services;

/// <summary>
/// The weather where you are, from Open-Meteo, for the weather playlist. Finding a place sends what you type; checking the weather
/// sends only the place's rough position (about 10 km), a few times a day. Neither the place nor its position is logged.
/// </summary>
public sealed class WeatherService
{
    private static readonly TimeSpan KeptAfterFailure = TimeSpan.FromHours(6);

    private readonly HttpClient _http;
    private readonly LocationStore _location;
    private readonly ILogger<WeatherService> _log;
    private readonly SemaphoreSlim _checking = new(1, 1);
    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private readonly TimeSpan _timeout;
    private int _version;
    private (Place Place, WeatherNow Now)? _last;
    private DateTimeOffset _triedAt;

    public WeatherService(HttpClient http, LocationStore location, ILogger<WeatherService> log,
        TimeProvider? time = null, TimeSpan? timeout = null)
    {
        _http = http;
        _location = location;
        _log = log;
        _time = time ?? TimeProvider.System;
        _timeout = timeout ?? TimeSpan.FromSeconds(15);
        _location.Changed += (_, _) =>
        {
            lock (_gate) { _version++; _last = null; _triedAt = default; }
        };
    }

    public async Task<IReadOnlyList<Place>> SearchAsync(string text, CancellationToken ct = default)
    {
        try
        {
            foreach (var (name, filters) in OpenMeteo.Queries(text))
            {
                var places = OpenMeteo.ParseSearch(await GetAsync(OpenMeteo.SearchUri(name), ct).ConfigureAwait(false), filters);
                if (places.Count > 0) return places;
            }
            return [];
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            if (!ct.IsCancellationRequested) _log.LogInformation("Weather: place search didn't answer ({Kind})", ex.GetType().Name);
            return [];
        }
    }

    /// <summary>The weather now, checked at most every couple of hours. Null without a place, or when it can't be had.</summary>
    public async Task<WeatherNow?> NowAsync(CancellationToken ct = default)
    {
        await _checking.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_location.Get() is not { } place) return null;
            var now = _time.GetUtcNow();
            int version;
            lock (_gate)
            {
                version = _version;
                if (_last is { } again && again.Place == place && now >= again.Now.At && now - again.Now.At < OpenMeteo.CheckEvery) return again.Now;
                if (now >= _triedAt && now - _triedAt < TimeSpan.FromMinutes(20)) return Kept(place, now);
                _triedAt = now;
            }
            WeatherNow? weather;
            try
            {
                weather = OpenMeteo.ParseCurrent(await GetAsync(OpenMeteo.ForecastUri(place), ct).ConfigureAwait(false), now);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                if (ct.IsCancellationRequested) throw;
                _log.LogInformation("Weather: the forecast didn't answer ({Kind})", ex.GetType().Name);
                weather = null;
            }
            lock (_gate)
            {
                if (_version != version || _location.Get() != place) return null;
                if (weather is null) return Kept(place, now);
                _last = (place, weather);
                return weather;
            }
        }
        finally
        {
            _checking.Release();
        }
    }

    private WeatherNow? Kept(Place place, DateTimeOffset now) =>
        _last is { } last && last.Place == place && now >= last.Now.At && now - last.Now.At < KeptAfterFailure ? last.Now : null;

    private async Task<string> GetAsync(Uri uri, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(_timeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("MelodayMusic");
        using var response = await _http.SendAsync(request, deadline.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(deadline.Token).ConfigureAwait(false);
    }
}
