using MelodayMusic.Core.Playlists;
using MelodayMusic.Core.Security;

namespace MelodayMusic.Core.Tests;

public class BirthdayPlaylistsTests
{
    private static readonly DateOnly Birthday = new(1992, 11, 5);
    private static readonly DateOnly Today = new(2026, 12, 18);

    private static BirthdayPlan PlanFor(string id, DateOnly birthday, DateOnly today, IReadOnlySet<string>? widened = null) =>
        BirthdayPlaylists.Plan(birthday, today, widened).Single(p => p.Recipe.Id == id);

    [Theory]
    [InlineData(1, 1, "Capricorn")]
    [InlineData(1, 19, "Capricorn")]
    [InlineData(1, 20, "Aquarius")]
    [InlineData(2, 29, "Pisces")]
    [InlineData(3, 20, "Pisces")]
    [InlineData(3, 21, "Aries")]
    [InlineData(7, 23, "Leo")]
    [InlineData(11, 5, "Scorpio")]
    [InlineData(12, 21, "Sagittarius")]
    [InlineData(12, 22, "Capricorn")]
    [InlineData(12, 31, "Capricorn")]
    public void Signs_follow_the_usual_dates(int month, int day, string sign) =>
        Assert.Equal(sign, Zodiac.Of(new DateOnly(2024, month, day)).Name);

    [Fact]
    public void A_season_ends_the_day_before_the_next_sign_starts()
    {
        Assert.Equal(new DateOnly(2026, 12, 21), Zodiac.SeasonEnds(new DateOnly(2026, 12, 18)));
        Assert.Equal(new DateOnly(2027, 1, 19), Zodiac.SeasonEnds(new DateOnly(2026, 12, 25)));
        Assert.Equal(new DateOnly(2026, 1, 19), Zodiac.SeasonEnds(new DateOnly(2026, 1, 3)));
    }

    [Fact]
    public void Every_sign_asks_for_words_the_engine_knows()
    {
        Assert.Equal(12, Zodiac.Signs.Select(s => s.Name).Distinct().Count());
        foreach (var sign in Zodiac.Signs)
        {
            Assert.NotEmpty(sign.Wants);
            Assert.NotEmpty(sign.Avoid);
            Assert.DoesNotContain(sign.Wants, w => sign.Avoid.Contains(w.Word));
        }
    }

    [Fact]
    public void A_birthday_plans_its_sign_the_season_and_the_years()
    {
        var plans = BirthdayPlaylists.Plan(Birthday, Today);
        Assert.Equal([BirthdayPlaylists.Stars, BirthdayPlaylists.Season, BirthdayPlaylists.Formative, BirthdayPlaylists.ClassOf,
            BirthdayPlaylists.BornIn, BirthdayPlaylists.BeforeYourTime], plans.Take(6).Select(p => p.Recipe.Id));
        Assert.Equal(["Scorpio", "Sagittarius Season", "Formative Years", "Class of 2010", "Born in 1992", "Before Your Time"],
            plans.Take(6).Select(p => p.Recipe.Title));
        Assert.All(plans, p => Assert.Equal(PlaylistShelf.Birthday, p.Recipe.Shelf));

        var formative = PlanFor(BirthdayPlaylists.Formative, Birthday, Today);
        Assert.Equal((2004, 2014), (formative.FirstYear, formative.LastYear));
        Assert.True(formative.Fit(2007) > formative.Fit(2004));
        Assert.True(formative.Fit(2008) > formative.Fit(2014));

        var before = PlanFor(BirthdayPlaylists.BeforeYourTime, Birthday, Today);
        Assert.Equal((1962, 1972), (before.FirstYear, before.LastYear));
        Assert.Equal(2010, PlanFor(BirthdayPlaylists.ClassOf, Birthday, Today).FirstYear);
    }

    [Fact]
    public void Sound_lists_carry_the_sign_and_year_lists_carry_no_sound()
    {
        var stars = PlanFor(BirthdayPlaylists.Stars, Birthday, Today);
        Assert.False(stars.ByYear);
        Assert.Equal(Zodiac.Of(Birthday).Wants, stars.Recipe.Wants);
        var season = PlanFor(BirthdayPlaylists.Season, Birthday, Today);
        Assert.Equal(Zodiac.Of(Today).Wants, season.Recipe.Wants);
        Assert.Contains("21 December", season.Recipe.Description);
        Assert.Empty(PlanFor(BirthdayPlaylists.BornIn, Birthday, Today).Recipe.Wants);
    }

