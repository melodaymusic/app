using MelodayMusic.Core.Artwork;
using MelodayMusic.Core.Covers;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Svg;
using Windows.Foundation;

namespace MelodayMusic.Services;

internal static class CoverSymbol
{
    internal const float Width = 120, Left = 70, Top = 70;
    internal const float Height = Width * 226f / 512;

    internal static uint Dominant(CanvasBitmap canvas)
    {
        using var sample = new CanvasRenderTarget(canvas.Device, 96, 96, 96);
        using (var ds = sample.CreateDrawingSession())
            ds.DrawImage(canvas, new Rect(0, 0, 96, 96));
        return DominantColor.Find(sample.GetPixelBytes()) ?? 0x2A2930;
    }

    /// <summary>The colours under an area of the cover, every other pixel, for <see cref="CoverContrast"/>.</summary>
    internal static IReadOnlyList<uint> Pixels(CanvasRenderTarget target, float left, float top, float width, float height)
    {
        var scale = target.SizeInPixels.Width / (float)target.Size.Width;
        int x = Math.Max(0, (int)(left * scale)), y = Math.Max(0, (int)(top * scale));
        int w = Math.Max(1, Math.Min((int)(width * scale), (int)target.SizeInPixels.Width - x));
        int h = Math.Max(1, Math.Min((int)(height * scale), (int)target.SizeInPixels.Height - y));
        var bytes = target.GetPixelBytes(x, y, w, h);
        var pixels = new List<uint>(w * h / 4 + 1);
        for (var row = 0; row < h; row += 2)
            for (var col = 0; col < w; col += 2)
            {
                var i = (row * w + col) * 4;
                pixels.Add((uint)(bytes[i + 2] << 16 | bytes[i + 1] << 8 | bytes[i]));
            }
        return pixels;
    }

    private static uint Average(IReadOnlyList<uint> pixels)
    {
        long r = 0, g = 0, b = 0;
        foreach (var p in pixels) { r += (p >> 16) & 0xFF; g += (p >> 8) & 0xFF; b += p & 0xFF; }
        var n = Math.Max(1, pixels.Count);
        return (uint)((r / n) << 16 | (g / n) << 8 | (b / n));
    }

    /// <summary>
    /// Draws the mark in the cover's accent, moved only as far as it takes to show over what's under it
    /// (<see cref="CoverContrast.Mark(uint, IReadOnlyList{uint})"/>). With no accent it's black or white for the ground.
    /// </summary>
    internal static void Draw(CanvasRenderTarget target, uint? ink = null)
    {
        var under = Pixels(target, Left, Top, Width, Height);
        var colour = ink is { } accent ? CoverContrast.Mark(accent, under) : CoverInk.Symbol(Average(under));
        using var symbol = CanvasSvgDocument.LoadFromXml(target.Device, MelodaySymbol.Xml(colour));
        using var ds = target.CreateDrawingSession();
        ds.DrawSvg(symbol, new Size(Width, Height), Left, Top);
    }
}
