using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Windows.UI;

namespace MelodayMusic.Controls;

/// <summary>
/// Contour: a map of a landscape the music is making. Each part of the sound pushes up its own summit, drawn as rings of
/// height lines that crowd together as it climbs, and the beat sends a swell out across the land.
/// </summary>
internal sealed class ContourPainter : IVisualPainter
{
    private const int Summits = 8, Heights = 20;
    private const float Step = 0.075f, Lowest = 0.14f;

    private readonly BandFollower _sound = new(Summits);
    private readonly float[] _height = new float[Summits];
    private readonly Vector2[] _summit = new Vector2[Summits];
    private float[] _land = [];
    private double _last = -1;
    private float _drift;

    public void Draw(CanvasDrawingSession ds, VisualInput v, float w, float h)
    {
        var (p, t) = (v.Palette, v.Time);
        var dt = (float)(_last < 0 ? 1 / 60.0 : Math.Clamp(t - _last, 0.001, 0.1));
        _last = t;
        _sound.Update(v.Sound.Bands, Summits, dt);
        _drift += dt * (0.035f + 0.08f * Math.Clamp(v.Sound.Level * 2, 0, 1));

        var m = Math.Min(w, h);
        ds.FillRectangle(0, 0, w, h, p.Back);
        for (var i = 0; i < Summits; i++)
        {
            _height[i] += (_sound[i] - _height[i]) * (1 - MathF.Exp(-dt / (_sound[i] > _height[i] ? 0.05f : 0.35f)));
            // Every other summit takes the upper half, so they spread over the picture instead of lining up.
            var x = (i + 0.5f) / Summits + 0.16f * (VisualNoise.At(_drift * 1.3f, i, 60) - 0.5f);
            var y = (i % 2 == 0 ? 0.33f : 0.68f) + 0.34f * (VisualNoise.At(_drift * 1.1f, i, 61) - 0.5f);
            _summit[i] = new(x * w, y * h);
            var reach = m * (0.3f + 0.2f * _height[i]);
            using var glow = new CanvasRadialGradientBrush(ds, VisualPalette.With(Shade(p, i / (float)(Summits - 1)), 0.08 + 0.42 * _height[i]), VisualPalette.With(p.Main, 0))
                { Center = _summit[i], RadiusX = reach, RadiusY = reach };
            ds.FillCircle(_summit[i], reach, glow);
        }

        var cell = Math.Max(6, MathF.Sqrt(w * h / 5200));
        var (cols, rows) = ((int)(w / cell) + 2, (int)(h / cell) + 2);
        Raise(cols, rows, cell, m, (float)Math.Min(4, t - v.Beat.LastHit));

        var paths = new CanvasPathBuilder[Heights];
        for (var i = 0; i < Heights; i++) paths[i] = new CanvasPathBuilder(ds);
        Trace(paths, cols, rows, cell);
        for (var i = 0; i < Heights; i++)
        {
            using var line = CanvasGeometry.CreatePath(paths[i]);
            paths[i].Dispose();
            var up = i / (float)(Heights - 1);
            var main = i % 4 == 0;
            ds.DrawGeometry(line, VisualPalette.With(Shade(p, Math.Min(1, up * 1.5f)), (main ? 0.8 : 0.5) + 0.2 * up), m * (main ? 0.0038f : 0.002f));
        }
    }

    private void Raise(int cols, int rows, float cell, float m, float sinceBeat)
    {
        if (_land.Length < cols * rows) _land = new float[cols * rows];
        var wide = m * 0.44f;
        var front = sinceBeat * m * 1.5f;
        var swell = 0.13f * MathF.Exp(-sinceBeat / 0.35f);
        for (var y = 0; y < rows; y++)
        for (var x = 0; x < cols; x++)
        {
            var at = new Vector2(x, y) * cell;
            var land = 0.62f * VisualNoise.Layered(at.X / m * 2.6f + _drift, at.Y / m * 2.6f - _drift * 0.6f, 50);
            for (var i = 0; i < Summits; i++)
            {
                var near = 1 - Vector2.DistanceSquared(at, _summit[i]) / (wide * wide);
                if (near > 0) land += near * near * near * _height[i];
            }
            var ring = (Vector2.Distance(at, _summit[0]) - front) / (m * 0.09f);
            _land[y * cols + x] = land + swell * MathF.Exp(-ring * ring);
        }
    }

    /// <summary>Draws the height lines: a short piece through each cell for every height the land crosses there.</summary>
    private void Trace(CanvasPathBuilder[] paths, int cols, int rows, float cell)
    {
        Span<Vector2> cross = stackalloc Vector2[4];
        for (var y = 0; y < rows - 1; y++)
        for (var x = 0; x < cols - 1; x++)
        {
            var (a, b) = (_land[y * cols + x], _land[y * cols + x + 1]);
            var (c, d) = (_land[(y + 1) * cols + x + 1], _land[(y + 1) * cols + x]);
            var first = Math.Max(0, (int)MathF.Ceiling((Math.Min(Math.Min(a, b), Math.Min(c, d)) - Lowest) / Step));
            var last = Math.Min(Heights - 1, (int)MathF.Floor((Math.Max(Math.Max(a, b), Math.Max(c, d)) - Lowest) / Step));
            for (var i = first; i <= last; i++)
            {
                var level = Lowest + i * Step;
                var count = 0;
                if (a > level != b > level) cross[count++] = new(x + (level - a) / (b - a), y);
                if (b > level != c > level) cross[count++] = new(x + 1, y + (level - b) / (c - b));
                if (c > level != d > level) cross[count++] = new(x + (level - d) / (c - d), y + 1);
                if (d > level != a > level) cross[count++] = new(x, y + (level - a) / (d - a));
                for (var k = 0; k + 1 < count; k += 2)
                {
                    paths[i].BeginFigure(cross[k] * cell);
                    paths[i].AddLine(cross[k + 1] * cell);
                    paths[i].EndFigure(CanvasFigureLoop.Open);
                }
            }
        }
    }

    private static Color Shade(VisualPalette p, float at)
    {
        var i = Math.Min((int)(at * 3), 2);
        return VisualPalette.Mix(p.Tone(i), p.Tone(i + 1), at * 3 - i);
    }
}
