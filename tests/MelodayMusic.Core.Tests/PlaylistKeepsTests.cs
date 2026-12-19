using MelodayMusic.Core.Playlists;

namespace MelodayMusic.Core.Tests;

public class PlaylistKeepsTests
{
    [Fact]
    public void Legacy_preferences_follow_existing_copies_and_do_not_enable_an_unrelated_library()
    {
        var keeps = new HashSet<string> { "stars", "weather", "a|music|rain" };
        Assert.True(PlaylistKeeps.Migrate(keeps, ["a|music|stars", "b|other|stars"], "a|music"));
        Assert.Equal(new[] { "rain", "stars", "weather" }, PlaylistKeeps.InScope(keeps, "a|music").Order());
        Assert.Equal(new[] { "stars" }, PlaylistKeeps.InScope(keeps, "b|other"));
        Assert.Empty(PlaylistKeeps.InScope(keeps, "c|music"));
        Assert.False(PlaylistKeeps.Migrate(keeps, [], "c|music"));
        keeps.Remove("a|music|stars");
        Assert.Contains("stars", PlaylistKeeps.InScope(keeps, "b|other"));
    }
}
