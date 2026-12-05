using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MelodayMusic.Controls;

// A holographic sticker made from an album cover (rounded square) or artist photo (round): the picture under a
// foil border and sheen. Two foils that catch the light differently sit one over the other, and the top one fades
// in as the pointer crosses the sticker, so the colours shift like real foil being tilted. The proportions match
// the foil art drawn by dev/stickers/export_stickers.py.
public sealed partial class HoloSticker : Grid
{
    private const double Window = 0.86;           // the picture's share of the sticker's width
    private const double WindowCorner = 0.1196;   // the square window's corner, as a share of the sticker's width
    private readonly ArtworkImage _art = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Image _foil = new();
    private readonly Image _tilt = new() { Opacity = 0.35, OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(220) } };
    private bool _built;

    public HoloSticker()
    {
        IsHitTestVisible = true;
        Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Children.Add(_art);
        Children.Add(_foil);
        Children.Add(_tilt);
        Loaded += (_, _) => Build();
        PointerMoved += OnPointerMoved;
        PointerExited += (_, _) => _tilt.Opacity = 0.35;
    }

    public static readonly DependencyProperty ArtProperty = DependencyProperty.Register(nameof(Art), typeof(string), typeof(HoloSticker),
        new PropertyMetadata(null, (d, _) => ((HoloSticker)d)._art.SourcePath = ((HoloSticker)d).Art));

    public string? Art
    {
        get => (string?)GetValue(ArtProperty);
        set => SetValue(ArtProperty, value);
    }

    public bool Round { get; set; }

    public double Size { get; set; } = 144;

    private void Build()
    {
        if (_built) return;
        _built = true;
        Width = Height = Size;
        var inner = Size * Window;
        _art.Width = _art.Height = inner;
        _art.DecodeSize = (int)(inner * 2);
        _art.SourcePath = Art;
        _art.ArtworkCornerRadius = new CornerRadius(Round ? inner / 2 : Size * WindowCorner);
        _art.PlaceholderIcon = Round ? "User" : "Disc3";
        var name = Round ? "HoloRound" : "HoloSquare";
        _foil.Source = Foil($"{name}A");
        _tilt.Source = Foil($"{name}B");
        _foil.Width = _foil.Height = _tilt.Width = _tilt.Height = Size;
    }

    private BitmapImage Foil(string name) =>
        new(new Uri($"ms-appx:///Assets/Stickers/{name}.png")) { DecodePixelWidth = (int)Size, DecodePixelType = DecodePixelType.Logical };

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (ActualWidth <= 0) return;
        var at = e.GetCurrentPoint(this).Position;
        var t = (at.X / ActualWidth * 0.65) + (at.Y / ActualHeight * 0.35);
        _tilt.Opacity = Math.Clamp(t, 0, 1);
    }
}
