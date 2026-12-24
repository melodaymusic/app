namespace MelodayMusic.Core.Playlists;

/// <summary>
/// Birthday playlists that pair an age with a sound: the party songs of your generation, the slow songs from your first crush.
/// Each one is only planned once you've reached the age it's about.
/// </summary>
public static class GrowingUp
{
    private sealed record Age(string Id, string Title, string Songs, int From, int To, (string Word, double Weight)[] Wants, string[] Avoid);

    public const string Party = "generation-party";
    public const string Summer = "summer-of";
    public const string RaisedOn = "raised-on";
    public const string StillGotIt = "still-got-it";

    private const int StillGotItFrom = 30;

    private static readonly Age[] Ages =
    [
        new("school-disco", "School Disco", "Pop and dance songs", 10, 15,
            [("Dance Floor", 1.0), ("Pop", 0.6), ("Party", 0.5), ("Playful", 0.3)], ["Sad", "Lonely", "Very Calm", "Dark", "Aggressive"]),
        new("first-crush", "First Crush", "Love songs", 12, 16,
            [("Romantic", 1.0), ("Pop", 0.4), ("Hopeful", 0.4), ("Dreamy", 0.3)], ["Aggressive", "Angry", "Screamed", "Dark"]),
        new("teenage-angst", "Teenage Angst", "Loud, restless songs", 13, 18,
            [("Angry", 0.9), ("Distorted Guitar", 0.7), ("Intense", 0.5), ("Brooding", 0.4)], ["Very Calm", "Relaxed", "Peaceful", "Celebration"]),
        new("headphones-on", "Bedroom Door Shut", "Songs to lie on the floor and listen to", 13, 18,
            [("Melancholy", 0.8), ("Dreamy", 0.7), ("Wistful", 0.5), ("Late Night", 0.4)], ["Party", "Celebration", "Workout", "Aggressive"]),
        new("first-car", "First Car", "Windows-down songs", 16, 21,
            [("Road Trip", 1.0), ("Singalong", 0.5), ("Energetic", 0.4), ("Summer", 0.3)], ["Sleep", "Very Calm", "Meditation", "Sad"]),
        new("nights-out", "Big Nights Out", "Dance floor songs", 18, 25,
            [("Dance Floor", 1.0), ("Euphoric", 0.5), ("Late Night", 0.4), ("Bass-Heavy", 0.3)], ["Sad", "Lonely", "Very Calm", "Sleep"]),
        new("quarter-life", "Quarter-Life", "Restless, hopeful songs", 23, 28,
            [("Bittersweet", 0.9), ("Hopeful", 0.6), ("Nostalgic", 0.4), ("Night Drive", 0.3)], ["Party", "Aggressive", "Screamed"]),
        new("wedding-season", "Wedding Season", "First dances and full dance floors", 25, 34,
            [("Celebration", 1.0), ("Romantic", 0.7), ("Singalong", 0.4), ("Happy", 0.4)], ["Sad", "Heartbreak", "Dark", "Angry", "Aggressive"]),
        new("throwback-workout", "Throwback Workout", "High energy songs", 12, 22,
            [("Workout", 1.0), ("Energetic", 0.8), ("Confident", 0.4)], ["Very Calm", "Relaxed", "Sleep", "Sad", "Lonely"]),
        new("back-seat", "Back Seat Singalong", "Sing-along songs", 5, 11,
            [("Singalong", 1.0), ("Happy", 0.6), ("Road Trip", 0.4)], ["Dark", "Angry", "Aggressive", "Screamed", "Sad"]),
    ];

    public static IReadOnlyList<string> Ids { get; } = [Party, .. Ages.Select(a => a.Id), Summer, RaisedOn, StillGotIt];

    public static bool Is(string? ratingKey) => MadePlaylists.IsKey(ratingKey) && Ids.Contains(ratingKey![MadePlaylists.KeyPrefix.Length..]);

    /// <summary>The usual birth years for each generation, as Pew Research draws them.</summary>
    public static string? Generation(int born) => born switch
    {
        >= 2013 => "Gen Alpha",
        >= 1997 => "Gen Z",
        >= 1981 => "Millennial",
        >= 1965 => "Gen X",
        >= 1946 => "Boomer",
        _ => null,
    };

    public static IEnumerable<BirthdayPlan> Plan(DateOnly birthday, DateOnly today)
    {
        var born = birthday.Year;
        var age = today.Year - born;

        // The years are yours, not the whole generation's: someone born in 1982 and someone born in 1995 danced to different songs.
        var party = new Age(Party, Generation(born) is { } name ? $"{name} Party" : "Old School Party", "Party songs", 9, 22,
            [("Party", 1.0), ("Dance Floor", 0.6), ("Singalong", 0.5), ("Celebration", 0.4), ("Energetic", 0.3)],
            ["Sad", "Lonely", "Very Calm", "Sleep", "Melancholy"]);

        foreach (var a in Ages.Prepend(party))
        {
            var last = Math.Min(age, a.To);
            if (last < a.From) continue;
            var years = last == a.From ? $"from {born + last}, when you were {last}" : $"from {born + a.From} to {born + last}, when you were {a.From} to {last}";
            yield return new(Recipe(a.Id, a.Title, $"{a.Songs} {years}.", a.Wants, a.Avoid), born + a.From, born + last);
        }

        var summer = born + 16;
        if (summer <= today.Year)
            yield return new(Recipe(Summer, $"Summer of {summer}", $"Sunny songs from around {summer}, the year you turned 16.",
                [("Summer", 1.0), ("Beach", 0.5), ("Happy", 0.5), ("Playful", 0.3)], ["Winter", "Dark", "Sad", "Brooding"]),
                summer - 1, Math.Min(summer + 1, today.Year));

        yield return new(Recipe(RaisedOn, "Raised On", $"Warm, familiar songs from {born - 12} to {born + 4}, the kind that were already playing at home when you were small.",
            [("Nostalgic", 0.8), ("Soul", 0.5), ("Harmonies", 0.4), ("Happy", 0.4)], ["Aggressive", "Angry", "Screamed", "Dark"]),
            born - 12, Math.Min(born + 4, today.Year));

        if (age >= StillGotItFrom)
            yield return new(Recipe(StillGotIt, "Still Got It", $"Confident new songs from {today.Year - 2} on, because good music didn't stop when you left school.",
                [("Confident", 1.0), ("Energetic", 0.6), ("Euphoric", 0.3)], ["Sad", "Lonely", "Very Calm", "Sleep"]),
                today.Year - 2, today.Year);
    }

    private static PlaylistRecipe Recipe(string id, string title, string description, IReadOnlyList<(string, double)> wants, IReadOnlyList<string> avoid) =>
        new(id, title, description, wants, avoid, null, PlaylistShelf.Birthday);
}
