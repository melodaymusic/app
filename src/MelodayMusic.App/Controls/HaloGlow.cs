using System.Diagnostics;
using System.Numerics;
using MelodayMusic.Core.Meloday;
using MelodayMusic.Helpers;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Composition;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Windows.Graphics.DirectX;

namespace MelodayMusic.Controls;

/// <summary>
/// Home's backdrop glow: <see cref="MelodayHalo"/> in three colours from the current Meloday cover, laid over the window's
/// background and under every surface. The light is worked out small on a background thread and drawn into a composition
/// surface, which blends with the layers beneath it; a swap chain would show the window's own backdrop through its clear parts.
/// While shown, it drifts up at a fraction of the page's scroll, like the artist page's hero. It rests on a still frame when
/// motion is off, and stops drawing while hidden, scrolled away or in a background window.
/// </summary>
public sealed partial class HaloGlow : Grid
{
    private const int Columns = 160;
    private const int SurfaceWidth = 480;
    private const double StillSeconds = 40;
    private const float Drift = 0.7f;
    private static readonly TimeSpan Frame = TimeSpan.FromSeconds(1 / 30.0);

    // The sprite lives on this child: WinUI won't hand out composition visuals for an element that has an opacity transition.
    private readonly Border _host = new() { IsHitTestVisible = false };
    private readonly object _gate = new();
    private readonly Stopwatch _clockTime = new();
    private DispatcherQueueTimer? _clock;
    private volatile MelodayHalo _halo;
    private volatile float _strength = 1f;
    private string _period;
    private bool _loaded;
    private ScrollViewer? _scroller;
    private bool _scrolledAway;

    private CanvasDevice? _device;
    private CompositionGraphicsDevice? _graphics;
    private CompositionDrawingSurface? _surface;
    private SpriteVisual? _sprite;
    private CanvasBitmap? _bitmap;
    private float _aspect = 16f / 9;
    private int _rows;
    private int _surfaceHeight = SurfaceWidth * 9 / 16;
    private float[] _cells = [];
    private byte[] _bytes = [];
    private CancellationTokenSource? _loop;

