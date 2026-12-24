using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;

namespace MelodayMusic.Controls;

/// <summary>
/// Weave: ribbons passing over and under each other like cloth. Each ribbon belongs to one part of the sound, bass in the
/// middle, and swells there first, so every hit travels outwards along the weave.
/// </summary>
internal sealed class WeavePainter : IVisualPainter
{
    private const int Ribbons = 17, PerCrossing = 6;
    private const float Travel = 1.1f, Tilt = -0.32f;

    private readonly BandTrail _sound = new(Ribbons + 1, Travel);
    private double _last = -1;

    public void Draw(CanvasDrawingSession ds, VisualInput v, float w, float h)
    {
        var (p, t) = (v.Palette, v.Time);
        var dt = (float)(_last < 0 ? 1 / 60.0 : Math.Clamp(t - _last, 0.001, 0.1));
        _last = t;
        _sound.Update(v.Sound.Bands, dt);

        ds.FillRectangle(0, 0, w, h, p.Back);
        // Wide enough that the tilted cloth still covers the corners.
        var span = MathF.Abs(w * MathF.Cos(Tilt)) + MathF.Abs(h * MathF.Sin(Tilt));
        var pitch = Math.Max(span, MathF.Abs(w * MathF.Sin(Tilt)) + MathF.Abs(h * MathF.Cos(Tilt))) / (Ribbons - 1);
        var before = ds.Transform;
        ds.Transform = Matrix3x2.CreateRotation(Tilt) * Matrix3x2.CreateTranslation(w / 2, h / 2) * before;
        for (var i = 0; i < Ribbons; i++) Lay(ds, p, i, pitch, across: true, over: false);
        for (var i = 0; i < Ribbons; i++) Lay(ds, p, i, pitch, across: false, over: false);
        for (var i = 0; i < Ribbons; i++) Lay(ds, p, i, pitch, across: true, over: true);
        ds.Transform = before;
    }

    /// <summary>Draws one ribbon end to end, or only the crossings where it comes back over the ones laid after it.</summary>
    private void Lay(CanvasDrawingSession ds, VisualPalette p, int i, float pitch, bool across, bool over)
    {
        const int middle = Ribbons / 2;
        var band = Math.Abs(i - middle) * 2 + (across ? 1 : 0);
        using var shadow = new CanvasPathBuilder(ds);
        using var edge = new CanvasPathBuilder(ds);
        using var body = new CanvasPathBuilder(ds);
        if (over)
        {
            for (var j = 0; j < Ribbons; j++)
                if ((i + j) % 2 == 0)
                {
                    Piece(shadow, j - middle - 0.5f, j - middle + 0.5f, PerCrossing, 0.15f);
                    Piece(edge, j - middle - 0.5f, j - middle + 0.5f, PerCrossing, 0.035f);
                    Piece(body, j - middle - 0.52f, j - middle + 0.52f, PerCrossing, 0);
                }
        }
        else
        {
            Piece(shadow, -middle - 0.5f, middle + 0.5f, Ribbons * PerCrossing, 0.15f);
            Piece(edge, -middle - 0.5f, middle + 0.5f, Ribbons * PerCrossing, 0.035f);
            Piece(body, -middle - 0.5f, middle + 0.5f, Ribbons * PerCrossing, 0);
        }
        using var shade = CanvasGeometry.CreatePath(shadow);
        using var gap = CanvasGeometry.CreatePath(edge);
        using var ribbon = CanvasGeometry.CreatePath(body);
        var level = _sound[band];
        var colour = p.Tone((across ? 2 : 0) + i % 2);
        ds.FillGeometry(shade, VisualPalette.With(p.Back, 0.45));
        ds.FillGeometry(gap, p.Back);
        ds.FillGeometry(ribbon, VisualPalette.Mix(p.Back, VisualPalette.Mix(colour, Microsoft.UI.Colors.White, 0.25 * level), 0.55 + 0.45 * level));

        void Piece(CanvasPathBuilder path, float from, float to, int steps, float margin)
        {
            for (var s = 0; s <= steps; s++) Point(s, 1);
            for (var s = steps; s >= 0; s--) Point(s, -1);
            path.EndFigure(CanvasFigureLoop.Closed);

            void Point(int s, int side)
            {
                var along = from + (to - from) * s / steps;
                var half = (0.2f + 0.27f * _sound.Ago(band, Math.Abs(along) / middle * Travel) + margin) * side;
                var at = (across ? new Vector2(along, i - middle + half) : new Vector2(i - middle + half, along)) * pitch;
                if (s == 0 && side == 1) path.BeginFigure(at);
                else path.AddLine(at);
            }
        }
    }
}
