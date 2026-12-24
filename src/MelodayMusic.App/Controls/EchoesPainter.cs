using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;

namespace MelodayMusic.Controls;

/// <summary>
/// Echoes: the sound as one smooth, bright line, low notes on the left and high on the right. Earlier moments drift away
/// behind it, smaller and fainter, so a hit can be seen leaving.
/// </summary>
internal sealed class EchoesPainter : IVisualPainter
{
    private const int Bands = 22, Lines = 30;
    private const float Apart = 0.055f;

    private readonly BandTrail _sound = new(Bands, Lines * Apart);
    private readonly CanvasStrokeStyle _round = new() { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round, LineJoin = CanvasLineJoin.Round };
    private double _last = -1;

    public void Draw(CanvasDrawingSession ds, VisualInput v, float w, float h)
    {
        var (p, t) = (v.Palette, v.Time);
        var dt = (float)(_last < 0 ? 1 / 60.0 : Math.Clamp(t - _last, 0.001, 0.1));
        _last = t;
        _sound.Update(v.Sound.Bands, dt);

        ds.FillRectangle(0, 0, w, h, p.Back);
        var points = new Vector2[Bands + 2];
        for (var line = Lines - 1; line >= 0; line--)
        {
            var away = line / (Lines - 1f);
            var near = 1 / (1 + 1.5f * away);
            var y = h * (0.12f + 0.58f * (near - 0.4f) / 0.6f);
            for (var i = 0; i < points.Length; i++)
            {
                var along = i / (points.Length - 1f);
                var level = i == 0 || i == points.Length - 1 ? 0 : MathF.Pow(_sound.Ago(i - 1, line * Apart), 1.8f);
                // Neighbours swing opposite ways, so the line reads as a wave rather than a row of bumps.
                var swing = (i % 2 == 0 ? 0.62f : -1) * level * h * 0.55f;
                points[i] = new(w / 2 + (along - 0.5f) * w * 1.04f * (0.45f + 0.55f * near), y + swing * near);
            }
            using var path = new CanvasPathBuilder(ds);
            path.BeginFigure(points[0]);
            for (var i = 1; i < points.Length; i++)
            {
                var bend = new Vector2((points[i].X - points[i - 1].X) * 0.45f, 0);
                path.AddCubicBezier(points[i - 1] + bend, points[i] - bend, points[i]);
            }
            path.EndFigure(CanvasFigureLoop.Open);
            using var wave = CanvasGeometry.CreatePath(path);
            var colour = p.Along(1 - away);
            if (line > 0)
            {
                ds.DrawGeometry(wave, VisualPalette.With(colour, 0.75 * (1 - away) + 0.08), Math.Max(1, h * 0.0035f * near), _round);
                continue;
            }
            ds.DrawGeometry(wave, VisualPalette.With(colour, 0.12), h * 0.05f, _round);
            ds.DrawGeometry(wave, VisualPalette.With(colour, 0.3), h * 0.022f, _round);
            ds.DrawGeometry(wave, VisualPalette.Mix(colour, Microsoft.UI.Colors.White, 0.7), h * 0.0075f, _round);
        }
    }
}