    [Fact]
    public void In_your_own_season_the_sign_list_says_so_and_there_is_no_second_season_list()
    {
        var plans = BirthdayPlaylists.Plan(new DateOnly(1990, 12, 1), Today);
        Assert.DoesNotContain(plans, p => p.Recipe.Id == BirthdayPlaylists.Season);
        Assert.Contains("your season until 21 December", plans.Single(p => p.Recipe.Id == BirthdayPlaylists.Stars).Recipe.Description);
    }

    [Fact]
    public void The_birthday_list_shows_only_in_the_week_of_your_birthday()
    {
        // 18 December 2026 is a Friday; its week runs Monday 14 to Sunday 20 December.
        Assert.Equal(BirthdayPlaylists.Birthday, BirthdayPlaylists.Plan(new DateOnly(1992, 12, 14), Today)[0].Recipe.Id);
        Assert.Equal(BirthdayPlaylists.Birthday, BirthdayPlaylists.Plan(new DateOnly(1992, 12, 20), Today)[0].Recipe.Id);
        Assert.DoesNotContain(BirthdayPlaylists.Plan(new DateOnly(1992, 12, 21), Today), p => p.Recipe.Id == BirthdayPlaylists.Birthday);
        Assert.DoesNotContain(BirthdayPlaylists.Plan(new DateOnly(1992, 12, 13), Today), p => p.Recipe.Id == BirthdayPlaylists.Birthday);
    }

    [Fact]
    public void A_birthday_week_can_cross_new_year_and_29_February_falls_on_the_28th()
    {
        Assert.True(BirthdayPlaylists.InBirthdayWeek(new DateOnly(1990, 1, 2), new DateOnly(2026, 12, 29)));
        Assert.True(BirthdayPlaylists.InBirthdayWeek(new DateOnly(1990, 12, 29), new DateOnly(2027, 1, 2)));
        Assert.Equal(new DateOnly(2027, 2, 28), BirthdayPlaylists.On(new DateOnly(2000, 2, 29), 2027));
        Assert.Equal(new DateOnly(2028, 2, 29), BirthdayPlaylists.On(new DateOnly(2000, 2, 29), 2028));
    }

    [Fact]
    public void Young_listeners_get_only_the_years_that_have_happened()
    {
        var plans = BirthdayPlaylists.Plan(new DateOnly(2012, 4, 1), Today);
        Assert.DoesNotContain(plans, p => p.Recipe.Id == BirthdayPlaylists.ClassOf);
        var formative = plans.Single(p => p.Recipe.Id == BirthdayPlaylists.Formative);
        Assert.Equal((2024, 2026), (formative.FirstYear, formative.LastYear));
        Assert.Contains("12 to 14", formative.Recipe.Description);
        Assert.DoesNotContain(BirthdayPlaylists.Plan(new DateOnly(2020, 4, 1), Today), p => p.Recipe.Id == BirthdayPlaylists.Formative);
    }

    [Fact]
    public void Widened_lists_say_so()
    {
        var widened = new HashSet<string> { BirthdayPlaylists.BornIn };
        Assert.Equal("Songs from 1991 to 1993, around the year you arrived.", PlanFor(BirthdayPlaylists.BornIn, Birthday, Today, widened).Recipe.Description);
        Assert.Equal("Songs from 2010, the year you turned 18.", PlanFor(BirthdayPlaylists.ClassOf, Birthday, Today, widened).Recipe.Description);
    }

    private static PlaylistCandidate<(string Key, int? Year)> Song(string key, int? year, string? artist = null) =>
        new((key, year), key, artist ?? "Artist " + key, [1f, 0f]);

    [Fact]
    public void Year_pools_leave_out_compilations_and_songs_without_a_year()
    {
        var plan = PlanFor(BirthdayPlaylists.BeforeYourTime, Birthday, Today);
        var library = new[]
        {
            Song("a", 1965), Song("b", 1972), Song("c", 1973), Song("d", null), Song("e", 1966, "Various Artists"),
        };
        var pool = BirthdayPlaylists.YearPool(plan, library, t => t.Year, out var widened);
        Assert.False(widened);
        Assert.Equal(["a", "b"], pool.Select(p => p.Candidate.Key));
    }

