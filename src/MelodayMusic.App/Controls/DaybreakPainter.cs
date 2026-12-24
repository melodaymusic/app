using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;

namespace MelodayMusic.Controls;

/// <summary>
/// Daybreak: Meloday's sun rises as a song starts, stands highest halfway through and sets as it ends. The hills below
/// each rise with their own part of the sound, highs far away and bass up close, and the stars come out at either end.
/// </summary>
internal sealed class DaybreakPainter : IVisualPainter
{
    private const int Hills = 5, Peaks = 6, Points = 121, Stars = 90;
    private static readonly float[,] Slopes = MakeSlopes();

    private readonly BandFollower _sound = new(Hills * Peaks);
    private readonly float[] _rise = new float[Hills * Peaks];
    private double _last = -1;
    private float _drift, _energy, _bass, _along = -1;

    public void Draw(CanvasDrawingSession ds, VisualInput v, float w, float h)
    {
        var (p, t) = (v.Palette, v.Time);
        var dt = (float)(_last < 0 ? 1 / 60.0 : Math.Clamp(t - _last, 0.001, 0.1));
        _last = t;
        _sound.Update(v.Sound.Bands, Hills * Peaks, dt);
        for (var i = 0; i < _rise.Length; i++)
            _rise[i] += (_sound[i] - _rise[i]) * (1 - MathF.Exp(-dt / (_sound[i] > _rise[i] ? 0.06f : 0.3f)));
        _energy += (Math.Clamp(v.Sound.Level * 2, 0, 1) - _energy) * (1 - MathF.Exp(-dt / 0.6f));
        _bass += (v.Sound.Bass - _bass) * (1 - MathF.Exp(-dt / 0.06f));
        _drift += dt * (0.05f + 0.1f * _energy);

        // Live radio has no length, so its sun stays where it would be in the middle of the morning.
        var target = v.Duration > TimeSpan.Zero ? (float)Math.Clamp(v.Position / v.Duration, 0, 1) : 0.35f;
        _along = _along < 0 ? target : _along + (target - _along) * (1 - MathF.Exp(-dt / 0.4f));
        var day = MathF.Sin(MathF.PI * _along);

        using (var sky = new CanvasLinearGradientBrush(ds, VisualPalette.Mix(p.Back, p.Tone(0), 0.45 * day), VisualPalette.Mix(p.Back, p.Tone(2), 0.35 + 0.4 * day))
               { StartPoint = new(0, 0), EndPoint = new(0, h * 0.75f) })
            ds.FillRectangle(0, 0, w, h, sky);

        var m = Math.Min(w, h);
        for (var i = 0; i < Stars; i++)
        {
            var twinkle = _sound[_rise.Length - 1 - i % 12];
            var alpha = (1 - day) * (0.25f + 0.75f * twinkle) * (0.4f + 0.6f * VisualNoise.Hash(i, 3));
            ds.FillCircle(new(w * VisualNoise.Hash(i, 1), h * 0.55f * VisualNoise.Hash(i, 2)), m * (0.0012f + 0.0018f * VisualNoise.Hash(i, 4)), VisualPalette.With(p.Tone(3), alpha));
        }

        DrawSun(ds, p, new Vector2(w * (0.12f + 0.76f * _along), h * (0.66f - 0.42f * day)), m * 0.095f);
        for (var k = 0; k < Hills; k++) DrawHill(ds, p, k, w, h);
    }

    private void DrawSun(CanvasDrawingSession ds, VisualPalette p, Vector2 at, float radius)
    {
        using (var glow = new CanvasRadialGradientBrush(ds, VisualPalette.With(p.Tone(3), 0.35 + 0.3 * _bass), VisualPalette.With(p.Tone(3), 0))
               { Center = at, RadiusX = radius * 5, RadiusY = radius * 5 })
            ds.FillCircle(at, radius * 5, glow);
        for (var ring = 3; ring >= 0; ring--)
        {
            var size = 1 + ring * (0.34f + 0.22f * _bass);
            var colour = ring == 0 ? VisualPalette.Mix(p.Tone(3), Microsoft.UI.Colors.White, 0.35) : p.Tone(3);
            ds.FillCircle(at, radius * size, VisualPalette.With(colour, ring == 0 ? 1 : 0.34 - 0.08 * ring));
        }
    }

    private void DrawHill(CanvasDrawingSession ds, VisualPalette p, int k, float w, float h)
    {
        var near = k / (float)(Hills - 1);
        var from = (Hills - 1 - k) * Peaks;
        var foot = h * (0.68f + 0.27f * near);
        var height = h * (0.2f + 0.06f * near);
        var speed = _drift * (0.4f + 1.6f * near);

        var ridge = new Vector2[Points];
        var loud = 0f;
        for (var i = 0; i < Peaks; i++) loud += _rise[from + i] / Peaks;
        for (var x = 0; x < Points; x++)
        {
            var along = x / (float)(Points - 1);
            var level = 0f;
            for (var i = 0; i < Peaks; i++) level += _rise[from + i] * Slopes[x, i];
            var land = VisualNoise.Layered(along * (5.5f - 2.5f * near) * w / h * 0.6f + speed + k * 13, k * 5, 40 + k);
            ridge[x] = new(along * w, foot - height * (0.55f * land + level * (0.35f + 0.9f * land)));
        }

        using var body = new CanvasPathBuilder(ds);
        body.BeginFigure(0, h);
        foreach (var point in ridge) body.AddLine(point);
        body.AddLine(w, h);
        body.EndFigure(CanvasFigureLoop.Closed);
        using var hill = CanvasGeometry.CreatePath(body);
        var tone = p.Tone(k switch { 0 => 3, 1 or 2 => 2, 3 => 1, _ => 0 });
        ds.FillGeometry(hill, VisualPalette.Mix(p.Back, tone, 0.62 - 0.44 * near + 0.14 * loud));

        using var edge = new CanvasPathBuilder(ds);
        edge.BeginFigure(ridge[0]);
        for (var x = 1; x < Points; x++) edge.AddLine(ridge[x]);
        edge.EndFigure(CanvasFigureLoop.Open);
        using var crest = CanvasGeometry.CreatePath(edge);
        ds.DrawGeometry(crest, VisualPalette.With(VisualPalette.Mix(tone, p.Tone(3), 0.5), 0.15 + 0.7 * loud), Math.Max(1.2f, h * 0.003f));
    }

    /// <summary>How much each of a hill's peaks counts at each point along it, so they blend without corners.</summary>
    private static float[,] MakeSlopes()
    {
        var slopes = new float[Points, Peaks];
        for (var x = 0; x < Points; x++)
        for (var i = 0; i < Peaks; i++)
        {
            var away = (x / (float)(Points - 1) - (i + 0.5f) / Peaks) * Peaks;
            slopes[x, i] = MathF.Exp(-away * away * 1.6f);
        }
        return slopes;
    }
}
