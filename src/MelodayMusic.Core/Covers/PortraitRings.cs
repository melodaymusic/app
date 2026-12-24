using MelodayMusic.Core.Artwork;

namespace MelodayMusic.Core.Covers;

public static class PortraitRings
{
    public static IReadOnlyList<(double Outer, double Inner)> Bands { get; } =
        Array.AsReadOnly<(double, double)>([(384, 370), (428, 414), (472, 458)]);

    /// <summary>
    /// The artist photo is cropped to the centre circle; the three rings contain only palette colour.
    /// </summary>
    public static double Photo => Centre;

    public const double Centre = 340;

    public static uint Colour(uint ground) => Colour(MelodayPalette.NearestShade(ground).Family, ground);

    public static uint Colour(PaletteFamily family, uint ground)
    {
        if (DominantColor.Contrast(family.Lighter, ground) >= CoverContrast.MarkFloor) return family.Lighter;
        if (DominantColor.Contrast(family.Darker, ground) >= CoverContrast.MarkFloor) return family.Darker;
        return family.Original;
    }
}
