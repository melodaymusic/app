using MelodayMusic.Core.Artwork;

namespace MelodayMusic.Core.Covers;

public static class CoverEdge
{
    public const double Thickness = 36;
    public const double LeftWidth = Thickness / 2, LeftHeight = 120;
    public const double Baseline = 880;
    public const double LeftTop = Baseline - LeftHeight;

    public static uint Colour(uint background)
    {
        var (family, shade) = MelodayPalette.NearestShade(background);
        return shade == family.Darker ? family.Original
            : shade == family.Lighter ? family.Original : family.Darker;
    }

    /// <summary>
    /// The Meloday mark's colour on an Essentials cover: the cover's bottom-half colour, deepened (or lifted) only as far as it
    /// takes to stand out against <paramref name="behind"/>, the colour under the mark.
    /// </summary>
    public static uint MarkInk(uint bottom, uint behind, double contrast = 2.0)
    {
        bottom &= 0xFFFFFF;
        if (DominantColor.Contrast(bottom, behind) >= contrast) return bottom;
        var toward = DominantColor.Luminance(behind) > 0.4 ? 0x000000u : 0xFFFFFFu;
        var result = bottom;
        for (var t = 0.1; t <= 1.0 && DominantColor.Contrast(result, behind) < contrast; t += 0.1) result = Mix(bottom, toward, t);
        return result;
    }

    private static uint Mix(uint a, uint b, double t)
    {
        uint Channel(int shift) => (uint)Math.Round(((a >> shift) & 0xFF) * (1 - t) + ((b >> shift) & 0xFF) * t);
        return Channel(16) << 16 | Channel(8) << 8 | Channel(0);
    }
}
