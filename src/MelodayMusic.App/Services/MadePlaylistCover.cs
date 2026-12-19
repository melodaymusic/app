using MelodayMusic.Core;
using MelodayMusic.Core.Covers;
using MelodayMusic.Core.Playlists;
using Microsoft.Extensions.Logging;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Windows.UI;

namespace MelodayMusic.Services;

/// <summary>The photo of the artist a Made by Meloday playlist starts with, kept as a local file.</summary>
public sealed record CoverPhoto(string Artist, string Path);

/// <summary>
/// A Made by Meloday cover: the first artist's photo with the name and edge bars (<see cref="PhotoColour"/>), or a flat colour.
/// </summary>
public static class MadePlaylistCover
{
    internal const int Version = 17;
    private static string Folder => Path.Combine(AppPaths.Root, "made");

    public static async Task<string?> RenderAsync(PlaylistRecipe recipe, CoverPhoto? photo, ILogger log)
    {
        var ground = MadePlaylists.CoverColour(recipe);
        var which = photo is null ? $"{ground:x6}" : "p" + MadePlaylists.Stable(photo.Artist + "|" + photo.Path).ToString("x8");
        // Birthday and weather playlists keep their id when their title changes (a new birthday, the rain stopping), so the title
        // is part of the name and gets its own cover.
        if (BirthdayPlaylists.Is(recipe) || recipe.Shelf == PlaylistShelf.Weather) which += "-t" + MadePlaylists.Stable(recipe.Title).ToString("x8");
        var path = Path.Combine(Folder, $"cover-{recipe.Id}-{which}-v{Version}.png");
        if (File.Exists(path)) return path;
        try
        {
            Directory.CreateDirectory(Folder);
            const float size = 1000;
            var device = CanvasDevice.GetSharedDevice();
            using var picture = photo is null ? null : await LoadAsync(device, photo.Path, log);
            using var target = new CanvasRenderTarget(device, size, size, 96);
            uint accent;
            using (var ds = target.CreateDrawingSession())
            {
                if (picture is null)
                {
                    ds.Clear(Color.FromArgb(255, (byte)(ground >> 16), (byte)(ground >> 8), (byte)ground));
                    var baseline = MelodayCover.DrawTitleBottomLeft(ds, recipe.Title, size, log);
                    CoverEdges.Draw(ds, ground, size, baseline);
                    accent = CoverEdge.Colour(ground);
                }
                else
                {
                    var edge = EdgeColour(device, picture);
                    DrawPhoto(ds, picture, size);
                    var baseline = MelodayCover.DrawTitleBottomLeft(ds, recipe.Title, size, log);
                    CoverEdges.DrawIn(ds, edge, size, baseline);
                    accent = edge;
                }
            }
            CoverSymbol.Draw(target, accent);
            await target.SaveAsync(path, CanvasBitmapFileFormat.Png);
            foreach (var old in Directory.EnumerateFiles(Folder, $"cover-{recipe.Id}-*.png"))
            {
                if (string.Equals(old, path, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(old); } catch (IOException) { }
            }
            return path;
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "The cover for {Playlist} couldn't be drawn", BirthdayPlaylists.LogName(recipe));
            return null;
        }
    }

    internal const int ZodiacVersion = 2;

