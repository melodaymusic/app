using MelodayMusic.Core;
using MelodayMusic.Core.Artwork;
using MelodayMusic.Core.Covers;
using MelodayMusic.Core.Playlists;
using Microsoft.Extensions.Logging;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Windows.Foundation;
using Windows.UI;

namespace MelodayMusic.Services;

/// <summary>
/// A month's cover in Monthly Replay, set like every generated cover: the mark top left, the year top right, the month bottom left
/// and the edge bars, over a photo of one of the month's top artists, or a flat colour when there's no photo.
/// </summary>
public static class ReplayCover
{
    internal const int Version = 2;
    private const float Size = 1000;
    private static string Folder => Path.Combine(AppPaths.Root, "made", "replay");

    public static async Task<string?> RenderAsync(int year, int month, CoverPhoto? photo, ILogger log)
    {
        var name = $"cover-{year:0000}-{month:00}";
        var which = photo is null ? "flat" : "p" + MadePlaylists.Stable(photo.Artist + "|" + photo.Path).ToString("x8");
        var path = Path.Combine(Folder, $"{name}-{which}-v{Version}.png");
        if (File.Exists(path)) return path;
        try
        {
            Directory.CreateDirectory(Folder);
            // Without a photo, as when Plex is away, the cover this month already has stays.
            if (photo is null && Directory.EnumerateFiles(Folder, $"{name}-*-v{Version}.png").FirstOrDefault() is { } kept) return kept;
            var device = CanvasDevice.GetSharedDevice();
            using var picture = photo is null ? null : await MadePlaylistCover.LoadAsync(device, photo.Path, log);
            if (photo is not null && picture is null) return await RenderAsync(year, month, null, log);

            var ground = Ground(year, month);
            using var target = new CanvasRenderTarget(device, Size, Size, 96);
            using (var ds = target.CreateDrawingSession())
            {
                if (picture is null) ds.Clear(Color.FromArgb(255, (byte)(ground >> 16), (byte)(ground >> 8), (byte)ground));
                else MadePlaylistCover.DrawPhoto(ds, picture, Size);
            }
            var edge = picture is null ? CoverEdge.Colour(ground) : MadePlaylistCover.EdgeColour(device, picture);
            var topRight = GenreCoverArt.Average(target, new Rect(Size * 0.68, Size * 0.05, Size * 0.26, Size * 0.1));
            using (var ds = target.CreateDrawingSession())
            {
                var ink = GenreCoverArt.Ink(topRight);
                if (picture is not null && ink.R == 255) ShadeTop(ds);
                MelodayCover.DrawLabels(ds, year.ToString(System.Globalization.CultureInfo.InvariantCulture), string.Empty, Size, Size, log, ink);
                var baseline = MelodayCover.DrawTitleBottomLeft(ds, System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(month), Size, log);
                CoverEdges.DrawIn(ds, edge, Size, baseline);
            }
            CoverSymbol.Draw(target, edge);
            await target.SaveAsync(path, CanvasBitmapFileFormat.Png);
            foreach (var old in Directory.EnumerateFiles(Folder, $"{name}-*.png"))
            {
                if (string.Equals(old, path, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(old); } catch (IOException) { }
            }
            return path;
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "The Replay cover for {Year}-{Month} couldn't be drawn", year, month);
            return null;
        }
    }

    // Artist photos are busiest up here, so a white year gets a light shade behind it, like the one under the month.
    private static void ShadeTop(CanvasDrawingSession ds)
    {
        using var brush = new CanvasLinearGradientBrush(ds, Color.FromArgb(130, 0, 0, 0), Color.FromArgb(0, 0, 0, 0))
        {
            StartPoint = default,
            EndPoint = new System.Numerics.Vector2(0, Size * 0.3f),
        };
        ds.FillRectangle(0, 0, Size, Size * 0.3f, brush);
    }

    private static uint Ground(int year, int month) =>
        MelodayPalette.ForWhiteText(MelodayPalette.Families[(year * 12 + month) % MelodayPalette.Families.Count].Original);
}
