using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;

namespace MelodayMusic.Controls;

/// <summary>
/// Strings: string art round a ring. Every peg is tied to one further round, and as that distance drifts the strings fold
/// into petals and back. The bass bows them inwards, and each colour lights with its own part of the sound.
/// </summary>
internal sealed class StringsPainter : IVisualPainter
{
    private const int Pegs = 288, Colours = 6;

    private readonly BandTrail _sound = new(Colours, 0.1f);
    private double _last = -1;
    private float _reach = 0.35f, _spin, _bow;

    public void Draw(CanvasDrawingSession ds, VisualInput v, float w, float h)
    {
        var (p, t) = (v.Palette, v.Time);
        var dt = (float)(_last < 0 ? 1 / 60.0 : Math.Clamp(t - _last, 0.001, 0.1));
        _last = t;
        _sound.Update(v.Sound.Bands, dt);
        var energy = Math.Clamp(v.Sound.Level * 2, 0, 1);
        _reach += dt * (0.02f + 0.07f * energy);
        _spin += dt * (0.02f + 0.05f * energy);
        _bow += (v.Sound.Bass - _bow) * (1 - MathF.Exp(-dt / 0.08f));

        var c = new Vector2(w, h) / 2;
        var tall = Math.Min(w, h) * 0.47f;
        var wide = Math.Min(w * 0.47f, tall * 1.2f);
        // From two petals to seven and back again.
        var times = 4.5f - 2.5f * MathF.Cos(_reach);
        for (var k = 0; k < Colours; k++)
        {
            var level = _sound[k];
            using var path = new CanvasPathBuilder(ds);
            for (var i = 0; i < Pegs; i++)
            {
                // Bass at the right, highs at the left, the same above and below.
                if (Math.Min(i, Pegs - 1 - i) * 2 * Colours / Pegs != k) continue;
                var from = i * MathF.Tau / Pegs;
                var (a, b) = (Peg(from), Peg(from * times));
                path.BeginFigure(c + a);
                path.AddQuadraticBezier(c + (a + b) / 2 * (1 - 0.45f * _bow - 0.35f * level), c + b);
                path.EndFigure(CanvasFigureLoop.Open);
            }
            using var strings = CanvasGeometry.CreatePath(path);
            var colour = VisualPalette.Mix(p.Along(k / (Colours - 1f)), Microsoft.UI.Colors.White, 0.3 * level);
            ds.DrawGeometry(strings, VisualPalette.With(colour, 0.05 + 0.2 * level), tall * 0.014f);
            ds.DrawGeometry(strings, VisualPalette.With(colour, 0.35 + 0.65 * level), Math.Max(1, tall * (0.0026f + 0.0022f * level)));
        }

        Vector2 Peg(float angle) => new(MathF.Cos(angle + _spin) * wide, MathF.Sin(angle + _spin) * tall);
    }
}
