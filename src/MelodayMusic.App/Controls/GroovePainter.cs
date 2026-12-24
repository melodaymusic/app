using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;

namespace MelodayMusic.Controls;

/// <summary>
/// Groove: a record that cuts itself as the song plays. Each moment leaves a mark in the spiral, longer for louder and
/// lighter for brighter sounds, so a finished song has a disc of its own. The marks already cut keep moving, each turn
/// with its own part of the sound.
/// </summary>
internal sealed class GroovePainter : IVisualPainter
{
    private const int Marks = 1300, Turns = 8, Shades = 6, Fresh = 14;
    private const float Outer = 0.455f, Inner = 0.17f;

    private sealed class Disc(string song)
    {
        public string Song { get; } = song;
        public float[] Loud { get; } = new float[Marks];
        public byte[] Shade { get; } = new byte[Marks];
    }

    // The view drops its painter on pause and in full screen; the disc has to outlive it.
    private static Disc? s_disc;

    private readonly CanvasStrokeStyle _round = new() { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round };
    private readonly BandFollower _sound = new(Turns);
    private double _last = -1;
    private float _peak = 0.2f, _bass;
    private int _cut = -1;

    public void Draw(CanvasDrawingSession ds, VisualInput v, float w, float h)
    {
        var (p, t) = (v.Palette, v.Time);
        var dt = (float)(_last < 0 ? 1 / 60.0 : Math.Clamp(t - _last, 0.001, 0.1));
        _last = t;
        _sound.Update(v.Sound.Bands, Turns, dt);
        _bass += (v.Sound.Bass - _bass) * (1 - MathF.Exp(-dt / 0.05f));
        var pulse = (float)v.Beat.Pulse(t);

        // Live radio has no length, so it gets a new side every four minutes.
        var length = v.Duration > TimeSpan.Zero ? v.Duration : TimeSpan.FromMinutes(4);
        var at = (float)(v.Position / length % 1) * Marks;
        var side = v.Duration > TimeSpan.Zero ? 0 : (int)(v.Position / length);
        var disc = Cut(v, $"{v.Title}\n{v.Artist}\n{side}", Math.Clamp((int)at, 0, Marks - 1), pulse, dt);

        var c = new Vector2(w / 2, h / 2);
        var m = Math.Min(w, h);
        var pitch = (Outer - Inner) * m / Turns;
        var needle = Angle(at) - MathF.PI / 4;

        ds.FillCircle(c, m * 0.482f, VisualPalette.With(p.Back, 0.85));
        ds.DrawCircle(c, m * 0.482f, VisualPalette.With(p.Tone(1), 0.35), Math.Max(1, m * 0.002f));

        var builders = new CanvasPathBuilder[Shades + 1];
        for (var i = 0; i < builders.Length; i++) builders[i] = new CanvasPathBuilder(ds);
        for (var i = 0; i < Marks; i++)
        {
            var loud = disc.Loud[i];
            var turn = Angle(i) - needle;
            var dir = new Vector2(MathF.Cos(turn), -MathF.Sin(turn));
            var live = _sound.At(i / (float)Marks, Turns);
            var half = loud > 0 ? pitch * (0.04f + 0.42f * loud * (0.4f + 0.75f * live)) : pitch * 0.02f;
            var mid = c + dir * Radius(i) * m;
            var path = builders[loud > 0 ? 1 + disc.Shade[i] : 0];
            path.BeginFigure(mid - dir * half);
            path.AddLine(mid + dir * half);
            path.EndFigure(CanvasFigureLoop.Open);
        }
        var stroke = Math.Max(1f, pitch * 0.2f);
        for (var i = 0; i < builders.Length; i++)
        {
            using var marks = CanvasGeometry.CreatePath(builders[i]);
            builders[i].Dispose();
            var colour = i == 0 ? VisualPalette.With(p.Tone(1), 0.22) : Shade(p, (i - 1) / (float)(Shades - 1));
            ds.DrawGeometry(marks, colour, i == 0 ? stroke * 0.6f : stroke, _round);
        }

        // The newest marks still glow from being cut.
        for (var i = Math.Max(0, (int)at - Fresh); i <= Math.Min((int)at, Marks - 1); i++)
        {
            if (disc.Loud[i] <= 0) continue;
            var turn = Angle(i) - needle;
            var dir = new Vector2(MathF.Cos(turn), -MathF.Sin(turn));
            var half = pitch * (0.1f + 0.5f * disc.Loud[i]);
            var mid = c + dir * Radius(i) * m;
            ds.DrawLine(mid - dir * half, mid + dir * half, VisualPalette.With(Microsoft.UI.Colors.White, 0.9 * (1 - (at - i) / (Fresh + 1))), stroke, _round);
        }
        var head = c + new Vector2(MathF.Cos(MathF.PI / 4), -MathF.Sin(MathF.PI / 4)) * Radius(at) * m;
        var halo = m * (0.045f + 0.035f * pulse);
        using (var glow = new CanvasRadialGradientBrush(ds, VisualPalette.With(p.Tone(3), 0.75), VisualPalette.With(p.Tone(3), 0)) { Center = head, RadiusX = halo, RadiusY = halo })
            ds.FillCircle(head, halo, glow);
        ds.FillCircle(head, m * 0.007f, Microsoft.UI.Colors.White);

        for (var ring = 3; ring >= 0; ring--)
        {
            var size = Inner * 0.8f * (0.28f + 0.24f * ring) * (0.88f + 0.18f * _bass);
            ds.FillCircle(c, size * m, VisualPalette.With(p.Tone(3 - ring), 1 - 0.18 * ring));
        }
        ds.FillCircle(c, m * 0.006f, p.Back);
    }

