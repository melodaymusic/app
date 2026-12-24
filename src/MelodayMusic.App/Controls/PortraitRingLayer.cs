using MelodayMusic.Core.Covers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace MelodayMusic.Controls;

public sealed class PortraitRingLayer : Grid
{
    private readonly SolidColorBrush _ink = new();

    public PortraitRingLayer()
    {
        Width = Height = 1000;
        IsHitTestVisible = false;
        var rings = new GeometryGroup { FillRule = FillRule.EvenOdd };
        foreach (var (outer, inner) in PortraitRings.Bands)
        {
            rings.Children.Add(Circle(outer));
            rings.Children.Add(Circle(inner));
        }
        Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = rings, Fill = _ink });
        SetGround(0x2A2930);
    }

    private static EllipseGeometry Circle(double radius) => new() { Center = new Point(500, 500), RadiusX = radius, RadiusY = radius };

    internal void SetGround(uint rgb)
    {
        var ink = PortraitRings.Colour(rgb);
        _ink.Color = Windows.UI.Color.FromArgb(255, (byte)(ink >> 16), (byte)(ink >> 8), (byte)ink);
    }
}
