namespace MelodayMusic.Core.Playlists;

/// <summary>A sun sign: when its season starts, and how it sounds in the Meloday Engine's words.</summary>
public sealed record ZodiacSign(string Name, int Month, int Day, string Sound, string Trait,
    IReadOnlyList<(string Word, double Weight)> Wants, IReadOnlyList<string> Avoid)
{
    internal int Start => Month * 100 + Day;
}

/// <summary>The twelve sun signs on the usual tropical dates, each with a sound for its playlist.</summary>
public static class Zodiac
{
    public static IReadOnlyList<ZodiacSign> Signs { get; } =
    [
        new("Aquarius", 1, 20, "Odd, forward-thinking songs full of synths", "a sign that's a few years ahead of everyone",
            [("Synthesizer", 0.8), ("Electronic", 0.6), ("Hypnotic", 0.5), ("Dreamy", 0.4), ("Glitchy", 0.3)],
            ["Heartbreak", "Lonely", "Sad"]),
        new("Pisces", 2, 19, "Dreamy, drifting songs soaked in reverb", "a sign that lives half in a daydream",
            [("Dreamy", 1.0), ("Wistful", 0.6), ("Reverb-Soaked", 0.5), ("Peaceful", 0.4), ("Ambient", 0.3)],
            ["Aggressive", "Angry", "Screamed", "Punchy"]),
        new("Aries", 3, 21, "Fast, loud songs that start at full tilt", "a sign that never waits for the count-in",
            [("Energetic", 1.0), ("Confident", 0.7), ("Intense", 0.5), ("Punchy", 0.3), ("Electric Guitar", 0.3)],
            ["Very Calm", "Sleep", "Melancholy", "Lonely"]),
        new("Taurus", 4, 20, "Warm, unhurried songs with a groove to sink into", "a sign that knows how to get comfortable",
            [("Mellow", 1.0), ("Sensual", 0.6), ("Cozy", 0.5), ("Soul", 0.3), ("Steady", 0.3)],
            ["Aggressive", "Screamed", "Tense", "Intense"]),
        new("Gemini", 5, 21, "Bright, restless songs that change their mind", "a sign with two of everything",
            [("Playful", 1.0), ("Happy", 0.5), ("Uplifting", 0.4), ("Synth-Pop", 0.3), ("Pop", 0.3)],
            ["Brooding", "Lonely", "Very Calm", "Dark"]),
        new("Cancer", 6, 21, "Tender songs that feel like old photos", "a sign that keeps every ticket stub",
            [("Nostalgic", 1.0), ("Bittersweet", 0.6), ("Romantic", 0.5), ("Soft Vocals", 0.4), ("Cozy", 0.3)],
            ["Aggressive", "Angry", "Screamed", "Party"]),
        new("Leo", 7, 23, "Big songs with a chorus to sing back", "a sign born for the spotlight",
            [("Triumphant", 1.0), ("Confident", 0.8), ("Euphoric", 0.4), ("Singalong", 0.4), ("Brass", 0.3)],
            ["Lonely", "Sad", "Very Calm", "Minimal"]),
        new("Virgo", 8, 23, "Tidy, well-made songs with every part in its place", "a sign that notices the details",
            [("Steady", 1.0), ("Focus", 0.6), ("Minimal", 0.4), ("Acoustic Guitar", 0.3), ("Mellow", 0.3)],
            ["Screamed", "Aggressive", "Party"]),
        new("Libra", 9, 23, "Lovely songs full of harmonies", "a sign that likes everything in tune",
            [("Romantic", 0.8), ("Harmonies", 0.8), ("Dreamy", 0.5), ("Duet", 0.4), ("Strings", 0.3)],
            ["Aggressive", "Angry", "Screamed", "Tense"]),
        new("Scorpio", 10, 23, "Dark, magnetic songs with something under the surface", "a sign that keeps its secrets",
            [("Mysterious", 1.0), ("Dark", 0.6), ("Sensual", 0.6), ("Brooding", 0.4), ("Bass-Heavy", 0.3)],
            ["Playful", "Happy", "Celebration"]),
        new("Sagittarius", 11, 22, "Wide-open songs for the road", "a sign that's already planning the next trip",
            [("Road Trip", 1.0), ("Uplifting", 0.6), ("Energetic", 0.5), ("Hopeful", 0.4), ("Percussion", 0.3)],
            ["Lonely", "Brooding", "Sleep", "Very Calm"]),
        new("Capricorn", 12, 22, "Steady songs that build and keep building", "a sign with a five-year plan",
            [("Confident", 0.8), ("Steady", 0.8), ("Triumphant", 0.5), ("Focus", 0.3), ("Bass", 0.3)],
            ["Playful", "Sleep", "Lonely"]),
    ];

    /// <summary>The sign whose season a day falls in.</summary>
    public static ZodiacSign Of(DateOnly day)
    {
        var key = day.Month * 100 + day.Day;
        return Signs.LastOrDefault(s => s.Start <= key) ?? Signs[^1];
    }

    /// <summary>The last day of the season a day falls in.</summary>
    public static DateOnly SeasonEnds(DateOnly day)
    {
        var key = day.Month * 100 + day.Day;
        var next = Signs.FirstOrDefault(s => s.Start > key);
        var start = next is null ? new DateOnly(day.Year + 1, Signs[0].Month, Signs[0].Day) : new DateOnly(day.Year, next.Month, next.Day);
        return start.AddDays(-1);
    }
}
