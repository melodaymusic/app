using MelodayMusic.Core.Playlists;

namespace MelodayMusic.Core.Weather;

/// <summary>
/// One playlist that follows the weather where you are. Its name and description only ever describe the weather ("Rain on the
/// Window"), never the place, so keeping it on Plex or sharing it gives away nothing about where you live.
/// </summary>
public static class WeatherPlaylists
{
    public const string Id = "weather";
    public const double HotC = 27;
    public const double ColdC = 8;

    private static readonly Dictionary<string, PlaylistRecipe> ByMood = new (string Mood, PlaylistRecipe Recipe)[]
    {
        Recipe("storm", "Thunder Rolling In", "Big, dark songs for the storm outside.",
            [("Dark", 0.8), ("Tense", 0.6), ("Brooding", 0.5), ("Rainy Day", 0.5), ("Intense", 0.3)], ["Playful", "Beach", "Summer", "Celebration"]),
        Recipe("rain", "Rain on the Window", "Soft, thoughtful songs for while it rains.",
            [("Rainy Day", 1.0), ("Mellow", 0.5), ("Melancholy", 0.4), ("Cozy", 0.4), ("Wistful", 0.3)], ["Party", "Aggressive", "Beach", "Summer"]),
        Recipe("snow", "Snow Day", "Warm, cozy songs for while it snows.",
            [("Winter", 1.0), ("Cozy", 0.8), ("Peaceful", 0.4), ("Dreamy", 0.3)], ["Beach", "Summer", "Aggressive"]),
        Recipe("fog", "Lost in the Fog", "Hazy, dreamy songs for a foggy day.",
            [("Dreamy", 1.0), ("Mysterious", 0.6), ("Reverb-Soaked", 0.6), ("Hypnotic", 0.4)], ["Party", "Aggressive", "Celebration"]),
        Recipe("heat", "Heatwave", "Sun-baked songs for a hot one.",
            [("Summer", 1.0), ("Beach", 0.7), ("Sensual", 0.4), ("Happy", 0.3), ("Dance Floor", 0.3)], ["Winter", "Christmas", "Sad", "Lonely"]),
        Recipe("warm-night", "Warm Night", "Slow, warm songs for a hot night.",
            [("Summer", 0.7), ("Late Night", 0.6), ("Sensual", 0.6), ("Night Drive", 0.4)], ["Winter", "Christmas", "Morning", "Aggressive"]),
        Recipe("sun", "Blue Skies", "Bright songs for a clear day.",
            [("Happy", 0.8), ("Uplifting", 0.7), ("Summer", 0.5), ("Hopeful", 0.4), ("Road Trip", 0.3)], ["Dark", "Sad", "Lonely", "Winter"]),
        Recipe("crisp", "Crisp and Clear", "Bright songs for a cold, clear day.",
            [("Uplifting", 0.6), ("Winter", 0.6), ("Hopeful", 0.5), ("Peaceful", 0.3), ("Unplugged", 0.3)], ["Beach", "Summer", "Aggressive"]),
        Recipe("clear-night", "Clear Night Sky", "Spacious, starry songs for a clear night.",
            [("Dreamy", 0.8), ("Peaceful", 0.6), ("Late Night", 0.6), ("Reverb-Soaked", 0.3)], ["Party", "Aggressive", "Morning"]),
        Recipe("grey", "Grey Skies", "Mellow songs for an overcast day.",
            [("Mellow", 0.8), ("Wistful", 0.6), ("Bittersweet", 0.5), ("Chill Out", 0.5), ("Cozy", 0.3)], ["Party", "Beach", "Celebration"]),
    }.ToDictionary(m => m.Mood, m => m.Recipe, StringComparer.Ordinal);

    public static IReadOnlyCollection<string> Moods => ByMood.Keys;

    /// <summary>The weather playlist being shown right now, if any.</summary>
    public static PlaylistRecipe? Current { get; private set; }

    public static void Use(PlaylistRecipe? recipe) => Current = recipe;

    public static bool IsId(string id) => id == Id;

    public static bool IsKey(string? ratingKey) => ratingKey == MadePlaylists.KeyPrefix + Id;

    public static PlaylistRecipe? RecipeOf(string id) => IsId(id) ? Current : null;

    /// <summary>Which kind of weather it is, for picking the playlist. Clear and cloudy skies split by temperature and daylight.</summary>
    public static string MoodOf(WeatherNow now) => now.Sky switch
    {
        Sky.Storm => "storm",
        Sky.Rain => "rain",
        Sky.Snow => "snow",
        Sky.Fog => "fog",
        _ when now.TemperatureC >= HotC => now.IsDay ? "heat" : "warm-night",
        Sky.Clear when !now.IsDay => "clear-night",
        Sky.Clear => now.TemperatureC < ColdC ? "crisp" : "sun",
        _ => "grey",
    };

    public static PlaylistRecipe For(WeatherNow now) => ByMood[MoodOf(now)];

    public static PlaylistRecipe? ForMood(string mood) => ByMood.GetValueOrDefault(mood);

    private static (string, PlaylistRecipe) Recipe(string mood, string title, string description, IReadOnlyList<(string, double)> wants,
        IReadOnlyList<string> avoid) => (mood, new(Id, title, description, wants, avoid, null, PlaylistShelf.Weather));
}
