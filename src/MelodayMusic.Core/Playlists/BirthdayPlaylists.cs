using System.Globalization;

namespace MelodayMusic.Core.Playlists;

/// <summary>
/// One birthday playlist as planned: a sound recipe (sign, season, birthday week), a span of release years with how much each
/// year counts (formative years peak in your mid-teens), or both (<see cref="GrowingUp"/>).
/// Widens lets a single-year list take the years either side when that year is thin in your library.
/// </summary>
public sealed record BirthdayPlan(PlaylistRecipe Recipe, int FirstYear = 0, int LastYear = 0, double PeakYear = 0, double Spread = 0,
    bool Widens = false)
{
    public bool ByYear => FirstYear > 0;
    public bool BySound => Recipe.Wants.Count > 0;

    public double Fit(int year) => Spread <= 0 ? 1 : Math.Exp(-(year - PeakYear) * (year - PeakYear) / (2 * Spread * Spread));
}

/// <summary>
/// Playlists made from your birthday: your sign, the zodiac season, your birthday week, and the years that shaped what you
/// listen to. The birthday itself stays in <see cref="BirthdayStore"/>; ids here are neutral, and titles such as "Scorpio" or
/// "Class of 2010" are worked out when shown, never saved.
/// </summary>
public static class BirthdayPlaylists
{
    public const string Stars = "stars";
    public const string Season = "season";
    public const string Birthday = "birthday";
    public const string Formative = "formative";
    public const string ClassOf = "class-of";
    public const string BornIn = "born-in";
    public const string BeforeYourTime = "before-your-time";

    /// <summary>The sign a Stars or Season playlist is named after, for its cover art; null for the others.</summary>
    public static ZodiacSign? SignOf(PlaylistRecipe recipe) => recipe.Id switch
    {
        Stars => Zodiac.Signs.FirstOrDefault(s => s.Name == recipe.Title),
        Season => Zodiac.Signs.FirstOrDefault(s => recipe.Title == $"{s.Name} Season"),
        _ => null,
    };

    public static IReadOnlyList<string> Ids { get; } = [Birthday, Stars, Season, Formative, ClassOf, BornIn, BeforeYourTime, .. GrowingUp.Ids];

    /// <summary>The recipes as last shown, so a playlist's key finds its recipe. Empty without a birthday.</summary>
    public static IReadOnlyList<PlaylistRecipe> Current { get; private set; } = [];

    public static void Use(IReadOnlyList<PlaylistRecipe> recipes) => Current = recipes;

    public static bool IsId(string? id) => id is not null && Ids.Contains(id);

    public static bool Is(PlaylistRecipe? recipe) => recipe?.Shelf == PlaylistShelf.Birthday;

    public static bool IsKey(string? ratingKey) => MadePlaylists.IsKey(ratingKey) && IsId(ratingKey![MadePlaylists.KeyPrefix.Length..]);

    public static PlaylistRecipe? RecipeOf(string id) => Current.FirstOrDefault(r => r.Id == id);

    /// <summary>What a log line may call a playlist: birthday playlists go by their id, since their titles give the birthday away.</summary>
    public static string LogName(PlaylistRecipe recipe) => Is(recipe) ? recipe.Id : recipe.Title;

    private static readonly (string Word, double Weight)[] Party =
        [("Celebration", 1.0), ("Happy", 0.6), ("Party", 0.5), ("Singalong", 0.4), ("Euphoric", 0.3)];

    private static readonly string[] NoDowners = ["Sad", "Lonely", "Heartbreak", "Melancholy", "Dark"];

