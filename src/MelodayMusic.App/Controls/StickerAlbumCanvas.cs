using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace MelodayMusic.Controls;

// Something in the sticker album: a listening sticker, or a holographic one made from an album cover or artist photo.
public sealed record AlbumSticker(string Key, string Label, string? Image, string? Art, StickerShape Shape);

public enum StickerShape
{
    Sticker,
    AlbumHolo,
    ArtistHolo,
}

// The sticker album: your stickers scattered over the page with no text, a tooltip saying what each one is, and room
// to drag them wherever you like. Positions are kept as fractions of the page's width, so the layout keeps its shape when the
// window changes size. Arrow keys move the focused sticker; Enter opens it.
public sealed partial class StickerAlbumCanvas : Canvas
{
    public const double StickerSize = 132;
    private const double Gutter = 24;
    private const double DragStart = 4;
    private const double KeyStep = 12, KeyStepLarge = 48;
    private static readonly TimeSpan PopStep = TimeSpan.FromMilliseconds(30), PopLongest = TimeSpan.FromMilliseconds(1000);

    private readonly Dictionary<string, FrameworkElement> _elements = new(StringComparer.Ordinal);
    private IReadOnlyList<AlbumSticker> _stickers = [];
    private Dictionary<string, (double X, double Y)> _spots = new(StringComparer.Ordinal);
    private FrameworkElement? _dragging;
    private Windows.Foundation.Point _pressedAt, _grabOffset;
    private bool _moved;
    private int _top = 1;

