using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;

namespace MelodayMusic.Controls;

/// <summary>
/// Maze: rounded tunnels that wander over the whole picture without crossing, laid out afresh for every song. Light runs
/// down each one as far as its part of the sound reaches, bass in the middle and highs towards the edges.
/// </summary>
internal sealed class MazePainter : IVisualPainter
{
    private const int Bands = 6, Across = 34, Longest = 16;
    private const float GrowSeconds = 1.6f;
    private static readonly (int X, int Y)[] Ways = [(1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1)];

    private sealed record Tunnel(Vector2[] Path, int Band, float Eager);

    private readonly List<Tunnel> _tunnels = [];
    private readonly BandTrail _sound = new(Bands, 0.4f);
    private readonly CanvasStrokeStyle _round = new() { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round, LineJoin = CanvasLineJoin.Round };
    private string? _song;
    private float _width, _height, _cell, _grown;
    private double _last = -1;

    public void Draw(CanvasDrawingSession ds, VisualInput v, float w, float h)
    {
        var (p, t) = (v.Palette, v.Time);
        var dt = (float)(_last < 0 ? 1 / 60.0 : Math.Clamp(t - _last, 0.001, 0.1));
        _last = t;
        _sound.Update(v.Sound.Bands, dt);
        var song = v.Title + "\n" + v.Artist;
        if (song != _song)
        {
            _song = song;
            _grown = 0;
            Dig(w, h);
        }
        else if (Math.Abs(w - _width) > 1 || Math.Abs(h - _height) > 1) Dig(w, h);
        _grown = Math.Min(1, _grown + dt / GrowSeconds);
        var pulse = (float)v.Beat.Pulse(t);

        ds.FillRectangle(0, 0, w, h, p.Back);
        var stroke = _cell * 0.5f;
        for (var band = 0; band < Bands; band++)
        {
            using var whole = new CanvasPathBuilder(ds);
            using var lit = new CanvasPathBuilder(ds);
            var colour = p.Along(1 - band / (Bands - 1f));
            var level = _sound[band];
            foreach (var tunnel in _tunnels)
            {
                if (tunnel.Band != band) continue;
                Run(whole, tunnel.Path, _grown);
                Run(lit, tunnel.Path, _grown * Reach(tunnel, pulse));
            }
            using var dark = CanvasGeometry.CreatePath(whole);
            using var light = CanvasGeometry.CreatePath(lit);
            ds.DrawGeometry(dark, VisualPalette.Mix(p.Back, colour, 0.24), stroke, _round);
            ds.DrawGeometry(light, VisualPalette.Mix(p.Back, colour, 0.65 + 0.35 * level), stroke, _round);
            ds.DrawGeometry(light, VisualPalette.With(VisualPalette.Mix(colour, Microsoft.UI.Colors.White, 0.7), 0.15 + 0.6 * level), stroke * 0.22f, _round);
        }
        foreach (var tunnel in _tunnels)
        {
            var reach = Reach(tunnel, pulse);
            ds.FillCircle(At(tunnel.Path, _grown * reach), stroke * (0.2f + 0.24f * reach), VisualPalette.With(Microsoft.UI.Colors.White, 0.25 + 0.75 * reach));
        }
    }

    private float Reach(Tunnel tunnel, float pulse) =>
        Math.Clamp(_sound.Ago(tunnel.Band, 0.3f * tunnel.Eager) * (1.35f - 0.5f * tunnel.Eager) + 0.12f * pulse, 0.02f, 1);

    private static Vector2 At(Vector2[] path, float along)
    {
        var at = along * (path.Length - 1);
        var i = Math.Min((int)at, path.Length - 2);
        return Vector2.Lerp(path[i], path[i + 1], at - i);
    }

    private static void Run(CanvasPathBuilder line, Vector2[] path, float along)
    {
        line.BeginFigure(path[0]);
        for (var i = 1; i < path.Length && i < along * (path.Length - 1); i++) line.AddLine(path[i]);
        line.AddLine(At(path, along));
        line.EndFigure(CanvasFigureLoop.Open);
    }

    /// <summary>Starts at every free spot in turn and wanders until it is boxed in, so tunnels fill the picture.</summary>
    private void Dig(float w, float h)
    {
        (_width, _height) = (w, h);
        _cell = Math.Max(w, h) / Across;
        var (cols, rows) = ((int)(w / _cell) + 1, (int)(h / _cell) + 1);
        var corner = new Vector2(w - (cols - 1) * _cell, h - (rows - 1) * _cell) / 2;
        var seed = 17;
        foreach (var c in _song!) seed = unchecked(seed * 31 + c);
        var random = new Random(seed);
        var used = new bool[cols, rows];
        // Which cells' diagonals are taken, so that two tunnels never cross between cells.
        var crossed = new bool[cols, rows];
        _tunnels.Clear();
        var starts = Enumerable.Range(0, cols * rows).ToArray();
        random.Shuffle(starts);
        foreach (var start in starts)
        {
            var (x, y) = (start % cols, start / cols);
            if (used[x, y]) continue;
            used[x, y] = true;
            var path = new List<Vector2> { corner + new Vector2(x, y) * _cell };
            var way = random.Next(Ways.Length);
            while (path.Count < Longest)
            {
                var turn = random.NextDouble() < 0.62 ? 0 : random.Next(2) == 0 ? 1 : 7;
                var found = false;
                foreach (var by in (int[])[turn, (8 - turn) % 8, 0, 1, 7, 2, 6])
                {
                    var next = (way + by) % 8;
                    var (nx, ny) = (x + Ways[next].X, y + Ways[next].Y);
                    if (nx < 0 || ny < 0 || nx >= cols || ny >= rows || used[nx, ny]) continue;
                    var diagonal = next % 2 == 1;
                    if (diagonal && crossed[Math.Min(x, nx), Math.Min(y, ny)]) continue;
                    if (diagonal) crossed[Math.Min(x, nx), Math.Min(y, ny)] = true;
                    (x, y, way, found) = (nx, ny, next, true);
                    break;
                }
                if (!found) break;
                used[x, y] = true;
                path.Add(corner + new Vector2(x, y) * _cell);
            }
            if (path.Count < 2) continue;
            var far = Vector2.Distance(path[0], new Vector2(w, h) / 2) / (new Vector2(w, h).Length() / 2);
            var band = Math.Clamp((int)((far + 0.25f * ((float)random.NextDouble() - 0.5f)) * Bands), 0, Bands - 1);
            _tunnels.Add(new Tunnel([.. path], band, (float)random.NextDouble()));
        }
    }
}
