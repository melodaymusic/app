namespace MelodayMusic.Core.Artwork;

/// <summary>
/// The Lyric Glow background: the artwork's colours poured together like ink in water. A field of soft noise is folded
/// into itself (domain warping) so the colours curl round each other rather than sitting in blobs, and it creeps along
/// slowly. The colours meet in OKLab, so they blend cleanly instead of going grey. The brightest colour is held back
/// enough for white words to read over it, and the edges sink into the artwork's deepest colour.
/// </summary>
/// <remarks>Worked out on a small grid and scaled up smoothly; every cell is opaque.</remarks>
public sealed class GlowField
{
    private const int RampSize = 128;
    private const float MaxLightness = 0.74f;

    private readonly float[] _ramp;
    private readonly (float R, float G, float B) _deep;

    /// <param name="deep">The darkest colour, which the edges sink into.</param>
    /// <param name="colours">The artwork's colours, in any order; darkest to lightest is worked out here.</param>
    public GlowField(uint deep, IReadOnlyList<uint> colours)
    {
        var stops = colours.Distinct().Select(OkLab.From).OrderBy(c => c.L).Select(Hold).ToList();
        stops.Insert(0, Hold(OkLab.From(deep)));
        _ramp = OkLab.Ramp(stops, RampSize);
        _deep = OkLab.Channels(deep);
    }

    // Lighter colours keep their hue and colourfulness but come down to a lightness white words can sit on.
    private static (float L, float A, float B) Hold((float L, float A, float B) c) => c.L <= MaxLightness ? c : (MaxLightness, c.A, c.B);

    /// <summary>
    /// Fills <paramref name="rgba"/> with opaque sRGB, four floats a cell, row by row from the top.
    /// <paramref name="energy"/> (0–1) is how loud the music is: louder pushes the colours further and brightens them a little.
    /// </summary>
    public void Render(Span<float> rgba, int columns, int rows, float aspect, double seconds, float energy = 0)
    {
        var t = (float)(seconds % 10_000);
        var scale = 0.85f;
        var fold = 1.1f + 0.45f * energy;
        var light = 0.9f + 0.18f * energy;
        for (var row = 0; row < rows; row++)
        {
            var py = (row + 0.5f) / rows;
            var y = py * scale;
            for (var col = 0; col < columns; col++)
            {
                var px = (col + 0.5f) / columns;
                var x = px * aspect * scale;

                var qx = Fbm(x + 0.045f * t, y - 0.03f * t);
                var qy = Fbm(x - 0.035f * t + 5.2f, y + 0.04f * t + 1.3f);
                var rx = Fbm(x + fold * qx + 1.7f + 0.02f * t, y + fold * qy + 9.2f);
                var ry = Fbm(x + fold * qx + 8.3f, y + fold * qy + 2.8f - 0.025f * t);
                var f = Fbm(x + fold * rx, y + fold * ry);

                var s = Smooth(0.22f, 0.78f, f);
                var k = (int)(s * (RampSize - 1)) * 3;

                // The middle stays open; the edges and corners sink into the deep colour.
                var (dx, dy) = ((px - 0.5f) * 2, (py - 0.5f) * 2);
                var edge = 1 - 0.6f * Smooth(0.35f, 1.6f, dx * dx * 0.8f + dy * dy);

                var i = (row * columns + col) * 4;
                rgba[i] = Math.Clamp((_deep.R + (_ramp[k] - _deep.R) * edge) * light, 0, 1);
                rgba[i + 1] = Math.Clamp((_deep.G + (_ramp[k + 1] - _deep.G) * edge) * light, 0, 1);
                rgba[i + 2] = Math.Clamp((_deep.B + (_ramp[k + 2] - _deep.B) * edge) * light, 0, 1);
                rgba[i + 3] = 1;
            }
        }
    }

    private static float Fbm(float x, float y) => 0.7f * Noise(x, y) + 0.3f * Noise(x * 2.1f + 3.1f, y * 2.1f - 1.7f);

    private static float Smooth(float from, float to, float x)
    {
        var f = Math.Clamp((x - from) / (to - from), 0, 1);
        return f * f * (3 - 2 * f);
    }

    /// <summary>Smooth value noise from 0 to 1.</summary>
    private static float Noise(float x, float y)
    {
        var fx0 = MathF.Floor(x);
        var fy0 = MathF.Floor(y);
        var (fx, fy) = (x - fx0, y - fy0);
        var (ix, iy) = ((int)fx0, (int)fy0);
        var u = fx * fx * (3 - 2 * fx);
        var w = fy * fy * (3 - 2 * fy);
        var top = Hash(ix, iy) + (Hash(ix + 1, iy) - Hash(ix, iy)) * u;
        var bottom = Hash(ix, iy + 1) + (Hash(ix + 1, iy + 1) - Hash(ix, iy + 1)) * u;
        return top + (bottom - top) * w;
    }

    private static float Hash(int x, int y)
    {
        unchecked
        {
            var h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (float)0x1000000;
        }
    }
}
