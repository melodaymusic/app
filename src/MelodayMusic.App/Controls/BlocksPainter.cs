using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;

namespace MelodayMusic.Controls;

/// <summary>
/// Blocks: a slowly turning square of blocks seen from above. The sound starts in the middle, bass first, and runs out
/// to the edges, lifting each block as it passes.
/// </summary>
internal sealed class BlocksPainter : IVisualPainter
{
    private const int Side = 11, Bands = 8;
    private const float Travel = 0.7f, Tilt = 0.62f, Half = 0.43f;
    private static readonly Vector2[] Corners = [new(-1, -1), new(1, -1), new(1, 1), new(-1, 1)];

    private readonly BandTrail _sound = new(Bands, Travel);
    private readonly (float Depth, float X, float Z, float Height, float Level, float Out)[] _blocks = new (float, float, float, float, float, float)[Side * Side];
    private double _last = -1;
    private float _turn = 0.5f;

    public void Draw(CanvasDrawingSession ds, VisualInput v, float w, float h)
    {
        var (p, t) = (v.Palette, v.Time);
        var dt = (float)(_last < 0 ? 1 / 60.0 : Math.Clamp(t - _last, 0.001, 0.1));
        _last = t;
        _sound.Update(v.Sound.Bands, dt);
        _turn += dt * (0.1f + 0.2f * Math.Clamp(v.Sound.Level * 2, 0, 1));
        var pulse = (float)v.Beat.Pulse(t);
        ds.FillRectangle(0, 0, w, h, p.Back);
        var (sin, cos) = MathF.SinCos(_turn);

        const int middle = Side / 2;
        var furthest = middle * MathF.Sqrt(2);
        for (var i = 0; i < _blocks.Length; i++)
        {
            var (x, z) = (i % Side - middle, i / Side - middle);
            var away = MathF.Sqrt(x * x + z * z) / furthest;
            var ring = Math.Min((int)(away * Bands), Bands - 1);
            var level = _sound.Ago(ring, away * Travel);
            var own = _sound.Ago((int)(VisualNoise.Hash(x + 50, z + 50) * Bands), away * Travel);
            var lift = MathF.Pow(Math.Clamp(0.8f * level + 0.4f * own, 0, 1), 1.7f);
            _blocks[i] = (x * sin + z * cos, x, z, 0.3f + 4.6f * lift + 0.35f * pulse * (1 - away), lift, away);
        }
        Array.Sort(_blocks, (a, b) => a.Depth.CompareTo(b.Depth));

        var unit = Math.Min(w / (Side * 1.4f), h / (Side * 1.02f));
        var c = new Vector2(w / 2, h / 2 + unit * 1.3f);
        var (lean, rise) = MathF.SinCos(Tilt);
        Span<Vector2> top = stackalloc Vector2[4];
        foreach (var block in _blocks)
        {
            var colour = VisualPalette.Mix(p.Along(1 - block.Out), Microsoft.UI.Colors.White, 0.3 * block.Level);
            var up = new Vector2(0, -block.Height * rise * unit);
            for (var k = 0; k < 4; k++)
            {
                var x = block.X + Corners[k].X * Half;
                var z = block.Z + Corners[k].Y * Half;
                top[k] = c + new Vector2(x * cos - z * sin, (x * sin + z * cos) * lean) * unit;
            }
            for (var k = 0; k < 4; k++)
            {
                // A side faces the viewer when its left edge on screen comes before its right one.
                var (a, b) = (top[(k + 1) % 4], top[k]);
                if (a.X >= b.X) continue;
                var light = 0.3 + 0.35 * Math.Abs(b.Y - a.Y) / Math.Max(1, Vector2.Distance(a, b));
                using var side = CanvasGeometry.CreatePolygon(ds, [a, b, b + up, a + up]);
                ds.FillGeometry(side, VisualPalette.Mix(p.Back, colour, light + 0.2 * block.Level));
            }
            using var lid = CanvasGeometry.CreatePolygon(ds, [top[0] + up, top[1] + up, top[2] + up, top[3] + up]);
            ds.FillGeometry(lid, VisualPalette.Mix(p.Back, colour, 0.72 + 0.28 * block.Level));
        }
    }
}
