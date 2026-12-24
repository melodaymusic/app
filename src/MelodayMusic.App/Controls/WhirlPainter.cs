using System.Numerics;
using Microsoft.Graphics.Canvas;

namespace MelodayMusic.Controls;

/// <summary>
/// Whirl: nested discs streaming out of the centre along curling arms. Each arm has its own part of the sound, and its
/// discs swell as the sound runs outwards; the arms curl tighter with the bass.
/// </summary>
internal sealed class WhirlPainter : IVisualPainter
{
    private const int Arms = 10, Bands = Arms / 2 + 1, Discs = 23;
    private const float Growth = 1.215f, Travel = 1.3f;

    private readonly BandTrail _sound = new(Bands, Travel);
    private double _last = -1;
    private float _flow, _spin, _curl, _energy;

    public void Draw(CanvasDrawingSession ds, VisualInput v, float w, float h)
    {
        var (p, t) = (v.Palette, v.Time);
        var dt = (float)(_last < 0 ? 1 / 60.0 : Math.Clamp(t - _last, 0.001, 0.1));
        _last = t;
        _sound.Update(v.Sound.Bands, dt);
        _energy += (Math.Clamp(v.Sound.Level * 2, 0, 1) - _energy) * (1 - MathF.Exp(-dt / 0.5f));
        _curl += (v.Sound.Bass - _curl) * (1 - MathF.Exp(-dt / 0.25f));
        _flow = (_flow + dt * (0.5f + 1.6f * _energy + 2.5f * (float)v.Beat.Pulse(t))) % 1;
        _spin += dt * (0.08f + 0.16f * _energy);

        ds.FillRectangle(0, 0, w, h, p.Back);
        var c = new Vector2(w, h) / 2;
        var m = Math.Min(w, h);
        var curl = 0.85f + 0.45f * MathF.Sin((float)t * 0.11f) + 0.4f * _curl;
        for (var n = 0; n < Discs; n++)
        {
            var out1 = (n + _flow) / Discs;
            var r = 0.014f * MathF.Pow(Growth, n + _flow);
            var colour = p.Along(1 - out1);
            for (var arm = 0; arm < Arms; arm++)
            {
                var band = arm <= Arms / 2 ? arm : Arms - arm;
                var level = _sound.Ago(band, out1 * Travel);
                var angle = arm * MathF.Tau / Arms + _spin + curl * MathF.Log(r);
                var at = c + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * r * m;
                var size = r * m * (0.075f + 0.17f * level);
                if (at.X < -size || at.Y < -size || at.X > w + size || at.Y > h + size) continue;
                ds.FillCircle(at, size, VisualPalette.Mix(p.Back, colour, 0.5 + 0.5 * level));
                ds.FillCircle(at, size * 0.66f, VisualPalette.Mix(colour, p.Tone(3), 0.25 + 0.5 * level));
                ds.FillCircle(at, size * 0.6f * level, VisualPalette.Mix(p.Tone(3), Microsoft.UI.Colors.White, 0.6));
            }
        }
    }
}
