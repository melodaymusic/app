using System.Numerics;
using Microsoft.Graphics.Canvas;

namespace MelodayMusic.Controls;

/// <summary>
/// Billow: soft discs puffing out of the centre in three turning plumes, growing as they go. Loud moments make bigger
/// puffs, so the plumes keep the shape of the last few seconds of the song, and each beat turns them.
/// </summary>
internal sealed class BillowPainter : IVisualPainter
{
    private const int Plumes = 3;
    private const float Every = 0.085f, Life = 4.9f;

    private sealed class Puff(float heading, float size)
    {
        public float Heading { get; } = heading;
        public float Size { get; } = size;
        public float Age { get; set; }
    }

    private readonly Queue<Puff> _puffs = new();
    private readonly BandTrail _sound = new(6, 0.1f);
    private double _last = -1;
    private float _heading, _since, _energy, _bass;

    public void Draw(CanvasDrawingSession ds, VisualInput v, float w, float h)
    {
        var (p, t) = (v.Palette, v.Time);
        if (_last < 0)
            for (var i = 0; i < 90; i++) Blow(0.06f, 0.35f, 0);
        var dt = (float)(_last < 0 ? 1 / 60.0 : Math.Clamp(t - _last, 0.001, 0.1));
        _last = t;
        _sound.Update(v.Sound.Bands, dt);
        _energy += (Math.Clamp(v.Sound.Level * 2, 0, 1) - _energy) * (1 - MathF.Exp(-dt / 0.4f));
        _bass += (v.Sound.Bass - _bass) * (1 - MathF.Exp(-dt / 0.06f));
        Blow(dt, Math.Clamp(0.6f * _sound[0] + 0.3f * _sound[2] + 0.3f * _sound[4], 0, 1), (float)v.Beat.Pulse(t));

        ds.FillRectangle(0, 0, w, h, p.Back);
        var c = new Vector2(w, h) / 2;
        var m = Math.Min(w, h);
        // Oldest first: the far, wide puffs sit behind the small bright ones.
        foreach (var puff in _puffs)
        {
            var along = puff.Age / Life;
            var r = 0.012f * m * MathF.Exp(puff.Age);
            var colour = VisualPalette.Mix(p.Back, p.Along(1 - along * 1.05f), 1 - 0.85 * along * along);
            var alpha = 0.62 * (1 - VisualPainters.Smooth(0.75f, 1, along));
            for (var i = 0; i < Plumes; i++)
            {
                var angle = puff.Heading + i * MathF.Tau / Plumes;
                var at = c + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * r;
                ds.FillCircle(at, r * (0.36f + 0.5f * puff.Size), VisualPalette.With(colour, alpha));
            }
        }
        var core = m * (0.012f + 0.022f * _bass);
        ds.FillCircle(c, core * 1.8f, VisualPalette.With(p.Tone(3), 0.5));
        ds.FillCircle(c, core, VisualPalette.Mix(p.Tone(3), Microsoft.UI.Colors.White, 0.7));
    }

    private void Blow(float dt, float loud, float pulse)
    {
        var speed = 0.55f + 0.6f * _energy + 0.5f * pulse;
        foreach (var puff in _puffs) puff.Age += dt * speed;
        while (_puffs.TryPeek(out var oldest) && oldest.Age > Life) _puffs.Dequeue();
        _heading += dt * (0.45f + 0.9f * _energy + 2.2f * pulse);
        _since += dt;
        if (_since < Every) return;
        _since %= Every;
        _puffs.Enqueue(new Puff(_heading, loud));
    }
}