    /// <summary>
    /// The cover for a Stars or Season playlist: the sign's illustration centred on its own background, small enough that a
    /// two-line name fits underneath, with the usual edge bars and mark. Null when the art is missing, and the usual cover is drawn.
    /// </summary>
    public static async Task<string?> RenderZodiacAsync(PlaylistRecipe recipe, ZodiacSign sign, ILogger log)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "Assets", "Zodiac", sign.Name.ToLowerInvariant() + ".png");
        if (!File.Exists(source)) return null;
        var path = Path.Combine(Folder, $"cover-{recipe.Id}-z{sign.Name.ToLowerInvariant()}-t{MadePlaylists.Stable(recipe.Title):x8}-v{Version}.{ZodiacVersion}.png");
        if (File.Exists(path)) return path;
        try
        {
            Directory.CreateDirectory(Folder);
            const float size = 1000, art = 620;
            var device = CanvasDevice.GetSharedDevice();
            using var picture = await CanvasBitmap.LoadAsync(device, source);
            using var target = new CanvasRenderTarget(device, size, size, 96);
            var full = new Windows.Foundation.Rect(0, 0, picture.SizeInPixels.Width, picture.SizeInPixels.Height);
            uint ground;
            using (var ds = target.CreateDrawingSession())
                ds.DrawImage(picture, new Windows.Foundation.Rect(0, 0, size, size), full, 1f, CanvasImageInterpolation.HighQualityCubic);
            // The art sits on one flat colour; its corners give the colour to fill the rest of the cover with.
            ground = GenreCoverArt.Average(target, new Windows.Foundation.Rect(8, 8, 40, 40));
            using (var ds = target.CreateDrawingSession())
            {
                ds.Clear(Color.FromArgb(255, (byte)(ground >> 16), (byte)(ground >> 8), (byte)ground));
                ds.DrawImage(picture, new Windows.Foundation.Rect((size - art) / 2, (size - art) / 2, art, art), full, 1f, CanvasImageInterpolation.HighQualityCubic);
                var baseline = MelodayCover.DrawLabels(ds, string.Empty, recipe.Title, size, size, log, GenreCoverArt.Ink(ground), nameLines: 2);
                CoverEdges.Draw(ds, ground, size, baseline);
            }
            CoverSymbol.Draw(target, CoverEdge.Colour(ground));
            await target.SaveAsync(path, CanvasBitmapFileFormat.Png);
            foreach (var old in Directory.EnumerateFiles(Folder, $"cover-{recipe.Id}-*.png"))
            {
                if (string.Equals(old, path, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(old); } catch (IOException) { }
            }
            return path;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "The zodiac cover for {Playlist} couldn't be drawn", BirthdayPlaylists.LogName(recipe));
            return null;
        }
    }

    /// <summary>Deletes the covers drawn for these playlists, such as the birthday ones once the birthday is removed.</summary>
    public static void Forget(IEnumerable<string> ids)
    {
        if (!Directory.Exists(Folder)) return;
        foreach (var id in ids)
            foreach (var file in Directory.EnumerateFiles(Folder, $"cover-{id}-*.png"))
            {
                try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
    }

    internal static async Task<CanvasBitmap?> LoadAsync(CanvasDevice device, string path, ILogger log)
    {
        try
        {
            return await CanvasBitmap.LoadAsync(device, path);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            log.LogInformation("The artist photo for a cover couldn't be read ({Message}); using the colour cover", ex.Message);
            return null;
        }
    }

    /// <summary>The photo shrunk to 120 pixels square, as the colour picker wants it.</summary>
    internal static uint EdgeColour(CanvasDevice device, CanvasBitmap picture)
    {
        const int side = 120;
        using var small = new CanvasRenderTarget(device, side, side, 96);
        using (var ds = small.CreateDrawingSession()) DrawPhoto(ds, picture, side, fade: false);
        return PhotoColour.Pick(small.GetPixelBytes(), side, side);
    }

    /// <summary>The photo filling the square, centred, with a dark fade at the foot so the white name reads on any photo.</summary>
    internal static void DrawPhoto(CanvasDrawingSession ds, CanvasBitmap picture, float size, bool fade = true)
    {
        var bounds = picture.Size;
        var side = Math.Min(bounds.Width, bounds.Height);
        var from = new Windows.Foundation.Rect((bounds.Width - side) / 2, (bounds.Height - side) / 2, side, side);
        ds.DrawImage(picture, new Windows.Foundation.Rect(0, 0, size, size), from);
        if (fade) FadeBottom(ds, size);
    }

    /// <summary>The darkening toward the bottom of a picture cover that keeps the name readable.</summary>
    internal static void FadeBottom(CanvasDrawingSession ds, float size)
    {
        var stops = new[]
        {
            new CanvasGradientStop { Position = 0f, Color = Color.FromArgb(0, 0, 0, 0) },
            new CanvasGradientStop { Position = 0.55f, Color = Color.FromArgb(40, 0, 0, 0) },
            new CanvasGradientStop { Position = 1f, Color = Color.FromArgb(175, 0, 0, 0) },
        };
        using var brush = new CanvasLinearGradientBrush(ds, stops)
        {
            StartPoint = new System.Numerics.Vector2(0, size * 0.42f),
            EndPoint = new System.Numerics.Vector2(0, size),
        };
        ds.FillRectangle(0, 0, size, size, brush);
    }
}
