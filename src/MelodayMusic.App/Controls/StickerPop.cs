using MelodayMusic.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace MelodayMusic.Controls;

// A sticker landing in the album: it pops in a little bigger than its size, then settles back down.
public static class StickerPop
{
    public static void Play(UIElement element, TimeSpan delay, double from = 0.55, double peak = 1.12, double milliseconds = 460)
    {
        if (!Motion.IsEnabled)
        {
            element.Opacity = 1;
            return;
        }
        var scale = new ScaleTransform { ScaleX = from, ScaleY = from };
        element.RenderTransform = scale;
        element.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        element.Opacity = 0;

        var board = new Storyboard { BeginTime = delay };
        var total = TimeSpan.FromMilliseconds(milliseconds);
        foreach (var property in new[] { "ScaleX", "ScaleY" })
        {
            var grow = new DoubleAnimationUsingKeyFrames();
            grow.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = from });
            grow.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = total * 0.55, Value = peak, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            grow.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = total, Value = 1, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
            Storyboard.SetTarget(grow, scale);
            Storyboard.SetTargetProperty(grow, property);
            board.Children.Add(grow);
        }
        var fade = new DoubleAnimation { From = 0, To = 1, Duration = total * 0.35 };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, "Opacity");
        board.Children.Add(fade);
        board.Completed += (_, _) => element.Opacity = 1;
        board.Begin();
    }
}