    public StickerAlbumCanvas()
    {
        SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 0.5) Place();
        };
    }

    // Raised with a sticker's key when it's clicked or Enter is pressed on it.
    public event EventHandler<string>? StickerInvoked;

    // Raised when the arrangement changes, with every position the user has set (fractions of the page's width).
    public event EventHandler<IReadOnlyDictionary<string, (double X, double Y)>>? SpotsChanged;

    public void Show(IReadOnlyList<AlbumSticker> stickers, IReadOnlyDictionary<string, (double X, double Y)> spots, bool pop)
    {
        _stickers = stickers;
        _spots = new Dictionary<string, (double X, double Y)>(spots, StringComparer.Ordinal);
        var keep = stickers.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in _elements.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            Children.Remove(_elements[gone]);
            _elements.Remove(gone);
        }
        var index = 0;
        foreach (var sticker in stickers)
        {
            if (!_elements.ContainsKey(sticker.Key))
            {
                var element = Create(sticker);
                _elements[sticker.Key] = element;
                Children.Add(element);
                if (pop) StickerPop.Play(element, PopStep * index < PopLongest ? PopStep * index : PopLongest);
            }
            index++;
        }
        Place();
    }

    public void Tidy()
    {
        _spots.Clear();
        Place();
        SpotsChanged?.Invoke(this, _spots);
    }

    private FrameworkElement Create(AlbumSticker sticker)
    {
        var resources = Application.Current.Resources;
        var face = new Grid { Width = StickerSize, Height = StickerSize, RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5) };
        face.RenderTransform = new RotateTransform { Angle = Tilt(sticker.Key) };
        if (sticker.Shape == StickerShape.Sticker && sticker.Image is { } image)
        {
            face.Children.Add(new Image
            {
                Source = new BitmapImage(new Uri(image)) { DecodePixelWidth = (int)StickerSize, DecodePixelType = DecodePixelType.Logical },
                Width = StickerSize, Height = StickerSize,
            });
        }
        else
        {
            face.Children.Add(new HoloSticker { Art = sticker.Art, Round = sticker.Shape == StickerShape.ArtistHolo, Size = StickerSize });
        }

        var holder = new StickerHolder
        {
            Content = face, IsTabStop = true, UseSystemFocusVisuals = true, Tag = sticker.Key,
            Width = StickerSize, Height = StickerSize, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        ToolTipService.SetToolTip(holder, new ToolTip { Content = sticker.Label });
        AutomationProperties.SetName(holder, sticker.Label);
        AutomationProperties.SetHelpText(holder, "Drag or use the arrow keys to move it. Press Enter to open it.");
        holder.PointerPressed += OnPressed;
        holder.PointerMoved += OnMoved;
        holder.PointerReleased += OnReleased;
        holder.PointerCaptureLost += (_, _) => _dragging = null;
        holder.KeyDown += OnKey;
        return holder;
    }

    // Lays out every sticker: where the user put it, or a loose scatter for ones they haven't moved.
    private void Place()
    {
        var width = ActualWidth;
        if (width <= 0) return;
        var cell = StickerSize + 36;
        var columns = Math.Max(1, (int)((width - Gutter * 2) / cell));
        var spare = (width - Gutter * 2 - columns * cell) / 2;
        double bottom = 0;
        for (var i = 0; i < _stickers.Count; i++)
        {
            var sticker = _stickers[i];
            if (!_elements.TryGetValue(sticker.Key, out var element)) continue;
            double x, y;
            if (_spots.TryGetValue(sticker.Key, out var spot))
            {
                x = spot.X * width;
                y = spot.Y * width;
            }
            else
            {
                var (jx, jy) = Jitter(sticker.Key);
                x = Gutter + spare + (i % columns) * cell + (cell - StickerSize) / 2 + jx * cell * 0.18;
                y = Gutter + (i / columns) * cell + (cell - StickerSize) / 2 + jy * cell * 0.18;
            }
            x = Math.Clamp(x, 0, Math.Max(0, width - StickerSize));
            y = Math.Max(0, y);
            SetLeft(element, x);
            SetTop(element, y);
            bottom = Math.Max(bottom, y + StickerSize);
        }
        Height = Math.Max(StickerSize * 3, bottom + Gutter * 2);
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || !e.GetCurrentPoint(element).Properties.IsLeftButtonPressed) return;
        element.Focus(FocusState.Pointer);
        _dragging = element;
        _moved = false;
        _pressedAt = e.GetCurrentPoint(this).Position;
        _grabOffset = new Windows.Foundation.Point(_pressedAt.X - GetLeft(element), _pressedAt.Y - GetTop(element));
        SetZIndex(element, ++_top);
        element.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragging is null || !ReferenceEquals(sender, _dragging)) return;
        var at = e.GetCurrentPoint(this).Position;
        if (!_moved && Math.Abs(at.X - _pressedAt.X) < DragStart && Math.Abs(at.Y - _pressedAt.Y) < DragStart) return;
        _moved = true;
        Move(_dragging, at.X - _grabOffset.X, at.Y - _grabOffset.Y, save: false);
        e.Handled = true;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragging is null || !ReferenceEquals(sender, _dragging)) return;
        var element = _dragging;
        _dragging = null;
        element.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
        if (_moved) Remember(element);
        else if (element.Tag is string key) StickerInvoked?.Invoke(this, key);
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element) return;
        var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var step = shift ? KeyStepLarge : KeyStep;
        var (dx, dy) = e.Key switch
        {
            VirtualKey.Left => (-step, 0.0),
            VirtualKey.Right => (step, 0.0),
            VirtualKey.Up => (0.0, -step),
            VirtualKey.Down => (0.0, step),
            _ => (0.0, 0.0),
        };
        if (dx != 0 || dy != 0)
        {
            SetZIndex(element, ++_top);
            Move(element, GetLeft(element) + dx, GetTop(element) + dy, save: true);
            e.Handled = true;
        }
        else if (e.Key is VirtualKey.Enter or VirtualKey.Space && element.Tag is string key)
        {
            StickerInvoked?.Invoke(this, key);
            e.Handled = true;
        }
    }

    private void Move(FrameworkElement element, double x, double y, bool save)
    {
        x = Math.Clamp(x, 0, Math.Max(0, ActualWidth - StickerSize));
        y = Math.Max(0, y);
        SetLeft(element, x);
        SetTop(element, y);
        if (y + StickerSize + Gutter * 2 > Height) Height = y + StickerSize + Gutter * 2;
        if (save) Remember(element);
    }

    private void Remember(FrameworkElement element)
    {
        if (element.Tag is not string key || ActualWidth <= 0) return;
        _spots[key] = (GetLeft(element) / ActualWidth, GetTop(element) / ActualWidth);
        SpotsChanged?.Invoke(this, _spots);
    }

    // Each sticker always sits at the same slight angle and offset, so the scatter looks hand-placed but doesn't jump around.
    private static double Tilt(string key) => (Hash(key, 1) - 0.5) * 18;

    private static (double X, double Y) Jitter(string key) => (Hash(key, 2) - 0.5, Hash(key, 3) - 0.5);

    private static double Hash(string key, int salt)
    {
        unchecked
        {
            var h = (uint)(2166136261 + salt * 16777619);
            foreach (var c in key) h = (h ^ c) * 16777619;
            return (h % 10000) / 10000.0;
        }
    }
}

// A sticker you can pick up: focusable, with a hand cursor.
internal sealed partial class StickerHolder : ContentControl
{
    public StickerHolder() => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
}
