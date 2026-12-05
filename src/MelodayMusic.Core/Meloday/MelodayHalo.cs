using MelodayMusic.Core.Artwork;

namespace MelodayMusic.Core.Meloday;

/// <summary>
/// The glow behind Home: the corona of an eclipse whose disc sits out of sight above the top edge, so all that shows is light
/// falling down the window in slow rays. It takes three colours from the Meloday cover of the current part of the day:
/// the sun at the top, the middle ring below it and the cover's sky across the rest.
/// </summary>
/// <remarks>
/// The corona is drawn in log-polar space around the disc, so noise cells stretch into rays. The rays drift outward,
/// the colours turn slowly around the disc and the light sways from side to side. All lengths are in units of the frame's height.
/// </remarks>
public sealed class MelodayHalo
{
    private const int RampSize = 128;
    private const int Angular = 28;
    private const float RadialScale = 1.1f;
    private const float Flares = 0.6f;

    private readonly float[] _ramp;
    private readonly (float R, float G, float B) _sky;

    public MelodayHalo(MelodaySunStyle style)
    {
        Colours = CoverColours(style);
        _ramp = OkLab.Ramp(Colours.Select(OkLab.From).ToArray(), RampSize);
        _sky = OkLab.Channels(style.Background);
    }

    public static MelodayHalo For(string? period) => new(MelodaySun.For(period));

    /// <summary>The glow's three colours, from rim to sky, as RGB.</summary>
    public IReadOnlyList<uint> Colours { get; }

    /// <summary>
    /// Three colours as they appear on the cover: the sun's core, the middle ring and the sky. The rings are see-through and
    /// stacked, so each zone's colour is every ring that covers it laid over the sky in turn.
    /// </summary>
    public static IReadOnlyList<uint> CoverColours(MelodaySunStyle style)
    {
        var rings = style.Rings.OrderByDescending(r => r.Size).ToList();
        uint Zone(int through) => rings.Take(through + 1).Aggregate(style.Background, (under, ring) => Over(ring.Colour, ring.Opacity, under));
        // The middle stop is a ring band that reads as its own colour on the cover; the inner bands sit too close to the sun.
        return [Zone(rings.Count - 1), Zone(Math.Max(0, rings.Count / 2 - 1)), style.Background];
    }

    private static uint Over(uint top, double opacity, uint under)
    {
        uint Channel(int shift) => (uint)Math.Round(((top >> shift) & 0xFF) * opacity + ((under >> shift) & 0xFF) * (1 - opacity)) << shift;
        return Channel(16) | Channel(8) | Channel(0);
    }

    /// <summary>Where the disc sits for a frame of this width-to-height ratio: centre and radius, in frame heights.</summary>
    public static (float X, float Y, float Radius) Disc(float aspect)
    {
        var radius = Math.Max(0.8f * aspect, 1.2f);
        return (aspect / 2, -radius - 0.06f, radius);
    }

