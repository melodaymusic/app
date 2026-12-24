using MelodayMusic.Core.Covers;
using MelodayMusic.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MelodayMusic.Controls;

public sealed partial class CoverSymbolLayer : Grid
{
    private readonly MelodayMark _symbol = new()
    {
        Width = CoverSymbol.Width,
        Height = CoverSymbol.Height,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(CoverSymbol.Left, CoverSymbol.Top, 0, 0),
    };

    public CoverSymbolLayer()
    {
        IsHitTestVisible = false;
        Children.Add(new Viewbox
        {
            Stretch = Stretch.UniformToFill,
            Child = new Grid { Width = 1000, Height = 1000, Children = { _symbol } },
        });
    }

    /// <summary>Raised with the cover's accent whenever it changes, so the edge bars can follow it.</summary>
    internal event Action<uint>? AccentChanged;

    /// <summary>
    /// Sets the ground the mark sits on. The mark takes the cover's accent, the edge bars' colour, moved only as far as it
    /// takes to show on this ground (<see cref="CoverContrast.Mark(uint, uint)"/>); the edge bars keep the accent itself.
    /// </summary>
    internal void SetGround(uint rgb) => SetColour(CoverEdge.Colour(rgb), rgb);

    internal void SetColour(uint accent, uint? ground = null)
    {
        var ink = ground is { } under ? CoverContrast.Mark(accent, under) : accent;
        var brush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, (byte)(ink >> 16), (byte)(ink >> 8), (byte)ink));
        _symbol.Foreground = brush;
        AccentChanged?.Invoke(accent);
    }

    /// <summary>A station's mark and edge bars take the colour of its moving wave.</summary>
    internal void SetStation(MelodayMusic.Core.Models.Station station)
    {
        var ground = StationColours.Ground(station);
        SetColour(MelodayMusic.Core.Radio.StationWave.Highlight(ground), ground);
    }
}