    /// <summary>Marks the moment being heard, and the few skipped since the last frame when the song is short.</summary>
    private Disc Cut(VisualInput v, string song, int now, float pulse, float dt)
    {
        var disc = s_disc;
        if (disc?.Song != song)
        {
            s_disc = disc = new Disc(song);
            _cut = -1;
        }
        var level = v.Sound.Level;
        if (level < 0.01f) return disc;
        _peak = Math.Max(level, _peak * MathF.Exp(-dt / 20));
        var loud = Math.Clamp(0.12f + 0.55f * MathF.Pow(level / _peak, 1.6f) + 0.35f * pulse, 0, 1);

        float weight = 0, sum = 0;
        for (var i = 0; i < v.Sound.Bands.Length; i++)
        {
            var power = v.Sound.Bands[i] * v.Sound.Bands[i];
            sum += power;
            weight += power * i / v.Sound.Bands.Length;
        }
        var bright = Math.Clamp((weight / Math.Max(sum, 1e-4f) - 0.25f) / 0.3f, 0, 1);
        var from = _cut >= 0 && now - _cut is > 0 and < 12 ? _cut + 1 : now;
        for (var i = from; i <= now; i++)
        {
            disc.Loud[i] = i == _cut ? Math.Max(disc.Loud[i], loud) : loud;
            disc.Shade[i] = (byte)MathF.Round(bright * (Shades - 1));
        }
        _cut = now;
        return disc;
    }

    /// <summary>Distance from the centre, spaced so that marks sit equally far apart on every turn.</summary>
    private static float Radius(float mark) => MathF.Sqrt(Outer * Outer - (Outer * Outer - Inner * Inner) * mark / Marks);

    private static float Angle(float mark) => MathF.Tau * Turns * (Outer - Radius(mark)) / (Outer - Inner);

    private static Windows.UI.Color Shade(VisualPalette p, float at)
    {
        var i = Math.Min((int)(at * 3), 2);
        return VisualPalette.Mix(p.Tone(i), p.Tone(i + 1), at * 3 - i);
    }
}
