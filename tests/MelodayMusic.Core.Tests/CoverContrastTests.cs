using MelodayMusic.Core.Artwork;
using MelodayMusic.Core.Covers;

namespace MelodayMusic.Core.Tests;

public class CoverContrastTests
{
    private static uint Rgb(int r, int g, int b) => (uint)(r << 16 | g << 8 | b);
    private static int R(uint c) => (int)(c >> 16) & 0xFF;
    private static int G(uint c) => (int)(c >> 8) & 0xFF;
    private static int B(uint c) => (int)c & 0xFF;

    [Fact]
    public void Scorpios_plum_mark_on_magenta_already_shows_and_stays()
    {
        var accent = Rgb(135, 55, 105);
        Assert.Equal(accent, CoverContrast.Mark(accent, Rgb(83, 7, 62)));
    }

    [Fact]
    public void Sagittarius_green_mark_is_lifted_a_little_and_stays_green()
    {
        var accent = Rgb(20, 80, 65);
        var ground = Rgb(8, 52, 41);
        var ink = CoverContrast.Mark(accent, ground);
        var contrast = DominantColor.Contrast(ink, ground);
        Assert.True(contrast >= CoverContrast.MarkTarget, $"contrast {contrast:0.00}");
        Assert.True(contrast < 3, $"quiet, not loud: {contrast:0.00}");
        Assert.True(DominantColor.Luminance(ink) > DominantColor.Luminance(accent), "lighter");
        Assert.True(G(ink) > R(ink) && G(ink) > B(ink), "still green");
    }

    [Fact]
    public void A_pale_mark_on_a_light_photo_is_deepened_in_its_own_hue()
    {
        var accent = Rgb(245, 220, 145);
        var photo = new[] { Rgb(225, 215, 200), Rgb(235, 228, 215), Rgb(210, 200, 185), Rgb(240, 236, 230) };
        var ink = CoverContrast.Mark(accent, photo);
        Assert.True(CoverContrast.Against(ink, photo) >= CoverContrast.MarkTarget);
        Assert.True(DominantColor.Luminance(ink) < DominantColor.Luminance(accent), "deeper");
        Assert.True(R(ink) > B(ink), "still a warm ochre, not grey");
    }

    [Fact]
    public void A_busy_photo_is_judged_by_its_harder_parts()
    {
        // Mostly dark, so the average says a pale mark shows; but a pale patch covers a third of it, where the mark vanishes.
        var accent = Rgb(255, 215, 185);
        var behind = Enumerable.Repeat(Rgb(20, 20, 20), 7).Concat(Enumerable.Repeat(Rgb(250, 245, 240), 3)).ToArray();
        Assert.True(CoverContrast.Against(accent, behind) < CoverContrast.MarkFloor);
        Assert.NotEqual(accent, CoverContrast.Mark(accent, behind));
    }

    [Fact]
    public void A_pale_peach_radio_cover_deepens_so_white_text_reads()
    {
        var ground = MelodayPalette.ForWhiteText(Rgb(255, 215, 185));
        Assert.True(DominantColor.Contrast(0xFFFFFF, ground) >= 3, $"white on {ground:x6}");
        Assert.True(R(ground) > B(ground), "still a warm apricot");
    }

    [Fact]
    public void The_radio_photo_is_a_larger_centre_inside_three_thin_separated_rings()
    {
        Assert.Equal(3, PortraitRings.Bands.Count);
        Assert.Equal(PortraitRings.Centre, PortraitRings.Photo);
        Assert.True(PortraitRings.Photo > 255);
        var previous = PortraitRings.Centre;
        foreach (var (outer, inner) in PortraitRings.Bands)
        {
            Assert.True(inner > previous);
            Assert.InRange(outer - inner, 1, 25);
            previous = outer;
        }
        Assert.True(PortraitRings.Bands[^1].Outer < 500, "the outer ring stays inside the cover");
    }

    [Fact]
    public void Radio_rings_prefer_the_light_shade_then_dark_then_base()
    {
        var crimson = MelodayPalette.Families.First(f => f.Name == "Crimson");
        Assert.Equal(crimson.Lighter, PortraitRings.Colour(crimson, crimson.Darker));
        Assert.Equal(crimson.Darker, PortraitRings.Colour(crimson, crimson.Lighter));
        var closeShades = new PaletteFamily("test", 0x888888, 0x101010, 0x777777);
        Assert.Equal(closeShades.Original, PortraitRings.Colour(closeShades, 0x808080));
    }
}
