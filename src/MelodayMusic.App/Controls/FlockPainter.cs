using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;

namespace MelodayMusic.Controls;

/// <summary>
/// Flock: six flocks wheeling through each other at dusk. Each follows its own part of the sound, flying faster and wider
/// when it's loud, and the beat scatters them before they gather again.
/// </summary>
internal sealed class FlockPainter : IVisualPainter
{
    private const int Flocks = 6, Each = 190, Trail = 9;
    private const float TrailSeconds = 0.035f;

    private readonly BandFollower _sound = new(Flocks);
    private readonly CanvasStrokeStyle _round = new() { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round };
    // Places and speeds are in heights of the picture, measured from its middle.
    private readonly Vector2[] _place = new Vector2[Flocks * Each];
    private readonly Vector2[] _speed = new Vector2[Flocks * Each];
    private readonly Vector2[,] _trail = new Vector2[Flocks * Each, Trail];
    private int _head;
    private float _since;
    private double _last = -1, _hit = -10;
    private float _time;

    public void Draw(CanvasDrawingSession ds, VisualInput v, float w, float h)
    {
        var (p, t) = (v.Palette, v.Time);
        var wide = w / h;
        if (_last < 0)
        {
            for (var i = 0; i < _place.Length; i++)
            {
                _place[i] = new Vector2((VisualNoise.Hash(i, 1) - 0.5f) * wide, VisualNoise.Hash(i, 2) - 0.5f);
                for (var k = 0; k < Trail; k++) _trail[i, k] = _place[i];
            }
            _hit = v.Beat.LastHit;
        }
        var dt = (float)(_last < 0 ? 1 / 60.0 : Math.Clamp(t - _last, 0.001, 0.05));
        _last = t;
        _since += dt;
        var step = _since >= TrailSeconds;
        if (step)
        {
            _since %= TrailSeconds;
            _head = (_head + 1) % Trail;
        }
        _sound.Update(v.Sound.Bands, Flocks, dt);
        var energy = Math.Clamp(v.Sound.Level * 2, 0, 1);
        _time += dt * (0.25f + 0.75f * energy);
        var scatter = v.Beat.LastHit != _hit;
        _hit = v.Beat.LastHit;

        using (var sky = new CanvasLinearGradientBrush(ds, p.Back, VisualPalette.Mix(p.Back, p.Tone(1), 0.3 + 0.2 * energy)) { StartPoint = new(0, 0), EndPoint = new(0, h) })
            ds.FillRectangle(0, 0, w, h, sky);

        var middle = new Vector2(w, h) / 2;
        for (var f = 0; f < Flocks; f++)
        {
            var level = _sound[f];
            var lead = new Vector2(
                0.34f * wide * MathF.Sin(_time * (0.31f + 0.05f * f) + f * 1.9f),
                0.27f * MathF.Sin(_time * (0.43f - 0.03f * f) + f * 2.6f));
            using var path = new CanvasPathBuilder(ds);
            using var tails = new CanvasPathBuilder(ds);
            for (var i = f * Each; i < (f + 1) * Each; i++)
            {
                Fly(i, lead, level, scatter, dt);
                var tip = middle + _place[i] * h;
                if (step) _trail[i, _head] = _place[i];
                path.BeginFigure(tip);
                tails.BeginFigure(tip);
                for (var k = 0; k < Trail - 1; k++)
                {
                    var point = middle + _trail[i, (_head - k + Trail) % Trail] * h;
                    if (k < Trail / 3) path.AddLine(point);
                    tails.AddLine(point);
                }
                path.EndFigure(CanvasFigureLoop.Open);
                tails.EndFigure(CanvasFigureLoop.Open);
            }
            using var wake = CanvasGeometry.CreatePath(tails);
            using var birds = CanvasGeometry.CreatePath(path);
            var at = f / (Flocks - 1f) * 3;
            var from = Math.Min((int)at, 2);
            var colour = VisualPalette.Mix(p.Tone(from), p.Tone(from + 1), at - from);
            ds.DrawGeometry(wake, VisualPalette.With(colour, 0.25 + 0.2 * level), h * 0.0025f);
            ds.DrawGeometry(birds, VisualPalette.With(VisualPalette.Mix(colour, Microsoft.UI.Colors.White, 0.35 * level), 0.6 + 0.4 * level), h * (0.0035f + 0.003f * level), _round);
        }
    }

    private void Fly(int i, Vector2 lead, float level, bool scatter, float dt)
    {
        var (place, speed) = (_place[i], _speed[i]);
        // Each bird keeps its own distance from the lead, so a flock has a body rather than a point.
        var own = (0.03f + 0.19f * MathF.Sqrt(VisualNoise.Hash(i, 5))) * (0.8f + 0.9f * level);
        var to = lead - place;
        var far = Math.Max(0.001f, to.Length());
        var pull = to / far;
        var around = new Vector2(-pull.Y, pull.X) * (i / Each % 2 == 0 ? 1 : -1);
        var wind = VisualNoise.Layered(place.X * 2.4f + _time * 0.3f, place.Y * 2.4f, 70) * MathF.Tau * 1.5f;
        var want = pull * Math.Clamp((far - own) * 5, -1, 1.6f) + around * 0.9f + new Vector2(MathF.Cos(wind), MathF.Sin(wind)) * 0.55f;
        want *= 0.16f + 0.5f * level;
        speed += (want - speed) * (1 - MathF.Exp(-dt / 0.3f));
        if (scatter) speed -= pull * (0.12f + 0.3f * VisualNoise.Hash(i, 6));
        _speed[i] = speed;
        _place[i] = place + speed * dt;
    }
}
