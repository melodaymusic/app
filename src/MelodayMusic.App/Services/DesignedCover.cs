using System.Numerics;
using MelodayMusic.Controls;
using MelodayMusic.Core.Covers;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Svg;
using Microsoft.Graphics.Canvas.Text;
using Windows.UI;

namespace MelodayMusic.Services;

/// <summary>
/// Draws a <see cref="CoverDesign"/> on the 1000-unit square every Meloday cover uses, with the house layout:
/// the mark top left, the label top right, the name bottom left and the edge bars, so a designed cover can sit with the rest.
/// </summary>
public static class DesignedCover
{
    public const float Side = 1000;

    private static readonly SemaphoreSlim Gate = new(1, 1);
    // The preview redraws on every change, so pictures are read once and kept for a while.
    private static readonly Dictionary<string, CanvasBitmap> Pictures = new(StringComparer.OrdinalIgnoreCase);

    public static string FontFamily(CoverFont font) => font switch
    {
        CoverFont.Serif => "Georgia",
        CoverFont.Display => "Bahnschrift",
        CoverFont.Mono => "Consolas",
        CoverFont.Hand => "Segoe Print",
        _ => MelodayCover.Font,
    };

    /// <summary>
    /// The cover as a PNG. <paramref name="files"/> maps the Plex pictures an Artist or Grid cover names to files on this PC.
    /// <paramref name="scale"/> 1 gives the full 1000 pixels; a preview asks for fewer.
    /// </summary>
    public static async Task<byte[]> RenderAsync(CoverDesign design, IReadOnlyDictionary<string, string>? files = null, double scale = 1, PlacedGraphic? highlight = null)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var device = CanvasDevice.GetSharedDevice();
            string? Local(string? plex) => plex is not null && files is not null && files.TryGetValue(plex, out var f) ? f : null;
            var pictures = design.Backdrop switch
            {
                CoverBackdrop.Photo => [design.Photo],
                CoverBackdrop.Artist => [Local(design.Artwork)],
                CoverBackdrop.Grid => design.Tiles.Take(design.GridCells).Select(Local).ToList(),
                _ => new List<string?>(),
            };
            var bitmaps = new List<CanvasBitmap?>();
            foreach (var path in pictures) bitmaps.Add(await PictureAsync(device, path).ConfigureAwait(false));

            using var target = new CanvasRenderTarget(device, Side, Side, (float)(96 * scale));
            var drawnPicture = false;
            using (var ds = target.CreateDrawingSession()) drawnPicture = DrawBackdrop(ds, design, bitmaps);

            // As on the house covers: bars from the cover's own colour, and the mark in the bars' colour.
            var accent = design.BarColour ?? (drawnPicture ? MadePlaylistCover.EdgeColour(device, target) : CoverEdge.Colour(design.Ground));
            var ink = design.TextColour ?? (drawnPicture ? 0xFFFFFFu : design.Ink);
            using (var ds = target.CreateDrawingSession())
            {
                foreach (var graphic in design.Graphics) DrawGraphic(ds, graphic);
                var baseline = DrawWords(ds, design, ink);
                if (design.Bars) CoverEdges.DrawIn(ds, accent, Side, design.Place == CoverTextPlace.Bottom ? baseline : null);
                if (highlight is not null && design.Graphics.Contains(highlight)) DrawHighlight(ds, highlight, ink);
            }
            if (design.Mark) CoverSymbol.Draw(target, accent);

