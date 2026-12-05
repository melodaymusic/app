using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Windows.Foundation;
using Windows.UI;

namespace MelodayMusic.Controls;

/// <summary>
/// Light Wall: columns of out-of-focus lights in the artwork's colours, packed so close that each lit stretch reads as a
/// glowing bar. Each column belongs to one part of the sound, low on the left to high on the right, and lights from the
/// floor up as far as that part of the sound reaches, so the wall rises and falls with the song. The top light of each
/// column burns hottest and a fainter one marks the recent peak, falling back slowly. A shimmer drifts up through the lit
/// lights, and the beat lifts the whole wall.
/// </summary>
internal sealed class LightWallPainter : IVisualPainter, IDisposable
{
    private const int Sprite = 96, Most = 48;

    private readonly BandFollower _bands = new(Most);
    private readonly float[] _level = new float[Most];
    private readonly float[] _peak = new float[Most];
    private readonly Vector4[] _tint = new Vector4[Most];
    private CanvasDevice? _device;
    private CanvasRenderTarget? _bead, _soft;
    private double _last = -1;
    private float _rise, _energy;

    public void Draw(CanvasDrawingSession ds, VisualInput v, float w, float h)
    {
        var t = v.Time;
        var dt = (float)(_last < 0 ? 1 / 60.0 : Math.Clamp(t - _last, 0.001, 0.1));
        _last = t;
        Prepare(ds);

        var p = v.Palette;
        var columns = Math.Clamp((int)MathF.Round(w / 44), 10, Most);
        _bands.Update(v.Sound.Bands, columns, dt);
        for (var i = 0; i < columns; i++)
        {
            // Quick up, gentle down, so hits jump out and the wall doesn't flicker.
            var target = _bands[i];
            _level[i] += (target - _level[i]) * (1 - MathF.Exp(-dt / (target > _level[i] ? 0.03f : 0.16f)));
            _peak[i] = Math.Max(_level[i], _peak[i] - dt * 0.35f);
            _tint[i] = Tint(p, i / (float)Math.Max(1, columns - 1));
        }
        _energy += (Math.Clamp(v.Sound.Level * 3f, 0, 1) - _energy) * (1 - MathF.Exp(-dt / 0.5f));
        _rise += dt * (0.3f + 0.5f * _energy);
        var pulse = (float)v.Beat.Pulse(t);

        // The artwork's deepest colour behind the lights, lit from below by the busiest part of the wall.
        ds.FillRectangle(0, 0, w, h, p.Back);
        using (var warmth = new CanvasRadialGradientBrush(ds, VisualPalette.With(p.Main, 0.45), VisualPalette.With(p.Main, 0))
               { Center = new(w / 2, h * 1.05f), RadiusX = w * 0.75f, RadiusY = h * 0.9f, Opacity = 0.25f + 0.5f * _energy + 0.15f * pulse })
            ds.FillRectangle(0, 0, w, h, warmth);

        var pitch = w / columns;
        var size = pitch * 0.94f;
        var step = size * 0.3f;
        var rows = (int)(h / step) + 3;
        var lift = 0.08f * pulse;

        ds.Blend = CanvasBlend.Add;
        if (CanvasSpriteBatch.IsSupported(ds.Device))
        {
            using (var glow = ds.CreateSpriteBatch(CanvasSpriteSortMode.None, CanvasImageInterpolation.Linear, CanvasSpriteOptions.None))
                Lay(columns, rows, pitch, size, step, h, lift, (rect, tint) => glow.Draw(_soft!, Grow(rect, 2.6f), tint * 0.2f));
            using var beads = ds.CreateSpriteBatch(CanvasSpriteSortMode.None, CanvasImageInterpolation.Linear, CanvasSpriteOptions.None);
            Lay(columns, rows, pitch, size, step, h, lift, (rect, tint) => beads.Draw(_bead!, rect, tint));
        }
        else
        {
            Lay(columns, rows, pitch, size, step, h, lift, (rect, tint) => ds.DrawImage(_bead!, rect, new Rect(0, 0, Sprite, Sprite), tint.X * 0.8f + 0.2f * tint.W));
        }
        ds.Blend = CanvasBlend.SourceOver;
    }

    /// <summary>A column's colour: the artwork's colours spread across the wall, brightened so they glow.</summary>
    private static Vector4 Tint(VisualPalette p, float along)
    {
        var at = along * 3;
        var k = Math.Min((int)at, 2);
        var c = VisualPalette.Mix(p.Tone(k), p.Tone(k + 1), at - k);
        var top = Math.Max(c.R, Math.Max(c.G, c.B));
        var lift = 255f / Math.Max((int)top, 60);
        return new Vector4(Math.Min(1, c.R * lift / 255), Math.Min(1, c.G * lift / 255), Math.Min(1, c.B * lift / 255), 1);
    }

