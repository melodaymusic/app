namespace MelodayMusic.Core.Artwork;

/// <summary>
/// OKLab colour, for blends that keep their lightness and don't go muddy between two colours. Colours come in and go out as
/// sRGB, either packed 0xRRGGBB or as channels from 0 to 1.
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
                ToSrgb(-0.0004196086f * l - 0.2034181869f * m + 1.2076147365f * s));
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

    public static (float R, float G, float B) Channels(uint rgb) =>
        (((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f);

    public static float ToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    public static float ToSrgb(float c) => Math.Clamp(c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f, 0, 1);
}
