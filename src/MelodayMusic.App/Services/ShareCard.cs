using System.Globalization;
using System.Numerics;
using MelodayMusic.Core.Artwork;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Svg;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Text;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;

namespace MelodayMusic.Services;

public enum ShareStyle { Portrait, Sunburst, Lineup, Record, Collage }

public enum ShareShape { Story, Square }

/// <summary>A card's colours: the ground, the text on it, and three more that run from day to night round the sunburst.</summary>
public sealed record ShareColours(string Name, uint Ground, uint Ink, uint Day, uint Dusk, uint Night)
{
    public static IReadOnlyList<ShareColours> All { get; } =
    [
        new("Sunset", 0x551941, 0xFFD7B9, 0xFFB400, 0xEE5005, 0xE11487),
        new("Ocean", 0x0F3796, 0xC3FAE6, 0xFFAF91, 0x1EB4FF, 0x82AFFF),
        new("Forest", 0x0A3228, 0xF5DC91, 0x5AD746, 0x2DC8AA, 0x009191),
        new("Midnight", 0x2D2350, 0xF2E6FC, 0xFF80B9, 0xB987E6, 0x1E5ADC),
        new("Candy", 0xFFC3E1, 0x780523, 0xD20F46, 0xFF5AA0, 0x8732FF),
        new("Citrus", 0xFFC800, 0x780523, 0xD2143C, 0xFA6414, 0xAF1482),
        new("Paper", 0xF4F2EE, 0x16130F, 0xEE5005, 0xC8502D, 0x16130F),
    ];

    /// <summary>The set that goes with a photo's colour; Midnight for a photo without one.</summary>
    public static ShareColours For(uint? photo)
    {
        if (photo is not { } rgb) return Named("Midnight");
        double r = (rgb >> 16 & 0xFF) / 255.0, g = (rgb >> 8 & 0xFF) / 255.0, b = (rgb & 0xFF) / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var range = max - Math.Min(r, Math.Min(g, b));
        if (range < 0.08) return Named("Midnight");
        var hue = 60 * (max == r ? ((g - b) / range + 6) % 6 : max == g ? (b - r) / range + 2 : (r - g) / range + 4);
        return Named(hue switch { < 45 => "Sunset", < 70 => "Citrus", < 165 => "Forest", < 235 => "Ocean", < 290 => "Midnight", < 345 => "Candy", _ => "Sunset" });
    }

    private static ShareColours Named(string name) => All.First(c => c.Name == name);
}

public sealed record ShareLine(string Title, string By, int Plays, string? Art);

/// <summary>What a period's share cards say. Art is a file on disk by the time it gets here.</summary>
public sealed record ShareStats(
    string Period,
    double Seconds,
    int Artists,
    IReadOnlyList<string> Lineup,
    IReadOnlyList<ShareLine> TopArtists,
    IReadOnlyList<ShareLine> TopSongs,
    IReadOnlyList<ShareLine> TopAlbums,
    double[] Hours,
    string Listener,
    string PeakHour)
{
    /// <summary>The styles there's enough listening for.</summary>
    public IReadOnlyList<ShareStyle> Styles =>
    [
        .. Enum.GetValues<ShareStyle>().Where(s => s switch
        {
            ShareStyle.Portrait => TopArtists.Count >= 3 && TopArtists[0].Art is not null,
            ShareStyle.Lineup => Lineup.Count >= 6,
            ShareStyle.Record => TopSongs.Count >= 3 && TopSongs[0].Art is not null,
            ShareStyle.Collage => TopAlbums.Count(a => a.Art is not null) >= 4,
            _ => Seconds > 0,
        }),
    ];
}

/// <summary>
/// Draws a period's listening as a picture to post. Each style is its own composition around one part of the story, in the same
/// hand as the generated covers: DM Sans, the mark, the palette, the sun and the edge bars.
/// </summary>
public static class ShareCard
{
    private const float W = 1080;
    private const float Margin = 72;
    private const float Inner = W - 2 * Margin;

    public static Size SizeOf(ShareShape shape) => new(W, shape == ShareShape.Story ? 1920 : W);

