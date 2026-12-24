using MelodayMusic.Core.Models;
using MelodayMusic.Core.Radio;
using MelodayMusic.Core.Search;

namespace MelodayMusic.Core.Tests;

public class SearchMatchTests
{
    [Theory]
    [InlineData("acerbic")]
    [InlineData("Acerbic Radio")]
    [InlineData("ACERBIC")]
    [InlineData("  acerbic  ")]
    [InlineData("acérbic")]
    public void A_mood_radio_station_is_searchable_by_its_name(string query)
    {
        var tags = Enumerable.Range(0, 200).Select(i => new TagItem
        { RatingKey = i.ToString(), Title = i == 199 ? "Acerbic" : "Mood " + i, TagKind = TagKind.Mood, FilterValue = i.ToString(), Count = 200 - i });
        var stations = StationDirectoryItems.FromTags(StationKind.Mood, tags);
        var result = SearchMatch.Rank(stations, query);
        var station = Assert.Single(result);
        Assert.Equal("Acerbic Radio", station.Title);
        Assert.Equal("199", station.Tag);
        Assert.True(station.IsLocal);
    }

    [Fact]
    public void Exact_names_come_before_prefixes_and_partial_matches()
    {
        Playlist P(string key, string title) => new() { RatingKey = key, Title = title };
        var ranked = SearchMatch.Rank([P("a", "A Little Chill"), P("b", "Chill Songs"), P("c", "Chill"), P("c", "Chill")], "chill");
        Assert.Equal(["c", "b", "a"], ranked.Select(p => p.RatingKey));
    }

    [Fact]
    public void Generated_playlists_mixes_and_live_stations_are_searchable()
    {
        MediaItem[] items = [new Playlist { RatingKey = "made:1", Title = "Peaceful Piano" },
            new BuiltMix { RatingKey = "mix:1", Title = "Discovery Mix" }, StationBrand.For(StationKind.Chill)!.ToStation()];
        Assert.Equal("made:1", Assert.Single(SearchMatch.Rank(items, "piano peaceful")).RatingKey);
        Assert.Equal("mix:1", Assert.Single(SearchMatch.Rank(items, "discovery")).RatingKey);
        Assert.IsType<Station>(Assert.Single(SearchMatch.Rank(items, "chill")));
        Assert.Empty(SearchMatch.Rank(items, "no match"));
        Assert.Empty(SearchMatch.Rank(items, "  "));
    }

    [Fact]
    public void Genre_style_and_decade_station_names_also_match()
    {
        Station S(StationKind kind, string name) => new() { RatingKey = kind.ToString(), Title = name + " Radio", StationKind = kind };
        Station[] stations = [S(StationKind.Genre, "R&B"), S(StationKind.Style, "Dream Pop"), S(StationKind.Decade, "1990s")];
        Assert.Equal(StationKind.Genre, Assert.Single(SearchMatch.Rank(stations, "R&B")).StationKind);
        Assert.Equal(StationKind.Style, Assert.Single(SearchMatch.Rank(stations, "dream")).StationKind);
        Assert.Equal(StationKind.Decade, Assert.Single(SearchMatch.Rank(stations, "1990")).StationKind);
    }
}