            using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            await target.SaveAsync(stream, CanvasBitmapFileFormat.Png).AsTask().ConfigureAwait(false);
            stream.Seek(0);
            using var memory = new MemoryStream();
            await stream.AsStreamForRead().CopyToAsync(memory).ConfigureAwait(false);
            return memory.ToArray();
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<CanvasBitmap?> PictureAsync(CanvasDevice device, string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (Pictures.TryGetValue(path, out var kept)) return kept;
        try
        {
            var bitmap = await CanvasBitmap.LoadAsync(device, path).AsTask().ConfigureAwait(false);
            if (Pictures.Count >= 24)
            {
                foreach (var old in Pictures.Values) old.Dispose();
                Pictures.Clear();
            }
            Pictures[path] = bitmap;
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Draws the background; true when it's a picture rather than flat colour.</summary>
    private static bool DrawBackdrop(CanvasDrawingSession ds, CoverDesign design, IReadOnlyList<CanvasBitmap?> bitmaps)
    {
        if (design.HasPicture && bitmaps.Any(b => b is not null))
        {
            ds.Clear(Paint(design.Colour));
            if (design.Backdrop == CoverBackdrop.Grid)
            {
                var n = design.GridSize;
                var cell = Side / n;
                for (var i = 0; i < Math.Min(bitmaps.Count, n * n); i++)
                {
                    if (bitmaps[i] is not { } tile) continue;
                    var bounds = tile.Size;
                    var side = Math.Min(bounds.Width, bounds.Height);
                    var from = new Windows.Foundation.Rect((bounds.Width - side) / 2, (bounds.Height - side) / 2, side, side);
                    // A hair of overlap so no seam of background shows between cells.
                    ds.DrawImage(tile, new Windows.Foundation.Rect(i % n * cell, i / n * cell, cell + 0.5, cell + 0.5), from);
                }
                MadePlaylistCover.FadeBottom(ds, Side);
            }
            else
            {
                MadePlaylistCover.DrawPhoto(ds, bitmaps[0]!, Side);
            }
            if (design.TextColour is null && design.Place == CoverTextPlace.Top) ShadeTop(ds, 0.55f);
            else if (design.TextColour is null && design.Label.Trim().Length > 0) ShadeTop(ds, 0.3f);
            if (design.PhotoShade > 0) ds.FillRectangle(0, 0, Side, Side, Color.FromArgb((byte)Math.Round(design.PhotoShade * 255), 0, 0, 0));
            return true;
        }
        if (design.Backdrop != CoverBackdrop.Gradient)
        {
            ds.Clear(Paint(design.Colour));
            return false;
        }
        var stops = new[]
        {
            new CanvasGradientStop { Position = 0, Color = Paint(design.Colour) },
            new CanvasGradientStop { Position = 1, Color = Paint(design.GradientTo) },
        };
        if (design.Gradient == CoverGradient.Glow)
        {
            ds.Clear(Paint(design.GradientTo));
            using var glow = new CanvasRadialGradientBrush(ds, stops)
            {
                Center = new Vector2(Side * 0.3f, Side * 0.3f),
                RadiusX = Side * 0.95f,
                RadiusY = Side * 0.95f,
            };
            ds.FillRectangle(0, 0, Side, Side, glow);
            return false;
        }
        var end = design.Gradient switch
        {
            CoverGradient.Down => new Vector2(0, Side),
            CoverGradient.Across => new Vector2(Side, 0),
            _ => new Vector2(Side, Side),
        };
        using var brush = new CanvasLinearGradientBrush(ds, stops) { StartPoint = Vector2.Zero, EndPoint = end };
        ds.FillRectangle(0, 0, Side, Side, brush);
        return false;
    }

    // A light shade from the top, so a label, or a name placed at the top, stays readable on a bright photo.
    private static void ShadeTop(CanvasDrawingSession ds, float depth)
    {
        var stops = new[]
        {
            new CanvasGradientStop { Position = 0f, Color = Color.FromArgb(110, 0, 0, 0) },
            new CanvasGradientStop { Position = 1f, Color = Color.FromArgb(0, 0, 0, 0) },
        };
        using var brush = new CanvasLinearGradientBrush(ds, stops) { StartPoint = Vector2.Zero, EndPoint = new Vector2(0, Side * depth) };
        ds.FillRectangle(0, 0, Side, Side * depth, brush);
    }

    private static void DrawGraphic(CanvasDrawingSession ds, PlacedGraphic placed)
    {
        if (CoverGraphics.Find(placed.Key) is not { } graphic) return;
        using var svg = CanvasSvgDocument.LoadFromXml(ds.Device, CoverGraphics.Svg(graphic, placed.Colour, placed.Filled));
        var size = (float)(placed.Size * Side);
        var centre = new Vector2((float)(placed.X * Side), (float)(placed.Y * Side));
        var before = ds.Transform;
        ds.Transform = Matrix3x2.CreateRotation((float)(placed.Rotation * Math.PI / 180), centre) * before;
        ds.DrawSvg(svg, new Windows.Foundation.Size(size, size), centre.X - size / 2, centre.Y - size / 2);
        ds.Transform = before;
    }

    // A dashed box round the graphic being changed, on the preview only.
    private static void DrawHighlight(CanvasDrawingSession ds, PlacedGraphic placed, uint ink)
    {
        var size = (float)(Math.Max(placed.Size, 0.08) * Side) + 24;
        var centre = new Vector2((float)(placed.X * Side), (float)(placed.Y * Side));
        using var style = new CanvasStrokeStyle { DashStyle = CanvasDashStyle.Dash, LineJoin = CanvasLineJoin.Round };
        var before = ds.Transform;
        ds.Transform = Matrix3x2.CreateRotation((float)(placed.Rotation * Math.PI / 180), centre) * before;
        ds.DrawRoundedRectangle(centre.X - size / 2, centre.Y - size / 2, size, size, 16, 16, Paint(ink, 220), 5, style);
        ds.Transform = before;
    }

    /// <summary>
    /// The label and name where the house covers put them (<see cref="CoverType"/>); at 100% in Sans they match a Made by Meloday cover.
    /// Returns the name's last baseline, which the left bar lines up with.
    /// </summary>
    private static float? DrawWords(CanvasDrawingSession ds, CoverDesign design, uint rgb)
    {
        var ink = Paint(rgb);
        var family = FontFamily(design.Font);
        var label = design.Label.Trim();
        if (label.Length > 0)
        {
            var box = (float)CoverType.LabelWidth;
            using var layout = Fit(ds, label, family, CoverType.LabelWeight, CoverType.LabelSize, CoverType.LabelLine / CoverType.LabelSize,
                CoverType.LabelBaseline / CoverType.LabelSize, CanvasHorizontalAlignment.Right, CanvasVerticalAlignment.Top, box, (float)CoverType.BoxHeight, CoverType.LabelLines);
            ds.DrawTextLayout(layout, new Vector2(Side - (float)CoverType.LabelRight - box, (float)CoverType.LabelTop), ink);
        }

        var name = design.Title.Trim();
        if (name.Length == 0) return null;
        var weight = design.Bold ? CoverType.NameWeight : Microsoft.UI.Text.FontWeights.Normal;
        var size = CoverType.NameSize * design.TextScale;
        var lines = Math.Max(CoverType.NameLines, (int)Math.Floor(CoverType.NameLines / design.TextScale));
        var left = (float)CoverType.NameLeft;
        var height = (float)CoverType.BoxHeight;
        var (width, align, valign, top) = design.Place switch
        {
            CoverTextPlace.Top => ((float)CoverType.NameWidth, CanvasHorizontalAlignment.Left, CanvasVerticalAlignment.Top,
                design.Mark || label.Length > 0 ? CoverSymbol.Top + CoverSymbol.Height + 70 : (float)CoverType.NameBottom),
            CoverTextPlace.Middle => (Side - left * 2, CanvasHorizontalAlignment.Center, CanvasVerticalAlignment.Center, (Side - height) / 2),
            _ => ((float)CoverType.NameWidth, CanvasHorizontalAlignment.Left, CanvasVerticalAlignment.Bottom, Side - (float)(CoverType.NameBottom + CoverType.BoxHeight)),
        };
        using var text = Fit(ds, name, family, weight, size, CoverType.NameLine / CoverType.NameSize, CoverType.NameBaseline / CoverType.NameSize,
            align, valign, width, height, lines);
        ds.DrawTextLayout(text, new Vector2(left, top), ink);
        return Side - (float)CoverType.NameBottom - (float)((CoverType.NameLine - CoverType.NameBaseline) / CoverType.NameSize) * text.DefaultFontSize;
    }

    // As the house covers do: the chosen size, or the largest that keeps every word on one line and the lines within the limit.
    private static CanvasTextLayout Fit(CanvasDrawingSession ds, string text, string family, Windows.UI.Text.FontWeight weight, double usual, double lineRatio,
        double baselineRatio, CanvasHorizontalAlignment align, CanvasVerticalAlignment valign, float width, float height, int maxLines)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        CanvasTextFormat Format(double size) => new()
        {
            FontFamily = family,
            FontSize = (float)size,
            FontWeight = weight,
            HorizontalAlignment = align,
            VerticalAlignment = valign,
            WordWrapping = CanvasWordWrapping.Wrap,
            LineSpacing = (float)(size * lineRatio),
            LineSpacingBaseline = (float)(size * baselineRatio),
        };
        bool Fits(double size)
        {
            using var format = Format(size);
            using (var whole = new CanvasTextLayout(ds, text, format, width, 100000f))
                if (whole.LineMetrics.Length > maxLines || whole.LayoutBounds.Height > height) return false;
            foreach (var word in words)
            {
                using var one = new CanvasTextLayout(ds, word, format, 100000f, 1000f);
                if (one.LayoutBounds.Width > width + 0.5) return false;
            }
            return true;
        }
        using var chosen = Format(CoverFit.Size(usual, Fits));
        return new CanvasTextLayout(ds, text, chosen, width, height);
    }

    private static Color Paint(uint rgb, byte alpha = 255) => Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
