using System.Globalization;
using MelodayMusic.Core.Audio;
using MelodayMusic.Core.Playlists;
using MelodayMusic.Core.Security;
using MelodayMusic.Core.Weather;

namespace MelodayMusic.Core.Tests;

public class WeatherTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 14, 0, 0, TimeSpan.Zero);

    private static WeatherNow At(Sky sky, double c, bool day = true) => new(sky, c, day, Now);

    [Theory]
    [InlineData(0, Sky.Clear)]
    [InlineData(1, Sky.Clear)]
    [InlineData(3, Sky.Cloudy)]
    [InlineData(45, Sky.Fog)]
    [InlineData(53, Sky.Rain)]
    [InlineData(66, Sky.Rain)]
    [InlineData(81, Sky.Rain)]
    [InlineData(73, Sky.Snow)]
    [InlineData(86, Sky.Snow)]
    [InlineData(95, Sky.Storm)]
    [InlineData(99, Sky.Storm)]
    [InlineData(1234, Sky.Cloudy)]
    public void Weather_codes_become_skies(int code, Sky sky) => Assert.Equal(sky, OpenMeteo.SkyOf(code));

    [Theory]
    [InlineData(Sky.Storm, 30, true, "storm")]
    [InlineData(Sky.Rain, 12, true, "rain")]
    [InlineData(Sky.Snow, -2, false, "snow")]
    [InlineData(Sky.Fog, 5, true, "fog")]
    [InlineData(Sky.Clear, 31, true, "heat")]
    [InlineData(Sky.Cloudy, 29, false, "warm-night")]
    [InlineData(Sky.Clear, 18, true, "sun")]
    [InlineData(Sky.Clear, 2, true, "crisp")]
    [InlineData(Sky.Clear, 18, false, "clear-night")]
    [InlineData(Sky.Cloudy, 14, true, "grey")]
    [InlineData(Sky.Cloudy, 14, false, "grey")]
    public void The_weather_picks_its_playlist(Sky sky, double c, bool day, string mood)
    {
        var now = At(sky, c, day);
        Assert.Equal(mood, WeatherPlaylists.MoodOf(now));
        Assert.Same(WeatherPlaylists.ForMood(mood), WeatherPlaylists.For(now));
    }

    [Fact]
    public void Every_weather_playlist_shares_one_id_and_uses_words_ME_knows()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MelodayMusic.sln"))) dir = dir.Parent;
        var vocabulary = SoundVocabulary.Load(Path.Combine(dir!.FullName, "src", "MelodayMusic.App", "Assets", "Engine", "descriptors.json"));
        var titles = new HashSet<string>();
        foreach (var mood in WeatherPlaylists.Moods)
        {
            var recipe = WeatherPlaylists.ForMood(mood)!;
            Assert.Equal(WeatherPlaylists.Id, recipe.Id);
            Assert.Equal(PlaylistShelf.Weather, recipe.Shelf);
            Assert.True(titles.Add(recipe.Title), recipe.Title);
            Assert.Equal(recipe.Wants.Count, MadePlaylists.Words(recipe, vocabulary).Count);
            Assert.Equal(recipe.Avoid.Count, MadePlaylists.Avoided(recipe, vocabulary).Count);
        }
        Assert.Equal(10, titles.Count);
    }

    [Fact]
    public void The_playlist_is_found_by_its_key_only_while_shown()
    {
        WeatherPlaylists.Use(null);
        Assert.Null(MadePlaylists.RecipeOf(MadePlaylists.KeyPrefix + WeatherPlaylists.Id));
        var rain = WeatherPlaylists.ForMood("rain")!;
        WeatherPlaylists.Use(rain);
        Assert.Same(rain, MadePlaylists.RecipeOf(MadePlaylists.KeyPrefix + WeatherPlaylists.Id));
        Assert.True(WeatherPlaylists.IsKey(MadePlaylists.KeyFor(rain)));
        Assert.Equal(6, MadePlaylists.Rail(PlaylistShelf.Weather));
        WeatherPlaylists.Use(null);
    }

    [Fact]
    public void Places_are_kept_to_about_ten_kilometres()
    {
        var place = Place.Rough("Halifax, Nova Scotia, Canada", 44.64876, -63.57532);
        Assert.Equal(44.6, place.Latitude);
        Assert.Equal(-63.6, place.Longitude);
    }

    [Fact]
    public void The_forecast_asks_with_the_rough_position_only()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var uri = OpenMeteo.ForecastUri(Place.Rough("Somewhere", 44.64876, -63.57532)).ToString();
            Assert.Contains("latitude=44.6&longitude=-63.6&", uri);
            Assert.DoesNotContain("Somewhere", uri);
            Assert.DoesNotContain("44.64", uri);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void A_search_sends_the_town_and_filters_by_what_follows_a_comma()
    {
        var (name, filters) = OpenMeteo.SplitQuery(" Paris , Texas");
        Assert.Equal("Paris", name);
        Assert.Equal(["Texas"], filters);
        Assert.Contains("name=St.%20John", OpenMeteo.SearchUri("St. John's").AbsoluteUri);
        const string json = """
            {"results":[
              {"name":"Paris","latitude":48.85341,"longitude":2.3488,"country":"France","country_code":"FR","admin1":"Île-de-France"},
              {"name":"Paris","latitude":33.66094,"longitude":-95.55551,"country":"United States","country_code":"US","admin1":"Texas","admin2":"Lamar"},
              {"name":"Nowhere"}
            ]}
            """;
        var all = OpenMeteo.ParseSearch(json, []);
        Assert.Equal(["Paris, Île-de-France, France", "Paris, Texas, United States"], all.Select(p => p.Name));
        var texas = Assert.Single(OpenMeteo.ParseSearch(json, ["tex"]));
        Assert.Equal(33.7, texas.Latitude);
        Assert.Empty(OpenMeteo.ParseSearch("""{"generationtime_ms":0.5}""", []));
    }

    [Fact]
    public void A_town_typed_with_its_region_is_searched_by_name_and_kept_to_the_region()
    {
        var queries = OpenMeteo.Queries("london ontario");
        Assert.Equal(["london ontario", "london"], queries.Select(q => q.Name));
        Assert.Equal(["ontario"], queries[1].Filters);
        Assert.Equal(3, OpenMeteo.Queries("new york new york usa").Count);
        Assert.Equal(["Halifax"], OpenMeteo.Queries("Halifax, Nova Scotia").Select(q => q.Name));
        Assert.Empty(OpenMeteo.Queries(" a "));

        const string json = """
            {"results":[
              {"name":"London","latitude":51.50853,"longitude":-0.12574,"country":"United Kingdom","country_code":"GB","admin1":"England"},
              {"name":"London","latitude":42.98339,"longitude":-81.23304,"country":"Canada","country_code":"CA","admin1":"Ontario","admin2":"Middlesex County"}
            ]}
            """;
        var place = Assert.Single(OpenMeteo.ParseSearch(json, queries[1].Filters));
        Assert.Equal("London, Ontario, Canada", place.Name);
        Assert.Single(OpenMeteo.ParseSearch(json, ["ont"]));
        Assert.Single(OpenMeteo.ParseSearch(json, ["middlesex"]));
        Assert.Single(OpenMeteo.ParseSearch(json, ["united kingdom"]));
        Assert.Empty(OpenMeteo.ParseSearch(json, ["texas"]));
    }

    [Fact]
    public void The_current_weather_is_read_from_the_forecast()
    {
        var now = OpenMeteo.ParseCurrent("""{"current":{"time":"2026-12-18T14:00","temperature_2m":3.4,"weather_code":61,"is_day":0}}""", Now);
        Assert.Equal(new WeatherNow(Sky.Rain, 3.4, false, Now), now);
        Assert.Null(OpenMeteo.ParseCurrent("""{"error":true}""", Now));
    }

    private sealed class MemorySecret : ISecretStore
    {
        public string? Value { get; set; }
        public string? Load() => Value;
        public void Save(string secret) => Value = secret;
        public void Clear() => Value = null;
        public bool HasSecret => Value is not null;
    }

    [Fact]
    public void The_store_keeps_only_the_rough_place_and_forgets_it_on_request()
    {
        var secret = new MemorySecret();
        var store = new LocationStore(secret);
        var changes = 0;
        store.Changed += (_, _) => changes++;
        Assert.Null(store.Get());

        store.Set(new Place("Halifax, Nova Scotia, Canada", 44.64876, -63.57532));
        Assert.DoesNotContain("44.64", secret.Value);
        Assert.Equal(new Place("Halifax, Nova Scotia, Canada", 44.6, -63.6), new LocationStore(secret).Get());

        store.Set(Place.Rough("Halifax, Nova Scotia, Canada", 44.6, -63.6));
        Assert.Equal(1, changes);

        store.Set(new Place("Nowhere", 120, 0));
        Assert.Equal(1, changes);

        store.Set(null);
        Assert.Null(secret.Value);
        Assert.Null(store.Get());
        Assert.Equal(2, changes);

        Assert.Null(new LocationStore(new MemorySecret { Value = "not json" }).Get());
    }
}
