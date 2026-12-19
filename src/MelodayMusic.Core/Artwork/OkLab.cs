namespace MelodayMusic.Core.Artwork;

/// <summary>
/// OKLab colour, and its polar form OKLCH (lightness, chroma, hue), for colour maths that matches what the eye sees: blends that
/// don't go muddy between two colours, and lighter or deeper versions of a colour that keep its hue. Colours come in and go out
/// as sRGB, either packed 0xRRGGBB or as channels from 0 to 1. Picking colours out of artwork stays in its own spaces; this is for
/// making new colours from them.
/// </summary>
public static class OkLab
{
    public static (float L, float A, float B) From(uint rgb) => From(Channels(rgb));

    public static (float L, float A, float B) From((float R, float G, float B) srgb)
    {
        var (r, g, b) = (ToLinear(srgb.R), ToLinear(srgb.G), ToLinear(srgb.B));
        var l = MathF.Cbrt(0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * b);
        var m = MathF.Cbrt(0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * b);
        var s = MathF.Cbrt(0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * b);
        return (0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
                1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
                0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
    }

    /// <summary>Back to sRGB channels, each clamped to 0–1.</summary>
    public static (float R, float G, float B) ToRgb((float L, float A, float B) lab)
    {
        var l = lab.L + 0.3963377774f * lab.A + 0.2158037573f * lab.B;
        var m = lab.L - 0.1055613458f * lab.A - 0.0638541728f * lab.B;
        var s = lab.L - 0.0894841775f * lab.A - 1.2914855480f * lab.B;
        (l, m, s) = (l * l * l, m * m * m, s * s * s);
        return (ToSrgb(4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s),
                ToSrgb(-1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s),
                ToSrgb(-0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s));
    }

    public static (float L, float A, float B) Mix((float L, float A, float B) x, (float L, float A, float B) y, float f) =>
        (x.L + (y.L - x.L) * f, x.A + (y.A - x.A) * f, x.B + (y.B - x.B) * f);

    /// <summary>
    /// A smooth ramp through <paramref name="stops"/> in order, as <paramref name="size"/> sRGB colours packed three floats each.
    /// </summary>
    public static float[] Ramp(IReadOnlyList<(float L, float A, float B)> stops, int size)
    {
        var ramp = new float[size * 3];
        for (var i = 0; i < size; i++)
        {
            var at = stops.Count == 1 ? 0 : i / (float)(size - 1) * (stops.Count - 1);
            var k = Math.Min((int)at, Math.Max(0, stops.Count - 2));
            var f = at - k;
            var (r, g, b) = ToRgb(stops.Count == 1 ? stops[0] : Mix(stops[k], stops[k + 1], f));
            ramp[i * 3] = r;
            ramp[i * 3 + 1] = g;
            ramp[i * 3 + 2] = b;
        }
        return ramp;
    }

    /// <summary>A colour as OKLCH: lightness 0–1, chroma from 0 (grey) up to about 0.37, hue in degrees.</summary>
    public static (double L, double C, double H) ToLch(uint rgb)
    {
        var (l, a, b) = From(rgb);
        var c = Math.Sqrt(a * a + b * b);
        var h = c < 1e-5 ? 0 : (Math.Atan2(b, a) * 180 / Math.PI + 360) % 360;
        return (l, c, h);
    }

    /// <summary>
    /// An OKLCH colour as sRGB. A colour the screen can't show keeps its lightness and hue and gives up chroma until it fits,
    /// so it never swings to another hue the way clipping each channel would.
    /// </summary>
    public static uint FromLch(double l, double c, double h)
    {
        l = Math.Clamp(l, 0, 1);
        c = Math.Max(0, c);
        var rad = h * Math.PI / 180;
        (float, float, float) Lab(double chroma) => ((float)l, (float)(chroma * Math.Cos(rad)), (float)(chroma * Math.Sin(rad)));
        if (!InGamut(Lab(c)))
        {
            double low = 0, high = c;
            for (var i = 0; i < 18; i++)
            {
                var mid = (low + high) / 2;
                if (InGamut(Lab(mid))) low = mid; else high = mid;
            }
            c = low;
        }
        return Pack(ToRgb(Lab(c)));
    }

    /// <summary>The same colour at another OKLCH lightness, keeping its hue and as much of its chroma as fits.</summary>
    public static uint WithLightness(uint rgb, double lightness)
    {
        var (_, c, h) = ToLch(rgb);
        return FromLch(lightness, c, h);
    }

    /// <summary>
    /// A blend from <paramref name="a"/> toward <paramref name="b"/>. Between two colours it goes through OKLab, so the middle
    /// stays bright and clean. Toward white, black or a grey (a tint or a shade) it keeps the brightness and vividness a plain
    /// blend gives, which the app's amounts were tuned on, and only holds the colour's hue: blue tints stay blue rather than
    /// turning lilac, and a shaded gold stays gold rather than going olive.
    /// </summary>
    public static uint Mix(uint a, uint b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        a &= 0xFFFFFF;
        b &= 0xFFFFFF;
        if (t <= 0) return a;
        if (t >= 1) return b;
        var x = From(a);
        var y = From(b);
        // Painters call this every frame, so the chroma comes straight from the OKLab values already in hand.
        var ca = MathF.Sqrt(x.A * x.A + x.B * x.B);
        var cb = MathF.Sqrt(y.A * y.A + y.B * y.B);
        if (Math.Min(ca, cb) < 0.02f)
        {
            var colour = ca >= cb ? x : y;
            var (l, c, _) = ToLch(Plain(a, b, t));
            return FromLch(l, c, Math.Atan2(colour.B, colour.A) * 180 / Math.PI);
        }
        var mixed = Mix(x, y, (float)t);
        var cm = Math.Sqrt(mixed.A * mixed.A + mixed.B * mixed.B);
        return FromLch(mixed.L, cm, Math.Atan2(mixed.B, mixed.A) * 180 / Math.PI);
    }

    /// <summary>How far apart two colours look: the straight-line distance in OKLab (about 0.02 is a just-visible step).</summary>
    public static double Distance(uint a, uint b)
    {
        var (x, y) = (From(a), From(b));
        return Math.Sqrt((x.L - y.L) * (x.L - y.L) + (x.A - y.A) * (x.A - y.A) + (x.B - y.B) * (x.B - y.B));
    }

    private static uint Plain(uint a, uint b, double t)
    {
        uint Channel(int shift) => (uint)Math.Round(((a >> shift) & 0xFF) * (1 - t) + ((b >> shift) & 0xFF) * t);
        return Channel(16) << 16 | Channel(8) << 8 | Channel(0);
    }

    private static bool InGamut((float L, float A, float B) lab)
    {
        var l = lab.L + 0.3963377774f * lab.A + 0.2158037573f * lab.B;
        var m = lab.L - 0.1055613458f * lab.A - 0.0638541728f * lab.B;
        var s = lab.L - 0.0894841775f * lab.A - 1.2914855480f * lab.B;
        (l, m, s) = (l * l * l, m * m * m, s * s * s);
        const float e = 0.0005f;
        static bool In(float v) => v >= -e && v <= 1 + e;
        return In(4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s)
            && In(-1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s)
            && In(-0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s);
    }

    public static uint Pack((float R, float G, float B) srgb) =>
        (uint)Math.Round(srgb.R * 255) << 16 | (uint)Math.Round(srgb.G * 255) << 8 | (uint)Math.Round(srgb.B * 255);

    public static (float R, float G, float B) Channels(uint rgb) =>
        (((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f);

    public static float ToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    public static float ToSrgb(float c) => Math.Clamp(c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f, 0, 1);
}