    /// <summary>
    /// The playlists for a birthday as of a day, in shelf order. Widened names the single-year lists that took the years either
    /// side, which changes their description.
    /// </summary>
    public static IReadOnlyList<BirthdayPlan> Plan(DateOnly birthday, DateOnly today, IReadOnlySet<string>? widened = null)
    {
        var plans = new List<BirthdayPlan>();
        var born = birthday.Year;
        var sign = Zodiac.Of(birthday);
        var season = Zodiac.Of(today);
        var ends = Zodiac.SeasonEnds(today).ToString("d MMMM", CultureInfo.CurrentCulture);
        bool Wide(string id) => widened?.Contains(id) == true;

        if (InBirthdayWeek(birthday, today))
            plans.Add(new(Recipe(Birthday, "Happy Birthday", "Songs to celebrate with, picked from the ones you love most. Happy birthday from Meloday.",
                Party, NoDowners)));

        var yours = season == sign ? $" It's your season until {ends}." : "";
        plans.Add(new(Recipe(Stars, sign.Name, $"{sign.Sound}, for {sign.Trait}.{yours}", sign.Wants, sign.Avoid)));

        if (season != sign)
            plans.Add(new(Recipe(Season, $"{season.Name} Season",
                $"The sun's in {season.Name} until {ends}. {season.Sound}, picked from the songs you love.", season.Wants, season.Avoid)));

        var first = born + 12;
        var last = Math.Min(born + 22, today.Year);
        if (first <= today.Year)
            plans.Add(new(Recipe(Formative, "Formative Years",
                $"Songs from {first} to {last}, the years you were 12 to {last - born}, leaning on your mid-teens, when music tends to stick for life."),
                first, last, born + 15.5, 3.5));

        var eighteen = born + 18;
        if (eighteen <= today.Year)
            plans.Add(new(Recipe(ClassOf, $"Class of {eighteen}", Wide(ClassOf)
                    ? $"Songs from {eighteen - 1} to {eighteen + 1}, around the year you turned 18."
                    : $"Songs from {eighteen}, the year you turned 18."),
                eighteen, eighteen, Widens: true));

        plans.Add(new(Recipe(BornIn, $"Born in {born}", Wide(BornIn)
                ? $"Songs from {born - 1} to {born + 1}, around the year you arrived."
                : $"Songs from {born}, the year you arrived."),
            born, born, Widens: true));

        plans.Add(new(Recipe(BeforeYourTime, "Before Your Time",
                $"Songs from {born - 30} to {born - 20}, the generation before you arrived, picked from the ones you love."),
            born - 30, born - 20));
        plans.AddRange(GrowingUp.Plan(birthday, today));
        return plans;
    }

    private static PlaylistRecipe Recipe(string id, string title, string description,
        IReadOnlyList<(string Word, double Weight)>? wants = null, IReadOnlyList<string>? avoid = null) =>
        new(id, title, description, wants ?? [], avoid ?? [], null, PlaylistShelf.Birthday);

    /// <summary>Whether this week, Monday to Sunday, has your birthday in it.</summary>
    public static bool InBirthdayWeek(DateOnly birthday, DateOnly today)
    {
        var monday = MadePlaylists.WeekOf(new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue)));
        var sunday = monday.AddDays(6);
        return new[] { monday.Year, sunday.Year }.Distinct().Select(y => On(birthday, y)).Any(d => d >= monday && d <= sunday);
    }

    /// <summary>Your birthday in a given year; 29 February falls on the 28th in other years.</summary>
    public static DateOnly On(DateOnly birthday, int year) =>
        new(year, birthday.Month, Math.Min(birthday.Day, DateTime.DaysInMonth(year, birthday.Month)));

    /// <summary>
    /// The songs a year-based list can choose from, with how much each one's year counts. Compilations are left out, since their
    /// year is when the compilation came out. A single-year list that's thin takes the years either side at half weight.
    /// </summary>
    public static IReadOnlyList<(PlaylistCandidate<T> Candidate, double Fit)> YearPool<T>(BirthdayPlan plan, IReadOnlyList<PlaylistCandidate<T>> library,
        Func<T, int?> yearOf, out bool widened)
    {
        widened = false;
        if (!plan.ByYear) return [];
        var dated = library
            .Where(c => !string.Equals(c.Artist, "Various Artists", StringComparison.OrdinalIgnoreCase))
            .Select(c => (Candidate: c, Year: yearOf(c.Item) ?? 0))
            .Where(p => p.Year is >= 1900 and <= 2100)
            .ToList();
        var pool = dated.Where(p => p.Year >= plan.FirstYear && p.Year <= plan.LastYear).Select(p => (p.Candidate, plan.Fit(p.Year))).ToList();
        if (!plan.Widens || pool.Count >= MadePlaylists.Length * 2) return pool;
        var wider = dated.Where(p => p.Year >= plan.FirstYear - 1 && p.Year <= plan.LastYear + 1)
            .Select(p => (p.Candidate, p.Year >= plan.FirstYear && p.Year <= plan.LastYear ? plan.Fit(p.Year) : 0.5 * plan.Fit(p.Year)))
            .ToList();
        if (wider.Count <= pool.Count) return pool;
        widened = true;
        return wider;
    }
}
