using MelodayMusic.Core.Audio;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Playlists;

namespace MelodayMusic.Core.Tests;

public class GrowingUpTests
{
    private static readonly DateOnly Today = new(2026, 12, 24);

    private static List<BirthdayPlan> PlanFor(int born) => GrowingUp.Plan(new DateOnly(born, 6, 1), Today).ToList();

    [Theory]
    [InlineData(1940, "Old School Party")]
    [InlineData(1964, "Boomer Party")]
    [InlineData(1965, "Gen X Party")]
    [InlineData(1981, "Millennial Party")]
    [InlineData(1996, "Millennial Party")]
    [InlineData(1997, "Gen Z Party")]
    [InlineData(2013, "Gen Alpha Party")]
    public void The_party_list_is_named_after_your_generation(int born, string title) =>
        Assert.Equal(title, PlanFor(born).Single(p => p.Recipe.Id == GrowingUp.Party).Recipe.Title);

    [Fact]
    public void Someone_born_in_1991_gets_a_party_from_the_2000s()
    {
        var party = PlanFor(1991).Single(p => p.Recipe.Id == GrowingUp.Party);
        Assert.Equal((2000, 2013), (party.FirstYear, party.LastYear));
        Assert.True(party.BySound);
        Assert.Equal("Party songs from 2000 to 2013, when you were 9 to 22.", party.Recipe.Description);
    }

    [Fact]
    public void Lists_about_an_age_wait_until_you_reach_it_and_never_run_past_today()
    {
        var child = PlanFor(2014);
        Assert.DoesNotContain(child, p => p.Recipe.Id is "first-car" or "nights-out" or "wedding-season" or GrowingUp.Summer or GrowingUp.StillGotIt);
        for (var born = 1920; born <= Today.Year; born++)
            Assert.All(PlanFor(born), p => Assert.True(p.FirstYear <= p.LastYear && p.LastYear <= Today.Year, $"{p.Recipe.Id} for {born}"));
        Assert.Equal("Love songs from 2026, when you were 12.", child.Single(p => p.Recipe.Id == "first-crush").Recipe.Description);
    }

    [Fact]
    public void Every_list_belongs_to_the_birthday_so_removing_it_removes_them()
    {
        var plans = PlanFor(1985);
        Assert.Equal(GrowingUp.Ids.Order(), plans.Select(p => p.Recipe.Id).Order());
        Assert.All(plans, p => Assert.True(BirthdayPlaylists.IsId(p.Recipe.Id) && BirthdayPlaylists.Is(p.Recipe)));
    }

    [Fact]
    public void The_engine_knows_every_word_the_lists_ask_for()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MelodayMusic.sln"))) dir = dir.Parent;
        var vocabulary = SoundVocabulary.Load(Path.Combine(dir!.FullName, "src", "MelodayMusic.App", "Assets", "Engine", "descriptors.json"));
        foreach (var plan in PlanFor(1985))
        {
            Assert.All(plan.Recipe.Wants, w => Assert.NotNull(vocabulary.Find(w.Word)));
            Assert.All(plan.Recipe.Avoid, w => Assert.NotNull(vocabulary.Find(w)));
        }
    }

    [Theory]
    [InlineData("Is This It", "Last Nite", 2001)]
    [InlineData("Deluxe", "Song", 2001)]
    [InlineData("The Lively Ones", "Alive", 2001)]
    [InlineData("Greatest Hits", "Song", null)]
    [InlineData("The Very Best of Somebody", "Song", null)]
    [InlineData("Rumours (Remastered)", "Song", null)]
    [InlineData("Album", "Song (2011 Remaster)", null)]
    [InlineData("Album", "Song (Live at Wembley)", null)]
    [InlineData("Live at Leeds", "Song", null)]
    public void Best_ofs_remasters_and_live_albums_have_no_reliable_year(string album, string title, int? year) =>
        Assert.Equal(year, ReleaseYears.Of(new Track { RatingKey = "1", Title = title, AlbumTitle = album, Year = 2001 }));
}
