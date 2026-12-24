using MelodayMusic.Core.Artwork;

namespace MelodayMusic.Core.Covers;

/// <summary>Adjusts the cover mark within its colour family to maintain contrast against the background.</summary>
public static class CoverContrast
{
    /// <summary>The mark keeps its colour from here up. Scorpio's plum mark on magenta sits at about 1.9 and reads right.</summary>
    public const double MarkFloor = 1.8;

    /// <summary>How far a mark that faded is taken: a step past the floor, so it shows without shouting.</summary>
    public const double MarkTarget = 2.1;

    private const double Step = 0.05;

    /// <summary>
    /// How well <paramref name="ink"/> stands out from <paramref name="behind"/>: the contrast that three quarters of the
    /// pixels reach, so a busy photo is judged by its harder parts and not by its average colour.
    /// </summary>
    public static double Against(uint ink, IReadOnlyList<uint> behind)
    {
        if (behind.Count == 0) return 21;
        if (behind.Count == 1) return DominantColor.Contrast(ink, behind[0]);
        var contrasts = new double[behind.Count];
        for (var i = 0; i < behind.Count; i++) contrasts[i] = DominantColor.Contrast(ink, behind[i]);
        Array.Sort(contrasts);
        return contrasts[(int)(contrasts.Length * 0.25)];
    }

    /// <summary>Keeps an accent above MarkFloor, otherwise selects the smallest family-shade adjustment reaching MarkTarget, or the closest available contrast.</summary>
    public static uint Mark(uint accent, IReadOnlyList<uint> behind)
    {
        accent &= 0xFFFFFF;
        if (Against(accent, behind) >= MarkFloor) return accent;
        var (family, _) = MelodayPalette.NearestShade(accent);
        var lifted = Walk(accent, [family.Lighter, 0xFFFFFF], behind, MarkTarget);
        var deepened = Walk(accent, [family.Darker, 0x000000], behind, MarkTarget);
        return Better(lifted, deepened).Colour;
    }

    /// <summary>The mark over one flat colour, as on a cover whose mark sits on its plain ground.</summary>
    public static uint Mark(uint accent, uint ground) => Mark(accent, [ground & 0xFFFFFF]);

    // Leg 0 stays between the colour and its family's own shade; leg 1 goes on toward white or black.
    private readonly record struct Try(uint Colour, double Contrast, double Change, bool Reached, int Leg = 0);

    // Of two that got there, the one that kept to its own family's shades, then the one that changed less; else the one that
    // came closest.
    private static Try Better(Try a, Try b) =>
        a.Reached && b.Reached ? (a.Leg != b.Leg ? (a.Leg < b.Leg ? a : b) : a.Change <= b.Change ? a : b)
        : a.Reached ? a : b.Reached ? b
        : a.Contrast >= b.Contrast ? a : b;

    // Moves from the start colour through each stop in turn, a small step at a time, until it stands out enough.
    private static Try Walk(uint start, uint[] stops, IReadOnlyList<uint> behind, double target, int from = 1)
    {
        var best = new Try(start, Against(start, behind), 0, false);
        var at = start;
        for (var leg = 0; leg < stops.Length; leg++)
        {
            var stop = stops[leg];
            if (stop == at) continue;
            for (var i = from; i <= (int)Math.Round(1 / Step); i++)
            {
                var colour = Mix(at, stop, i * Step);
                var contrast = Against(colour, behind);
                if (contrast >= target) return new Try(colour, contrast, Distance(start, colour), true, leg);
                if (contrast > best.Contrast) best = new Try(colour, contrast, Distance(start, colour), false, leg);
            }
            at = stop;
            from = 1;
        }
        return best;
    }

    private static double Distance(uint a, uint b)
    {
        double D(int shift) => (double)((a >> shift) & 0xFF) - ((b >> shift) & 0xFF);
        return Math.Sqrt(D(16) * D(16) + D(8) * D(8) + D(0) * D(0));
    }

    public static uint Mix(uint a, uint b, double t) => OkLab.Mix(a, b, t);
}