    public HaloGlow()
    {
        IsHitTestVisible = false;
        Opacity = 0;
        _period = MelodayPeriods.At(DateTime.Now).Name;
        _halo = MelodayHalo.For(_period);
        Children.Add(_host);
        ElementCompositionPreview.SetIsTranslationEnabled(_host, true);

        Loaded += (_, _) =>
        {
            _loaded = true;
            Motion.Changed += OnMotionChanged;
            ActualThemeChanged += OnThemeChanged;
            OpacityTransition = Motion.Scalar(Motion.Emphasized);
            ApplyTheme();
            CreateSurface();
            _clock ??= CreateClock();
            _clock.Start();
            CheckPeriod();
            ApplyDrift();
            UpdateRunning();
        };
        Unloaded += (_, _) =>
        {
            _loaded = false;
            Motion.Changed -= OnMotionChanged;
            ActualThemeChanged -= OnThemeChanged;
            _clock?.Stop();
            UpdateRunning();
        };
        SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width < 1 || e.NewSize.Height < 1) return;
            lock (_gate)
            {
                _aspect = (float)(e.NewSize.Width / e.NewSize.Height);
                FitSurface();
            }
            if (_surface is not null) _ = Task.Run(DrawFrame);
        };
    }

    /// <summary>The page the glow belongs to; null hides it.</summary>
    public ScrollViewer? Scroller
    {
        get => _scroller;
        set
        {
            if (ReferenceEquals(value, _scroller)) return;
            if (_scroller is not null) _scroller.ViewChanged -= OnViewChanged;
            _scroller = value;
            if (_scroller is not null) _scroller.ViewChanged += OnViewChanged;
            _scrolledAway = false;
            ApplyDrift();
            Opacity = value is null ? 0 : 1;
            UpdateRunning();
        }
    }

    private void CreateSurface()
    {
        if (_graphics is not null) return;
        var compositor = ElementCompositionPreview.GetElementVisual(_host).Compositor;
        // Its own device, like the visualizer's: sharing one with the intro's effects while both draw on different threads broke the intro.
        _device = new CanvasDevice();
        _graphics = CanvasComposition.CreateCompositionGraphicsDevice(compositor, _device);
        _graphics.RenderingDeviceReplaced += (graphics, args) =>
        {
            lock (_gate)
            {
                _device = (CanvasDevice)CanvasComposition.GetCanvasDevice(graphics);
                _bitmap = null;
            }
            _ = Task.Run(DrawFrame);
        };
        _surface = _graphics.CreateDrawingSurface(new Windows.Foundation.Size(SurfaceWidth, SurfaceWidth * 9 / 16),
            Microsoft.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized, Microsoft.Graphics.DirectX.DirectXAlphaMode.Premultiplied);
        var brush = compositor.CreateSurfaceBrush(_surface);
        brush.Stretch = CompositionStretch.Fill;
        brush.BitmapInterpolationMode = CompositionBitmapInterpolationMode.Linear;
        _sprite = compositor.CreateSpriteVisual();
        _sprite.Brush = brush;
        _sprite.RelativeSizeAdjustment = Vector2.One;
        ElementCompositionPreview.SetElementChildVisual(_host, _sprite);
        lock (_gate)
        {
            if (ActualWidth >= 1 && ActualHeight >= 1) _aspect = (float)(ActualWidth / ActualHeight);
            _surfaceHeight = SurfaceWidth * 9 / 16;
            FitSurface();
        }
    }

    // Same drift as the artist page's hero: the host's translation follows the page's scroll at a fraction of its speed.
    // On the UI thread: composition objects belong to it, and resizing from the drawing thread breaks the visual tree.
    private void FitSurface()
    {
        var height = Math.Clamp((int)MathF.Round(SurfaceWidth / _aspect), 64, 480);
        if (_surface is null || height == _surfaceHeight) return;
        _surfaceHeight = height;
        _surface.Resize(new Windows.Graphics.SizeInt32 { Width = SurfaceWidth, Height = height });
    }

    private void ApplyDrift()
    {
        if (_sprite is null) return;
        var visual = ElementCompositionPreview.GetElementVisual(_host);
        visual.StopAnimation("Translation.Y");
        visual.Properties.InsertVector3("Translation", Vector3.Zero);
        if (_scroller is null || !Motion.IsEnabled) return;
        if (!_scroller.IsLoaded)
        {
            // Home hands its scroller over before it's in the tree; its scroll properties only work once it has loaded.
            _scroller.Loaded -= OnScrollerLoaded;
            _scroller.Loaded += OnScrollerLoaded;
            return;
        }
        var scroll = ElementCompositionPreview.GetScrollViewerManipulationPropertySet(_scroller);
        var drift = visual.Compositor.CreateExpressionAnimation(
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Min(0, scroll.Translation.Y) * {Drift}"));
        drift.SetReferenceParameter("scroll", scroll);
        visual.StartAnimation("Translation.Y", drift);
    }

    private void OnScrollerLoaded(object sender, RoutedEventArgs e)
    {
        ((ScrollViewer)sender).Loaded -= OnScrollerLoaded;
        if (ReferenceEquals(sender, _scroller)) ApplyDrift();
    }

    private void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        var away = _scroller is { } s && Motion.IsEnabled && s.VerticalOffset * Drift > ActualHeight;
        if (away == _scrolledAway) return;
        _scrolledAway = away;
        UpdateRunning();
    }

    private DispatcherQueueTimer CreateClock()
    {
        var clock = DispatcherQueue.CreateTimer();
        clock.Interval = TimeSpan.FromMinutes(1);
        clock.Tick += (_, _) => CheckPeriod();
        return clock;
    }

    private void CheckPeriod()
    {
        var period = MelodayPeriods.At(DateTime.Now).Name;
        if (period == _period) return;
        _period = period;
        _halo = MelodayHalo.For(period);
        if (_loop is null && _surface is not null) _ = Task.Run(DrawFrame);
    }

    private void OnMotionChanged(object? sender, EventArgs e)
    {
        OpacityTransition = Motion.Scalar(Motion.Emphasized);
        ApplyDrift();
        UpdateRunning();
    }

    private void OnThemeChanged(FrameworkElement sender, object args)
    {
        ApplyTheme();
        if (_loop is null && _surface is not null) _ = Task.Run(DrawFrame);
    }

    private void ApplyTheme() => _strength = ActualTheme == ElementTheme.Light ? 0.7f : 1f;

    private void UpdateRunning()
    {
        var shown = _loaded && _scroller is not null && !_scrolledAway && _surface is not null;
        var run = shown && Motion.IsActive;
        if (run && _loop is null)
        {
            _loop = new CancellationTokenSource();
            _clockTime.Start();
            _ = Task.Run(() => RunAsync(_loop.Token));
        }
        else if (!run && _loop is not null)
        {
            _loop.Cancel();
            _loop = null;
            _clockTime.Stop();
        }
        if (shown && !run) _ = Task.Run(DrawFrame);
    }

    private async Task RunAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(Frame);
        try
        {
            do DrawFrame();
            while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static byte Byte(float value) => (byte)Math.Clamp(MathF.Round(value * 255), 0, 255);

    private void DrawFrame()
    {
        try
        {
            lock (_gate)
            {
                if (_surface is null) return;
                var rows = Math.Clamp((int)MathF.Round(Columns / _aspect), 16, 160);
                var surfaceHeight = _surfaceHeight;

                if (_device is not { } device) return;
                if (_bitmap is null || rows != _rows || _bitmap.Device != device)
                {
                    _rows = rows;
                    _cells = new float[Columns * rows * 4];
                    _bytes = new byte[_cells.Length];
                    _bitmap?.Dispose();
                    _bitmap = CanvasBitmap.CreateFromBytes(device, _bytes, Columns, rows, DirectXPixelFormat.B8G8R8A8UIntNormalized, 96, CanvasAlphaMode.Premultiplied);
                }

                var seconds = Motion.IsEnabled ? StillSeconds + _clockTime.Elapsed.TotalSeconds : StillSeconds;
                _halo.Render(_cells, Columns, rows, _aspect, seconds, _strength);
                // The surface is 8-bit sRGB and Direct2D copies values across as they are, so the sRGB colour goes in untouched.
                for (var i = 0; i < _cells.Length; i += 4)
                {
                    _bytes[i] = Byte(_cells[i + 2]);
                    _bytes[i + 1] = Byte(_cells[i + 1]);
                    _bytes[i + 2] = Byte(_cells[i]);
                    _bytes[i + 3] = Byte(_cells[i + 3]);
                }
                _bitmap.SetPixelBytes(_bytes);

                using var ds = CanvasComposition.CreateDrawingSession(_surface);
                ds.Clear(Microsoft.UI.Colors.Transparent);
                ds.DrawImage(_bitmap, new Windows.Foundation.Rect(0, 0, SurfaceWidth, surfaceHeight), _bitmap.Bounds, 1, CanvasImageInterpolation.HighQualityCubic);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && _device?.IsDeviceLost(ex.HResult) == true)
        {
            lock (_gate) _bitmap = null;
        }
    }
}
