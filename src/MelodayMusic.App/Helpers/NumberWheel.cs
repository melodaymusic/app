using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace MelodayMusic.Helpers;

/// <summary>
/// Keeps the mouse wheel for scrolling. A focused NumberBox steps its value on every wheel notch, so scrolling a
/// page or dialog past one quietly changed the number; with this the step is undone and the page scrolls instead.
/// Typing and the spin buttons still change the value.
/// </summary>
public static class NumberWheel
{
    public static readonly DependencyProperty ScrollsPageProperty = DependencyProperty.RegisterAttached(
        "ScrollsPage", typeof(bool), typeof(NumberWheel), new PropertyMetadata(false, Changed));
    public static bool GetScrollsPage(DependencyObject item) => (bool)item.GetValue(ScrollsPageProperty);
    public static void SetScrollsPage(DependencyObject item, bool value) => item.SetValue(ScrollsPageProperty, value);

    private const double PixelsPerNotch = 48;

    private static void Changed(DependencyObject item, DependencyPropertyChangedEventArgs args)
    {
        if (item is not NumberBox box || args.NewValue is not true) return;
        // The value before a change made during the current input event; cleared once the event has been handled.
        double? before = null;
        var reverting = false;
        box.ValueChanged += (_, e) =>
        {
            if (reverting || before is not null) return;
            before = e.OldValue;
            box.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => before = null);
        };
        // The NumberBox steps the value in its own wheel handler, which runs first and marks the event handled.
        box.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, e) =>
        {
            if (!e.Handled) return;
            if (before is { } old)
            {
                reverting = true;
                box.Value = old;
                reverting = false;
                before = null;
            }
            if (Scroller(box) is { } scroller)
            {
                var delta = e.GetCurrentPoint(box).Properties.MouseWheelDelta;
                scroller.ChangeView(null, Math.Max(0, scroller.VerticalOffset - delta / 120.0 * PixelsPerNotch), null);
            }
        }), handledEventsToo: true);
    }

    private static ScrollViewer? Scroller(DependencyObject item)
    {
        for (var node = VisualTreeHelper.GetParent(item); node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is ScrollViewer { VerticalScrollMode: not ScrollMode.Disabled } scroller && scroller.ScrollableHeight > 0) return scroller;
        return null;
    }
}
