namespace MelodayMusic.Core.Covers;

public static class PortraitRings
{
    public static IReadOnlyList<(double Outer, double Inner, byte Alpha)> Bands { get; } =
        Array.AsReadOnly<(double, double, byte)>([(710, 390, 255), (390, 300, 170), (300, 210, 90), (210, 120, 35)]);

    /// <summary>
    /// The photo's radius on the 1000-unit cover: the largest circle the solid outer band leaves open, so the whole photo shows
    /// inside it rather than being cropped by it.
    /// </summary>
    public static double Photo => Bands[0].Inner;
}