    /// <summary>The card as a PNG, at full size or scaled down for a preview.</summary>
    public static async Task<byte[]> RenderAsync(ShareStats stats, ShareStyle style, ShareShape shape, ShareColours colours, double scale = 1)
    {
        var size = SizeOf(shape);
        var device = CanvasDevice.GetSharedDevice();
        var art = new Dictionary<string, CanvasBitmap>();
        try
        {
            foreach (var path in Needed(stats, style).OfType<string>().Distinct())
            {
                try { art[path] = await CanvasBitmap.LoadAsync(device, path).AsTask().ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or ArgumentException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { }
            }
            using var target = new CanvasRenderTarget(device, (float)size.Width, (float)size.Height, (float)(96 * scale));
            using (var ds = target.CreateDrawingSession())
            {
                ds.Clear(Rgb(colours.Ground));
                var pen = new Pen(ds, stats, colours, shape == ShareShape.Story, (float)size.Height, art);
                switch (style)
                {
                    case ShareStyle.Portrait: pen.Portrait(); break;
                    case ShareStyle.Sunburst: pen.Sunburst(); break;
                    case ShareStyle.Lineup: pen.Lineup(); break;
                    case ShareStyle.Record: pen.Record(); break;
                    default: pen.Collage(); break;
                }
            }
            using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            await target.SaveAsync(stream, CanvasBitmapFileFormat.Png).AsTask().ConfigureAwait(false);
            stream.Seek(0);
            using var memory = new MemoryStream();
            await stream.AsStreamForRead().CopyToAsync(memory).ConfigureAwait(false);
            return memory.ToArray();
        }
        finally
        {
            foreach (var bitmap in art.Values) bitmap.Dispose();
        }
    }

    private static IEnumerable<string?> Needed(ShareStats s, ShareStyle style) => style switch
    {
        ShareStyle.Portrait => [s.TopArtists[0].Art],
        ShareStyle.Record => [s.TopSongs[0].Art],
        ShareStyle.Collage => s.TopAlbums.Select(a => a.Art),
        _ => [],
    };

    private static Color Rgb(uint rgb, double opacity = 1) => Color.FromArgb((byte)Math.Round(opacity * 255), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static uint Blend(uint a, uint b, double t)
    {
        uint Part(int shift) => (uint)Math.Round((a >> shift & 0xFF) * (1 - t) + (b >> shift & 0xFF) * t) << shift;
        return Part(16) | Part(8) | Part(0);
    }

    private sealed class Pen(CanvasDrawingSession ds, ShareStats stats, ShareColours c, bool story, float height, Dictionary<string, CanvasBitmap> art)
    {
        private uint Quiet => Blend(c.Ink, c.Ground, 0.28);

        public void Portrait()
        {
            if (story)
            {
                Photo(stats.TopArtists[0].Art, new Rect(0, 0, W, 1200));
                Shade(new Rect(0, 0, W, 340), 0x000000, 0.55, 0, down: true);
                Shade(new Rect(0, 520, W, 681), c.Ground, 0, 1, down: true);
                Header(150, 0xFFFFFF);
                var size = Text(Time, Margin, 1120, 210, FontWeights.Black, c.Ink, Inner);
                Bars(1120, size * 0.72f);
                Text("of music", Margin, 1198, 46, FontWeights.SemiBold, c.Day, Inner);
                const float column = (Inner - 48) / 2;
                List("Top Artists", stats.TopArtists, Margin, 1300, column);
                List("Top Songs", stats.TopSongs, Margin + column + 48, 1300, column);
                return;
            }
            Photo(stats.TopArtists[0].Art, new Rect(0, 0, 640, height));
            Shade(new Rect(0, 0, 640, 220), 0x000000, 0.45, 0, down: true);
            Shade(new Rect(300, 0, 341, height), c.Ground, 0, 1, down: false);
            Header(Margin + 46, 0xFFFFFF, c.Ink);
            const float left = 600;
            Text(Time, left, 350, 150, FontWeights.Black, c.Ink, W - Margin - left);
            Text("of music", left, 412, 40, FontWeights.SemiBold, c.Day, W - Margin - left);
            List("Top Artists", stats.TopArtists, left, 560, W - Margin - left, 74);
            Floor();
        }

        private void List(string heading, IReadOnlyList<ShareLine> lines, float x, float y, float width, float step = 82)
        {
            Text(heading, x, y, 32, FontWeights.SemiBold, Quiet, width);
            for (var i = 0; i < Math.Min(5, lines.Count); i++)
            {
                var at = y + 76 + i * step;
                Text(Number(i + 1), x, at, 38, FontWeights.Bold, c.Day, 44);
                Text(lines[i].Title, x + 44, at, 38, FontWeights.Bold, c.Ink, width - 44);
            }
        }

        // A day of listening round the sun, noon at the top and midnight at the bottom.
        public void Sunburst()
        {
            var centre = story ? new Vector2(W / 2, 830) : new Vector2(W / 2, 490);
            var sun = story ? 200f : 122f;
            var from = sun + (story ? 34 : 20);
            var reach = story ? 270f : 165f;
            foreach (var (ring, opacity) in new[] { (from + reach, 0.10), (from + reach * 0.5f, 0.12) })
                ds.FillCircle(centre, ring, Rgb(c.Dusk, opacity));

            var max = Math.Max(1, stats.Hours.Max());
            var half = (float)(Math.PI / 24 * 0.72);
            for (var h = 0; h < 24; h++)
            {
                var away = Math.Abs(h + 0.5 - 12) / 12;
                var colour = away < 0.5 ? Blend(c.Day, c.Dusk, away * 2) : Blend(c.Dusk, c.Night, away * 2 - 1);
                var length = Math.Max(reach * 0.04f, (float)(stats.Hours[h] / max) * reach);
                var angle = (float)((h + 0.5 - 12) * Math.PI / 12 - Math.PI / 2);
                using var ray = Wedge(centre, from, from + length, angle, half);
                ds.FillGeometry(ray, Rgb(colour));
            }
            ds.FillCircle(centre, sun, Rgb(c.Day));

            var ink = DominantColor.Luminance(c.Day) > 0.35 ? (DominantColor.Luminance(c.Ground) < 0.2 ? c.Ground : 0x16130Fu) : 0xFFFFFFu;
            var hours = stats.Seconds >= 3600;
            var count = hours ? stats.Seconds / 3600 : stats.Seconds / 60;
            var value = Math.Max(1, Math.Floor(count));
            Text(value.ToString("N0", CultureInfo.CurrentCulture), centre.X, centre.Y + sun * 0.2f, sun * 0.86f, FontWeights.Black, ink, sun * 1.62f, Align.Centre);
            Text((hours ? "hour" : "minute") + (value == 1 ? "" : "s"), centre.X, centre.Y + sun * 0.49f, sun * 0.22f, FontWeights.SemiBold, ink, sun, Align.Centre);

            var edge = from + reach;
            Text("Noon", centre.X, centre.Y - edge - (story ? 24 : 14), story ? 34 : 28, FontWeights.SemiBold, Quiet, 200, Align.Centre);
            Text("Midnight", centre.X, centre.Y + edge + (story ? 50 : 34), story ? 34 : 28, FontWeights.SemiBold, Quiet, 200, Align.Centre);

            Header(story ? 150 : Margin + 46, c.Day, c.Ink);
            var title = story ? 1545f : height - 132;
            var size = Text(stats.Listener, Margin, title, story ? 112 : 84, FontWeights.Black, c.Ink, Inner);
            Text($"Busiest around {stats.PeakHour}", Margin, title + (story ? 66 : 56), story ? 44 : 38, FontWeights.SemiBold, Quiet, Inner);
            Bars(title, size * 0.72f);
        }

        private CanvasGeometry Wedge(Vector2 centre, float from, float to, float angle, float half)
        {
            Vector2 At(float radius, float a) => centre + radius * new Vector2(MathF.Cos(a), MathF.Sin(a));
            using var path = new CanvasPathBuilder(ds);
            path.BeginFigure(At(from, angle - half));
            path.AddLine(At(to, angle - half));
            path.AddArc(centre, to, to, angle - half, 2 * half);
            path.AddLine(At(from, angle + half));
            path.AddArc(centre, from, from, angle + half, -2 * half);
            path.EndFigure(CanvasFigureLoop.Closed);
            return CanvasGeometry.CreatePath(path);
        }

        // The top artists as a festival poster, biggest name first.
        public void Lineup()
        {
            var sun = new Vector2(W / 2, story ? 1300 : 800);
            foreach (var (radius, opacity) in new[] { (820f, 0.16), (620f, 0.2), (420f, 0.26) })
                ds.FillCircle(sun, radius * (story ? 1 : 0.8f), Rgb(c.Dusk, opacity));

            Header(story ? 150 : Margin + 46, c.Day, c.Ink);
            float top = story ? 290 : 190, bottom = story ? 1650 : 925;

            var names = stats.Lineup.Select(n => n.ToUpper(CultureInfo.CurrentCulture)).ToList();
            var rows = new List<(List<string> Names, float Size)>();
            var cap = story ? 250f : 190f;
            var at = 0;
            foreach (var take in story ? new[] { 1, 1, 2, 2, 3, 3, 4, 4 } : [1, 2, 2, 3, 4, 4])
            {
                if (names.Count - at < take) break;
                var row = names.Skip(at).Take(take).ToList();
                var size = Math.Min(cap, 100 * Inner / RowWidth(row, 100));
                // Long names would shrink a whole row to a footnote, so the row gives one up.
                if (size < 30 && row.Count > 1) { row.RemoveAt(row.Count - 1); size = Math.Min(cap, 100 * Inner / RowWidth(row, 100)); }
                rows.Add((row, size));
                cap = size * 0.9f;
                at += take;
            }
            const float leading = 0.74f, gap = 0.34f;
            var tall = rows.Sum(r => r.Size * leading) + rows.Skip(1).Sum(r => r.Size * gap);
            var squeeze = Math.Min(1, (bottom - top) / tall);
            var spare = Math.Min(story ? 64 : 34, (bottom - top - tall * squeeze) / Math.Max(1, rows.Count - 1));
            var y = top + Math.Max(0, (bottom - top - tall * squeeze - spare * (rows.Count - 1)) / 2);
            for (var i = 0; i < rows.Count; i++)
            {
                var size = rows[i].Size * squeeze;
                y += size * leading;
                var x = (W - RowWidth(rows[i].Names, size)) / 2;
                for (var n = 0; n < rows[i].Names.Count; n++)
                {
                    if (n > 0)
                    {
                        ds.FillCircle(x + size * 0.28f, y - size * 0.35f, size * 0.085f, Rgb(c.Day));
                        x += size * 0.56f;
                    }
                    using var layout = Set(rows[i].Names[n], size, FontWeights.Black, -0.02f);
                    Place(layout, x, y, i == 0 ? c.Day : c.Ink);
                    x += (float)layout.LayoutBoundsIncludingTrailingWhitespace.Width;
                }
                y += size * gap + spare;
            }
            Text($"{Time} of music, {Counted(stats.Artists, "artist")}", W / 2, story ? 1745 : height - Margin, story ? 42 : 36, FontWeights.SemiBold, c.Ink, Inner, Align.Centre);
        }

        private float RowWidth(List<string> names, float size)
        {
            var width = (names.Count - 1) * size * 0.56f;
            foreach (var name in names)
            {
                using var layout = Set(name, size, FontWeights.Black, -0.02f);
                width += (float)layout.LayoutBoundsIncludingTrailingWhitespace.Width;
            }
            return Math.Max(1, width);
        }

        // The top song's sleeve with the record sliding out, and the tracks below.
        public void Record()
        {
            var side = story ? 600f : 360f;
            var (left, top) = (Margin, story ? 250f : 170f);
            var radius = side * 0.485f;
            var centre = new Vector2(left + side + side * 0.075f, top + side / 2);

            ds.FillCircle(centre, radius, Rgb(0x121013));
            for (var r = radius * 0.4f; r < radius * 0.97f; r += side / 190)
                ds.DrawCircle(centre, r, Rgb(0xFFFFFF, (int)(r * 7) % 5 == 0 ? 0.11 : 0.045), side / 560);
            foreach (var lit in new[] { -0.62f, MathF.PI - 0.62f })
                for (var i = 0; i < 9; i++)
                {
                    using var sheen = Wedge(centre, radius * 0.38f, radius * 0.985f, lit, 0.03f + i * 0.028f);
                    ds.FillGeometry(sheen, Rgb(0xFFFFFF, 0.014));
                }
            ds.FillCircle(centre, radius * 0.36f, Rgb(c.Day));
            ds.DrawCircle(centre, radius * 0.3f, Rgb(c.Ground, 0.35), side / 320);
            ds.FillCircle(centre, radius * 0.045f, Rgb(c.Ground));

            using (var sleeve = new CanvasCommandList(ds))
            {
                using (var cast = sleeve.CreateDrawingSession()) cast.FillRectangle(left, top, side, side, Rgb(0x000000));
                using var shadow = new ShadowEffect { Source = sleeve, BlurAmount = side / 34, ShadowColor = Rgb(0x000000, 0.5) };
                ds.DrawImage(shadow, side / 90, side / 90);
            }
            Photo(stats.TopSongs[0].Art, new Rect(left, top, side, side));

            Header(story ? 150 : Margin + 46, c.Day, c.Ink);
            if (story)
            {
                Text("Top Songs", Margin, 1040, 112, FontWeights.Black, c.Ink, Inner);
                Bars(1040, 80);
                Tracks(1150, 116, 44, 34);
                return;
            }
            var x = centre.X + radius + 40;
            Text("Top", x, 340, 108, FontWeights.Black, c.Ink, W - Margin - x);
            Text("Songs", x, 440, 108, FontWeights.Black, c.Ink, W - Margin - x);
            Tracks(616, 86, 36, 28);
            Floor();
        }

        private void Tracks(float y, float step, float size, float small)
        {
            for (var i = 0; i < Math.Min(5, stats.TopSongs.Count); i++)
            {
                var (song, at) = (stats.TopSongs[i], y + i * step);
                Text(Number(i + 1), Margin, at, size, FontWeights.Bold, c.Day, 60);
                var plays = Counted(song.Plays, "play");
                using var layout = Set(plays, small, FontWeights.SemiBold);
                var room = (float)layout.LayoutBounds.Width;
                Place(layout, W - Margin - room, at, Quiet);
                Text(song.Title, Margin + 60, at, size, FontWeights.Bold, c.Ink, Inner - 60 - room - 32);
                Text(song.By, Margin + 60, at + small * 1.3f, small, FontWeights.Medium, Quiet, Inner - 60 - room - 32);
            }
        }

        public void Collage()
        {
            var covers = stats.TopAlbums.Where(a => a.Art is not null && art.ContainsKey(a.Art)).ToList();
            float wall;
            if (covers.Count >= 9)
            {
                // Twelve cells: one cover takes four and eight take one each.
                var (columns, rows) = story ? (3, 4) : (4, 3);
                var cell = W / columns;
                wall = rows * cell;
                Photo(covers[0].Art, new Rect(0, 0, 2 * cell, 2 * cell));
                var next = 1;
                for (var i = 0; i < columns * rows && next < covers.Count; i++)
                {
                    var (column, row) = (i % columns, i / columns);
                    if (column < 2 && row < 2) continue;
                    Photo(covers[next++].Art, new Rect(column * cell, row * cell, cell, cell));
                }
            }
            else if (story)
            {
                wall = 1440;
                Photo(covers.ElementAtOrDefault(0)?.Art, new Rect(0, 0, W, W));
                for (var i = 0; i < 3; i++) Photo(covers.ElementAtOrDefault(i + 1)?.Art, new Rect(i * 360, W, 360, 360));
            }
            else
            {
                wall = 810;
                Photo(covers.ElementAtOrDefault(0)?.Art, new Rect(0, 0, 810, 810));
                for (var i = 0; i < 3; i++) Photo(covers.ElementAtOrDefault(i + 1)?.Art, new Rect(810, i * 270, 270, 270));
            }
            var lead = stats.TopAlbums[0];
            if (story)
            {
                Text("Top Albums", Margin, wall + 148, 112, FontWeights.Black, c.Ink, Inner);
                Text($"No. 1: {lead.Title} by {lead.By}", Margin, wall + 216, 40, FontWeights.SemiBold, Quiet, Inner);
                Bars(wall + 148, 80);
                Header(wall + 340, c.Day, c.Ink);
            }
            else
            {
                Text("Top Albums", Margin, wall + 104, 84, FontWeights.Black, c.Ink, Inner);
                Text($"No. 1: {lead.Title} by {lead.By}", Margin, wall + 160, 34, FontWeights.SemiBold, Quiet, Inner - 400);
                Bars(wall + 104, 60);
                Mark(W - Margin - MarkWidth, wall + 104, c.Day);
                Text(stats.Period, W - Margin, wall + 160, 34, FontWeights.SemiBold, c.Ink, 380, Align.Right);
            }
        }

        private string Time => Core.Trends.ListeningTrends.Describe(TimeSpan.FromSeconds(stats.Seconds));

        private static string Number(int n) => n.ToString(CultureInfo.CurrentCulture);

        private static string Counted(int n, string one) => $"{n:N0} {(n == 1 ? one : one + "s")}";

        // The mark on the left and the period on the right, sharing a baseline.
        private void Header(float baseline, uint mark, uint? ink = null)
        {
            Mark(Margin, baseline, mark);
            Text(stats.Period, W - Margin, baseline, 42, FontWeights.SemiBold, ink ?? mark, Inner - MarkWidth - 60, Align.Right);
        }

        private const float MarkWidth = 124;

        private void Mark(float x, float baseline, uint rgb)
        {
            const float tall = (float)(MarkWidth / MelodaySymbol.Aspect);
            using var symbol = CanvasSvgDocument.LoadFromXml(ds, MelodaySymbol.Xml(rgb));
            ds.DrawSvg(symbol, new Size(MarkWidth, tall), x, baseline - 15 - tall / 2);
        }

        private void Bars(float baseline, float tall)
        {
            ds.FillRectangle(0, baseline - tall, 16, tall, Rgb(c.Day));
            Floor();
        }

        private void Floor() => ds.FillRectangle(0, height - 32, W, 32, Rgb(c.Day));

        private void Photo(string? path, Rect box)
        {
            if (path is null || !art.TryGetValue(path, out var picture))
            {
                ds.FillRectangle(box, Rgb(Blend(c.Ground, c.Ink, 0.12)));
                return;
            }
            // Fills the box. A picture taller than its box keeps more of its top, where faces are.
            var size = picture.Size;
            var scale = Math.Max(box.Width / size.Width, box.Height / size.Height);
            double wide = box.Width / scale, tall = box.Height / scale;
            ds.DrawImage(picture, box, new Rect((size.Width - wide) / 2, (size.Height - tall) * 0.3, wide, tall), 1, CanvasImageInterpolation.HighQualityCubic);
        }

        private void Shade(Rect box, uint rgb, double from, double to, bool down)
        {
            // Eased, so the fade has no visible start or end.
            var stops = Enumerable.Range(0, 9).Select(i =>
            {
                var t = i / 8.0;
                return new CanvasGradientStop { Position = (float)t, Color = Rgb(rgb, from + (to - from) * t * t * (3 - 2 * t)) };
            }).ToArray();
            using var brush = new CanvasLinearGradientBrush(ds, stops)
            {
                StartPoint = new Vector2((float)box.Left, (float)box.Top),
                EndPoint = down ? new Vector2((float)box.Left, (float)box.Bottom) : new Vector2((float)box.Right, (float)box.Top),
            };
            ds.FillRectangle(box, brush);
        }

        private enum Align { Left, Centre, Right }

        private CanvasTextLayout Set(string text, float size, FontWeight weight, float tracking = -0.01f, float width = 100000)
        {
            using var format = new CanvasTextFormat
            {
                FontFamily = MelodayCover.Font, FontSize = size, FontWeight = weight, WordWrapping = CanvasWordWrapping.NoWrap,
                TrimmingGranularity = CanvasTextTrimmingGranularity.Character, TrimmingSign = CanvasTrimmingSign.Ellipsis,
            };
            var layout = new CanvasTextLayout(ds, text, format, width, size * 2);
            if (text.Length > 0) layout.SetCharacterSpacing(0, text.Length, 0, size * tracking, 0);
            return layout;
        }

        private void Place(CanvasTextLayout layout, float x, float baseline, uint rgb) =>
            ds.DrawTextLayout(layout, x, baseline - layout.LineMetrics[0].Baseline, Rgb(rgb));

        // Draws one line on a baseline. Large text shrinks to fit its width; smaller text shrinks a little, then ends in an ellipsis.
        private float Text(string text, float x, float baseline, float size, FontWeight weight, uint rgb, float width, Align align = Align.Left)
        {
            var tracking = size >= 80 ? -0.03f : -0.01f;
            float natural;
            using (var whole = Set(text, size, weight, tracking)) natural = (float)whole.LayoutBounds.Width;
            var least = size >= 80 ? 0.35f : 0.86f;
            if (natural > width) size *= Math.Max(least, width / natural * 0.995f);
            using var layout = Set(text, size, weight, tracking, align == Align.Left ? width : 100000);
            var wide = (float)layout.LayoutBounds.Width;
            Place(layout, align switch { Align.Right => x - wide, Align.Centre => x - wide / 2, _ => x }, baseline, rgb);
            return size;
        }
    }
}
