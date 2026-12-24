using MelodayMusic.Core.Caching;

namespace MelodayMusic.Core.Tests;

public class CacheFileTests
{
    [Theory]
    [InlineData("12345")]
    [InlineData("a/b")]
    [InlineData("C:other")]
    [InlineData("")]
    public void Any_id_makes_a_plain_file_name(string id)
    {
        var name = CacheFile.Name("server", id);
        Assert.Equal(32, name.Length);
        Assert.All(name, c => Assert.True(char.IsAsciiHexDigitLower(c) || char.IsAsciiDigit(c)));
        Assert.Equal(name, CacheFile.Name("server", id));
    }

    [Fact]
    public void The_same_id_on_two_servers_is_kept_apart()
    {
        Assert.NotEqual(CacheFile.Name("a", "1"), CacheFile.Name("b", "1"));
        Assert.NotEqual(CacheFile.Name("a1", "2"), CacheFile.Name("a", "12"));
        Assert.NotEqual(CacheFile.Name(null, "1"), CacheFile.Name("a", "1"));
    }
}
