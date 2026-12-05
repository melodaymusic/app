using MelodayMusic.Core.Artwork;
using MelodayMusic.Core.Covers;
using Xunit;

namespace MelodayMusic.Core.Tests;

public class CoverMarkTests
{
    [Fact]
    public void The_mark_takes_the_bottom_colour_when_it_already_stands_out()
    {
        Assert.Equal(0x7F7A5Au, CoverEdge.MarkInk(0x7F7A5A, 0xFFFFFF));
        Assert.Equal(0x1E6B5Cu, CoverEdge.MarkInk(0x1E6B5C, 0xFFFFFF));
    }

    [Fact]
    public void A_pale_bottom_colour_is_deepened_just_enough_to_show_on_white()
    {
        var ink = CoverEdge.MarkInk(0xF2E6C8, 0xFFFFFF);
        Assert.True(DominantColor.Contrast(ink, 0xFFFFFF) >= 2.0);
        Assert.True(DominantColor.Contrast(ink, 0xFFFFFF) < 4.5, "deepened only as far as needed");
    }

    [Fact]
    public void A_dark_bottom_colour_is_lifted_on_a_dark_cover()
    {
        var ink = CoverEdge.MarkInk(0x20242A, 0x101214);
        Assert.True(DominantColor.Contrast(ink, 0x101214) >= 2.0);
    }
}