    /// <summary>
    /// Fills <paramref name="rgba"/> with premultiplied colour, four floats a cell, row by row from the top.
    /// The light fades out smoothly over the lower part of the frame, reaching nothing at the bottom edge.
    /// </summary>
    public void Render(Span<float> rgba, int columns, int rows, float aspect, double seconds, float strength = 1f)
    {
        var (cx, cy, radius) = Disc(aspect);
        var t = (float)(seconds % 100_000);
        var flow = t * 0.028f;
        var spin = t * MathF.Tau / 95f;
        var sway = 0.35f * MathF.Sin(t * MathF.Tau / 71f);
        var (lightX, lightY) = (MathF.Sin(sway), MathF.Cos(sway));
        var reach = 0.24f * (1 + 0.08f * MathF.Sin(t * MathF.Tau / 11.5f));

        for (var row = 0; row < rows; row++)
        {
            var py = (row + 0.5f) / rows;
            var fade = (1 - Smooth(0.2f, 0.95f, py)) * strength;
            var wash = 0.45f * MathF.Pow(1 - py, 1.6f);
            for (var col = 0; col < columns; col++)
            {
                var i = (row * columns + col) * 4;
                if (fade <= 0)
                {
                    rgba[i] = rgba[i + 1] = rgba[i + 2] = rgba[i + 3] = 0;
                    continue;
                }
                var px = (col + 0.5f) / columns * aspect;
                var dx = px - cx;
                var dy = py - cy;
                var r = MathF.Sqrt(dx * dx + dy * dy);
                var theta = MathF.Atan2(dy, dx);
                var d = r - radius;

                var u = (theta / MathF.Tau + 0.5f) * Angular;
                var v = MathF.Log(r / radius) * RadialScale - flow;
                var fl = Noise(u, v, Angular) + 0.5f * Noise(u * 2, v * 2 + 7.3f, Angular * 2);

                var len = reach * MathF.Max(1 + 1.5f * Flares * fl, 0.15f);
                var outside = MathF.Max(d, 0);
                var radiance = MathF.Exp(-outside / len) + 0.2f * MathF.Exp(-outside / (3.5f * len));

                var facing = 0.5f + 0.5f * (dx * lightX + dy * lightY) / r;
                var arc = 0.65f + 0.35f * facing * facing * facing;

                var turn = 0.5f + 0.5f * MathF.Cos(theta - MathF.PI / 2 - spin + 0.5f * Flares * fl);
                var s = Math.Clamp(0.4f * (1 - turn) + 0.6f * (1 - MathF.Exp(-outside * 2.5f)), 0, 1);
                var k = (int)(s * (RampSize - 1)) * 3;
                var (cr, cg, cb) = (_ramp[k], _ramp[k + 1], _ramp[k + 2]);

                var lum = 0.2126f * cr + 0.7152f * cg + 0.0722f * cb;
                var gain = 1 / (1 + 0.5f * lum * lum);
                var dark = 1 - lum;
                var boost = 1 + 2 * dark * dark * dark;
                var light = radiance * arc * gain * boost * 1.5f;

                // The sky only fills in where the glow is thin; laid over the sun it would wash yellow out to cream.
                var sky = wash * (1 - Math.Min(light, 1));
                var rr = cr * light + _sky.R * sky;
                var gg = cg * light + _sky.G * sky;
                var bb = cb * light + _sky.B * sky;
                // Past full brightness, scale the colour down as a whole rather than clipping each channel, so a yellow sun stays yellow.
                var peak = MathF.Max(rr, MathF.Max(gg, bb));
                var a = Math.Clamp(peak, 0, 1);
                var scale = peak > 1 ? fade / peak : fade;
                rgba[i] = rr * scale;
                rgba[i + 1] = gg * scale;
                rgba[i + 2] = bb * scale;
                rgba[i + 3] = a * fade;
            }
        }
    }

    private static float Smooth(float from, float to, float x)
    {
        var f = Math.Clamp((x - from) / (to - from), 0, 1);
        return f * f * (3 - 2 * f);
    }

    /// <summary>Smooth value noise from -1 to 1 that wraps every <paramref name="period"/> units across, so the rays meet all the way round.</summary>
    private static float Noise(float x, float y, int period)
    {
        var fx0 = MathF.Floor(x);
        var fy0 = MathF.Floor(y);
        var fx = x - fx0;
        var fy = y - fy0;
        var ix = (((int)fx0 % period) + period) % period;
        var ix1 = (ix + 1) % period;
        var iy = (int)fy0;
        var u = fx * fx * (3 - 2 * fx);
        var w = fy * fy * (3 - 2 * fy);
        var top = Hash(ix, iy, period) + (Hash(ix1, iy, period) - Hash(ix, iy, period)) * u;
        var bottom = Hash(ix, iy + 1, period) + (Hash(ix1, iy + 1, period) - Hash(ix, iy + 1, period)) * u;
        return (top + (bottom - top) * w) * 2 - 1;
    }

    private static float Hash(int x, int y, int salt)
    {
        unchecked
        {
            var h = (uint)(x * 374761393 + y * 668265263 + salt * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (float)0x1000000;
        }
    }
}