    /// <summary>Works out every light's place and colour and hands each to <paramref name="put"/>.</summary>
    private void Lay(int columns, int rows, float pitch, float size, float step, float h, float lift, Action<Rect, Vector4> put)
    {
        var hot = new Vector4(1, 1, 1, 1);
        for (var i = 0; i < columns; i++)
        {
            var level = _level[i];
            var x = (i + 0.5f) * pitch;
            var reach = 0.06f + 0.86f * level + lift;
            var peak = 0.06f + 0.86f * _peak[i] + lift;
            var drift = _rise * (0.85f + 0.3f * VisualNoise.Hash(i, 7));
            for (var j = 0; j < rows; j++)
            {
                var y = h + step - j * step;
                var up = (h - y) / h;
                // Lit from the floor to the column's reach, with a soft, shimmering top edge.
                var shimmer = VisualNoise.Layered(i * 0.42f + 3, up * 2.4f - drift * 2.2f, 11);
                var lit = 1 - VisualPainters.Smooth(reach - 0.05f, reach + 0.03f, up + 0.04f * (shimmer - 0.5f));
                var top = lit * VisualPainters.Smooth(reach - 0.14f, reach, up);
                var mark = 0.45f * (1 - VisualPainters.Smooth(0, step * 1.2f / h, MathF.Abs(up - peak))) * (peak > reach + 0.04f ? 1 : 0);
                var bright = 0.06f + lit * (0.4f + 0.25f * shimmer + 0.35f * level) + mark;
                if (bright < 0.03f) continue;
                var colour = Vector4.Lerp(_tint[i], hot, Math.Clamp(0.15f + 0.7f * top * (0.4f + 0.6f * level), 0, 1)) * Math.Min(1, bright);
                colour.W = Math.Min(1, bright);
                put(new Rect(x - size / 2, y - size / 2, size, size), colour);
            }
        }
    }

    private static Rect Grow(Rect r, float by)
    {
        var w = r.Width * by;
        var h = r.Height * by;
        return new Rect(r.X + r.Width / 2 - w / 2, r.Y + r.Height / 2 - h / 2, w, h);
    }

    /// <summary>Makes the two lights everything is drawn from: a lens-blurred bead with a brighter rim, and a wide soft glow.</summary>
    private void Prepare(CanvasDrawingSession ds)
    {
        if (_device == ds.Device && _bead is not null) return;
        Dispose();
        _device = ds.Device;
        _bead = new CanvasRenderTarget(ds.Device, Sprite, Sprite, 96);
        using (var draw = _bead.CreateDrawingSession())
        {
            draw.Clear(Color.FromArgb(0, 0, 0, 0));
            using var disc = new CanvasRadialGradientBrush(draw,
            [
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = 0, Color = Color.FromArgb(120, 255, 255, 255) },
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = 0.5f, Color = Color.FromArgb(110, 255, 255, 255) },
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = 0.74f, Color = Color.FromArgb(90, 255, 255, 255) },
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = 1, Color = Color.FromArgb(0, 255, 255, 255) },
            ], CanvasEdgeBehavior.Clamp, CanvasAlphaMode.Premultiplied) { Center = new(Sprite / 2f), RadiusX = Sprite / 2f, RadiusY = Sprite / 2f };
            draw.FillCircle(Sprite / 2f, Sprite / 2f, Sprite / 2f, disc);
        }
        _soft = new CanvasRenderTarget(ds.Device, Sprite, Sprite, 96);
        using (var draw = _soft.CreateDrawingSession())
        {
            draw.Clear(Color.FromArgb(0, 0, 0, 0));
            using var glow = new CanvasRadialGradientBrush(draw,
            [
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = 0, Color = Color.FromArgb(255, 255, 255, 255) },
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = 0.35f, Color = Color.FromArgb(120, 255, 255, 255) },
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = 1, Color = Color.FromArgb(0, 255, 255, 255) },
            ], CanvasEdgeBehavior.Clamp, CanvasAlphaMode.Premultiplied) { Center = new(Sprite / 2f), RadiusX = Sprite / 2f, RadiusY = Sprite / 2f };
            draw.FillCircle(Sprite / 2f, Sprite / 2f, Sprite / 2f, glow);
        }
    }

    public void Dispose()
    {
        _bead?.Dispose();
        _soft?.Dispose();
        (_bead, _soft, _device) = (null, null, null);
    }
}
