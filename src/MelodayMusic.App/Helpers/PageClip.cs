using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace MelodayMusic.Helpers;

public static class PageClip
{
    private sealed class Extension
    {
        public double Left;
        public RectangleGeometry Geometry { get; } = new();
    }

    private static readonly ConditionalWeakTable<ScrollViewer, Extension> Extended = [];

    public static void Extend(ScrollViewer page, double left)
    {
        if (!double.IsFinite(left) || left < 0) return;
        var extension = Extended.GetValue(page, viewer =>
        {
            var value = new Extension();
            viewer.SizeChanged += (_, _) => Fit(viewer, value);
            return value;
        });
        extension.Left = left;
        ScrollViewer.SetCanContentRenderOutsideBounds(page, true);
        // WinUI owns the ScrollViewer's composition peer. Overwriting its Visual.Clip while rows
        // are realised can leave its child insertion order invalid and fail fast during rendering.
        // A XAML clip lets WinUI maintain that peer and keeps the same extended left boundary.
        page.Clip = extension.Geometry;
        Fit(page, extension);
    }

    private static void Fit(FrameworkElement page, Extension extension)
    {
        if (page.ActualWidth <= 0 || page.ActualHeight <= 0) return;
        extension.Geometry.Rect = new Rect(-extension.Left, 0, page.ActualWidth + extension.Left, page.ActualHeight);
    }
}
