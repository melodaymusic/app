using System.Numerics;
using MelodayMusic.Core.Artwork;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MelodayMusic.Controls;

// The sticker album's page: a soft wash of the lighter Meloday palette shades with a fine grain over it, like
// matte album paper. The grain is a small seamless tile laid edge to edge, every copy sharing one decoded image: one
// surface the size of a long page was too big for the GPU. 256 x 256 is a whole number of pixels at every common
// display scale, so the tiles meet without a seam.
public sealed partial class AlbumBackground : Grid
{
    private const double Tile = 256;
    private static readonly Uri GrainUri = new("ms-appx:///Assets/Stickers/Grain.png");
    private readonly BitmapImage _grain = new() { UriSource = GrainUri };
    private readonly Canvas _tiles = new() { IsHitTestVisible = false };
    private CompositionRoundedRectangleGeometry? _corners;
    private int _columns, _rows;

    // The page's corner radius. The page rounds its own corners: a parent's corner radius doesn't clip children.
    public double Radius { get; set; }

    public AlbumBackground()
    {
        IsHitTestVisible = false;
        UseLayoutRounding = true;
        Background = Wash();
        Children.Add(Glow("Apricot", 0.15, 0.1, 0.55));
        Children.Add(Glow("Cornflower", 0.9, 0.35, 0.5));
        Children.Add(Glow("Mint", 0.2, 0.8, 0.5));
        Children.Add(_tiles);
        SizeChanged += (_, e) => Fill(e.NewSize.Width, e.NewSize.Height);
    }

    private static Windows.UI.Color Light(string family, byte alpha = 255)
    {
        var rgb = MelodayPalette.Families.First(f => f.Name == family).Lighter;
        return Windows.UI.Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    private static LinearGradientBrush Wash()
    {
        var brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
        brush.GradientStops.Add(new GradientStop { Color = Light("Dusty Pink"), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Light("Soft Lilac"), Offset = 0.35 });
        brush.GradientStops.Add(new GradientStop { Color = Light("Sky Blue"), Offset = 0.7 });
        brush.GradientStops.Add(new GradientStop { Color = Light("Turquoise"), Offset = 1 });
        return brush;
    }

    // A soft round glow of one palette colour, centred at (x, y) as fractions of the page.
    private static Border Glow(string family, double x, double y, double radius)
    {
        var brush = new RadialGradientBrush
        {
            Center = new Windows.Foundation.Point(x, y), GradientOrigin = new Windows.Foundation.Point(x, y),
            RadiusX = radius, RadiusY = radius * 0.8, MappingMode = BrushMappingMode.RelativeToBoundingBox,
        };
        brush.GradientStops.Add(new GradientStop { Color = Light(family, 150), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Light(family, 0), Offset = 1 });
        return new Border { Background = brush, IsHitTestVisible = false };
    }

    private void Round(double width, double height)
    {
        if (_corners is null)
        {
            var visual = ElementCompositionPreview.GetElementVisual(this);
            _corners = visual.Compositor.CreateRoundedRectangleGeometry();
            visual.Clip = visual.Compositor.CreateGeometricClip(_corners);
        }
        _corners.Size = new Vector2((float)width, (float)height);
        _corners.CornerRadius = new Vector2((float)Radius);
    }

    private void Fill(double width, double height)
    {
        Round(width, height);
        var columns = (int)Math.Ceiling(width / Tile);
        var rows = (int)Math.Ceiling(height / Tile);
        if (columns == _columns && rows == _rows) return;
        (_columns, _rows) = (columns, rows);
        _tiles.Children.Clear();
        for (var y = 0; y < rows; y++)
        {
            for (var x = 0; x < columns; x++)
            {
                var tile = new Image { Source = _grain, Width = Tile, Height = Tile, Stretch = Stretch.Fill };
                Canvas.SetLeft(tile, x * Tile);
                Canvas.SetTop(tile, y * Tile);
                _tiles.Children.Add(tile);
            }
        }
    }
}