    [Fact]
    public void A_thin_single_year_takes_the_years_either_side_at_half_weight()
    {
        var plan = PlanFor(BirthdayPlaylists.BornIn, Birthday, Today);
        var thin = Enumerable.Range(0, 10).Select(i => Song("y" + i, 1992))
            .Concat(Enumerable.Range(0, 20).Select(i => Song("n" + i, 1991 + i % 2 * 2))).ToList();
        var pool = BirthdayPlaylists.YearPool(plan, thin, t => t.Year, out var widened);
        Assert.True(widened);
        Assert.Equal(30, pool.Count);
        Assert.All(pool, p => Assert.Equal(p.Candidate.Key.StartsWith('y') ? 1.0 : 0.5, p.Fit));

        var full = Enumerable.Range(0, 70).Select(i => Song("y" + i, 1992)).Concat(thin.Skip(10)).ToList();
        Assert.Equal(70, BirthdayPlaylists.YearPool(plan, full, t => t.Year, out widened).Count);
        Assert.False(widened);
    }

    [Fact]
    public void Ids_and_log_names_never_carry_the_birthday()
    {
        foreach (var plan in BirthdayPlaylists.Plan(new DateOnly(1992, 12, 16), Today))
        {
            Assert.Contains(plan.Recipe.Id, BirthdayPlaylists.Ids);
            Assert.Equal(plan.Recipe.Id, BirthdayPlaylists.LogName(plan.Recipe));
            Assert.DoesNotContain(plan.Recipe.Id, c => char.IsDigit(c));
            Assert.DoesNotContain(Zodiac.Signs, s => plan.Recipe.Id.Contains(s.Name, StringComparison.OrdinalIgnoreCase));
        }
        Assert.Equal("Feel Good", BirthdayPlaylists.LogName(MadePlaylists.Recipes[0]));
    }

    [Fact]
    public void Shown_birthday_playlists_resolve_from_their_keys_and_sit_on_their_own_rail()
    {
        var recipes = BirthdayPlaylists.Plan(Birthday, Today).Select(p => p.Recipe).ToList();
        try
        {
            BirthdayPlaylists.Use(recipes);
            var key = MadePlaylists.KeyPrefix + BirthdayPlaylists.ClassOf;
            Assert.True(BirthdayPlaylists.IsKey(key));
            Assert.Equal("Class of 2010", MadePlaylists.RecipeOf(key)?.Title);
            Assert.Equal(5, MadePlaylists.Rail(PlaylistShelf.Birthday));
            Assert.False(BirthdayPlaylists.IsKey(MadePlaylists.KeyFor(MadePlaylists.Recipes[0])));
        }
        finally
        {
            BirthdayPlaylists.Use([]);
        }
        Assert.Null(MadePlaylists.RecipeOf(MadePlaylists.KeyPrefix + BirthdayPlaylists.ClassOf));
    }

    [Fact]
    public void The_sign_and_season_lists_know_their_sign_for_the_cover()
    {
        Assert.Equal("Scorpio", BirthdayPlaylists.SignOf(PlanFor(BirthdayPlaylists.Stars, Birthday, Today).Recipe)?.Name);
        Assert.Equal("Sagittarius", BirthdayPlaylists.SignOf(PlanFor(BirthdayPlaylists.Season, Birthday, Today).Recipe)?.Name);
        Assert.Null(BirthdayPlaylists.SignOf(PlanFor(BirthdayPlaylists.Formative, Birthday, Today).Recipe));
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MelodayMusic.sln"))) dir = dir.Parent;
        foreach (var sign in Zodiac.Signs)
            Assert.True(File.Exists(Path.Combine(dir!.FullName, "src", "MelodayMusic.App", "Assets", "Zodiac", sign.Name.ToLowerInvariant() + ".png")), sign.Name);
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
    public void The_store_keeps_only_the_date_and_forgets_it_on_request()
    {
        var secret = new MemorySecret();
        var store = new BirthdayStore(secret);
        var changes = 0;
        store.Changed += (_, _) => changes++;
        Assert.Null(store.Get());

        store.Set(Birthday);
        Assert.Equal("1992-11-05", secret.Value);
        Assert.Equal(Birthday, new BirthdayStore(secret).Get());

        store.Set(Birthday);
        Assert.Equal(1, changes);

        store.Set(DateOnly.FromDateTime(DateTime.Today).AddDays(1));
        store.Set(new DateOnly(1899, 12, 31));
        Assert.Equal(Birthday, store.Get());
        Assert.Equal(1, changes);

        store.Set(null);
        Assert.Null(secret.Value);
        Assert.Null(store.Get());
        Assert.Equal(2, changes);
    }

    [Fact]
    public void An_unreadable_store_means_no_birthday()
    {
        Assert.Null(new BirthdayStore(new MemorySecret { Value = "not a date" }).Get());
        Assert.Null(new BirthdayStore(new MemorySecret { Value = "2999-01-01" }).Get());
    }
}
