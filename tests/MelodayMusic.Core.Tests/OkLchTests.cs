using MelodayMusic.Core.Artwork;

namespace MelodayMusic.Core.Tests;

public class OkLchTests
{
    private static double HueGap(uint a, uint b)
    {
        var gap = Math.Abs(OkLab.ToLch(a).H - OkLab.ToLch(b).H) % 360;
        return gap > 180 ? 360 - gap : gap;
    }

    [Theory]
    [InlineData(0xFFC800u)]
    [InlineData(0x1E5ADCu)]
    [InlineData(0xDC143Cu)]
    [InlineData(0x2DC8AAu)]
    public void Round_trips_through_oklch(uint rgb)
    {
        var (l, c, h) = OkLab.ToLch(rgb);
        var back = OkLab.FromLch(l, c, h);
        Assert.True(OkLab.Distance(rgb, back) < 0.005, $"{rgb:x6} came back as {back:x6}");
    }

    [Fact]
    public void A_deeper_yellow_stays_yellow_rather_than_going_green()
    {
        var gold = 0xFFC800u;
        var deep = OkLab.WithLightness(gold, 0.45);
        Assert.True(HueGap(gold, deep) < 3, $"{deep:x6}");
        Assert.True(OkLab.ToLch(deep).L < OkLab.ToLch(gold).L);
    }

    [Fact]
    public void Out_of_range_colours_give_up_chroma_not_hue()
    {
        var cobalt = 0x1E5ADCu;
        var (_, c, h) = OkLab.ToLch(cobalt);
        var pale = OkLab.FromLch(0.95, c, h);
        Assert.True(HueGap(cobalt, pale) < 4, $"{pale:x6}");
        Assert.True(Math.Abs(OkLab.ToLch(pale).L - 0.95) < 0.01);
    }

    [Fact]
    public void A_blue_tint_stays_blue_and_keeps_the_plain_blends_brightness()
    {
        var blue = 0x1E5ADCu;
        var tint = OkLab.Mix(blue, 0xFFFFFF, 0.5);
        Assert.True(HueGap(blue, tint) < 3, $"{tint:x6}");
        // A plain half-and-half blend of these is 0x8EADEE; the tint is as light as that.
        Assert.True(Math.Abs(OkLab.ToLch(tint).L - OkLab.ToLch(0x8FADEEu).L) < 0.01);
    }

    [Fact]
    public void A_blend_between_two_colours_stays_bright_in_the_middle()
    {
        uint red = 0xDC143C, teal = 0x2DC8AA;
        var mid = OkLab.Mix(red, teal, 0.5);
        var plain = 0x846E73u; // the sRGB average, a muddy grey-mauve
        var (lr, lt) = (OkLab.ToLch(red).L, OkLab.ToLch(teal).L);
        Assert.True(OkLab.ToLch(mid).L >= Math.Min(lr, lt), $"{mid:x6}");
        Assert.True(OkLab.ToLch(mid).L > OkLab.ToLch(plain).L);
    }

    [Fact]
    public void Ends_of_a_blend_are_the_colours_themselves()
    {
        Assert.Equal(0x123456u, OkLab.Mix(0x123456, 0xABCDEF, 0));
        Assert.Equal(0xABCDEFu, OkLab.Mix(0x123456, 0xABCDEF, 1));
    }
}
