using System.Globalization;
using System.Text.Json;

namespace MelodayMusic.Core.Weather;

public enum Sky
{
    Clear,
    Cloudy,
    Fog,
    Rain,
    Snow,
    Storm,
}

/// <summary>The weather where you are right now.</summary>
public sealed record WeatherNow(Sky Sky, double TemperatureC, bool IsDay, DateTimeOffset At);

/// <summary>
/// A place you picked for the weather. Its position is kept to one decimal place (about 10 km), which is all a forecast needs,
/// so nothing more precise is ever saved or sent.
/// </summary>
public sealed record Place(string Name, double Latitude, double Longitude)
{
    public static Place Rough(string name, double latitude, double longitude) =>
        new(name, Math.Round(latitude, 1, MidpointRounding.AwayFromZero), Math.Round(longitude, 1, MidpointRounding.AwayFromZero));
}

/// <summary>
/// Open-Meteo, a free weather service with no account or key. Finding a place sends the town you typed; checking the weather
/// sends only the rough position. Nothing else about you goes with either.
/// </summary>
public static class OpenMeteo
{
    public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(2);

    /// <summary>"Paris, Texas" looks up Paris and keeps the ones in Texas.</summary>
    public static (string Name, IReadOnlyList<string> Filters) SplitQuery(string text)
    {
        var parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? (string.Empty, []) : (parts[0], parts.Skip(1).ToList());
    }

    /// <summary>
    /// The searches to try in turn. Open-Meteo matches place names only, so "london ontario" finds nothing; after the whole name,
    /// the last words come off and become filters instead: "london" kept to places in Ontario. At most three searches.
    /// </summary>
    public static IReadOnlyList<(string Name, IReadOnlyList<string> Filters)> Queries(string text)
    {
        var (name, filters) = SplitQuery(text);
        if (name.Length < 2) return [];
        var queries = new List<(string, IReadOnlyList<string>)> { (name, filters) };
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var keep = words.Length - 1; keep >= 1 && queries.Count < 3; keep--)
        {
            var shorter = string.Join(' ', words.Take(keep));
            if (shorter.Length < 2) break;
            queries.Add((shorter, [string.Join(' ', words.Skip(keep)), .. filters]));
        }
        return queries;
    }

    /// <summary>A filter matches the start of a place's name, region, county or country, or of any word in them ("ont", "nova scotia").</summary>
    public static bool Matches(string filter, IEnumerable<string> known) => known.Any(k =>
        k.StartsWith(filter, StringComparison.CurrentCultureIgnoreCase)
        || k.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries).Any(w => w.StartsWith(filter, StringComparison.CurrentCultureIgnoreCase))
        || (filter.Contains(' ') && filter.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(f => Matches(f, [k]))));

    public static Uri SearchUri(string name) =>
        new($"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(name)}&count=10&language=en&format=json");

    public static Uri ForecastUri(Place place) => new(string.Create(CultureInfo.InvariantCulture,
        $"https://api.open-meteo.com/v1/forecast?latitude={place.Latitude:0.0}&longitude={place.Longitude:0.0}&current=temperature_2m,weather_code,is_day"));

    /// <summary>The places a search found, best match first, narrowed by any region or country typed after a comma.</summary>
    public static IReadOnlyList<Place> ParseSearch(string json, IReadOnlyList<string> filters)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return [];
        var places = new List<Place>();
        foreach (var r in results.EnumerateArray())
        {
            if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("latitude", out var lat) || !r.TryGetProperty("longitude", out var lon)
                || lat.ValueKind != JsonValueKind.Number || lon.ValueKind != JsonValueKind.Number
                || !lat.TryGetDouble(out var latitude) || !lon.TryGetDouble(out var longitude)
                || latitude is not (>= -90 and <= 90) || longitude is not (>= -180 and <= 180)) continue;
            var name = Text(r, "name");
            if (name is null) continue;
            var region = Text(r, "admin1");
            var country = Text(r, "country");
            var known = new[] { name, region, Text(r, "admin2"), country, Text(r, "country_code") }.OfType<string>().ToList();
            if (!filters.All(f => Matches(f, known))) continue;
            var label = string.Join(", ", new[] { name, region, country }.OfType<string>().Where(s => s.Length > 0).Distinct());
            places.Add(Place.Rough(label, latitude, longitude));
        }
        return places;
    }

    public static WeatherNow? ParseCurrent(string json, DateTimeOffset now)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("current", out var current) || current.ValueKind != JsonValueKind.Object) return null;
        if (!current.TryGetProperty("weather_code", out var code) || !current.TryGetProperty("temperature_2m", out var temperature)) return null;
        if (code.ValueKind != JsonValueKind.Number || !code.TryGetInt32(out var weatherCode)
            || temperature.ValueKind != JsonValueKind.Number || !temperature.TryGetDouble(out var c) || c is not (>= -100 and <= 70)) return null;
        var day = true;
        if (current.TryGetProperty("is_day", out var isDay))
        {
            if (isDay.ValueKind != JsonValueKind.Number || !isDay.TryGetInt32(out var d) || d is not (0 or 1)) return null;
            day = d == 1;
        }
        return new WeatherNow(SkyOf(weatherCode), c, day, now);
    }

    /// <summary>The sky for a WMO weather code, as Open-Meteo reports it.</summary>
    public static Sky SkyOf(int code) => code switch
    {
        0 or 1 => Sky.Clear,
        2 or 3 => Sky.Cloudy,
        45 or 48 => Sky.Fog,
        >= 51 and <= 67 or >= 80 and <= 82 => Sky.Rain,
        >= 71 and <= 77 or 85 or 86 => Sky.Snow,
        >= 95 and <= 99 => Sky.Storm,
        _ => Sky.Cloudy,
    };

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
}
