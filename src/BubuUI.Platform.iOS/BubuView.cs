using CoreAnimation;
using CoreGraphics;
using BubuUI.Controls;
using BubuUI.Rendering;
using Foundation;
using UIKit;

namespace BubuUI.Platform.iOS;

/// <summary>Displays an BubuUI tree in UIKit points and routes a single active touch to the tree.</summary>
internal sealed class BubuView : UIView, ISystemThemeProvider
{
    private readonly HeadlessRoot _host;
    private readonly ThemeBinding _theme;
    private readonly ElementPainter _painter;
    private readonly IosTextEditor _editor;
    private readonly UiSynchronizationContext _context;
    private readonly ISurfaceFactory? _surfaceFactory;
    private ISurfacePresenter? _presenter;
    private CAMetalLayer? _metalLayer;
    private bool _gpuFailed;
    private ElementTheme? _chromeTheme;
    private CADisplayLink? _clock;
    private DisplayList? _frame;
    private double _lastTick;
    private UITouch? _touch;
    private Point _down;
    private ScrollViewer? _scroll;
    private double _initialOffset;
    private bool _horizontal;
    private bool _closed;

    internal BubuView(Element content, IHostTheme theme, ITextPainter textPainter, UiSynchronizationContext context,
        ISurfaceFactory? surfaceFactory = null)
    {
        _context = context;
        _surfaceFactory = surfaceFactory;
        _theme = new ThemeBinding(theme, this);
        _painter = new ElementPainter(_theme.Current, textPainter);
        _editor = new IosTextEditor(context);
        AddSubview(_editor);
        _host = new HeadlessRoot(content);
        ContentMode = UIViewContentMode.Redraw;
        Opaque = true;
        if (surfaceFactory is not null)
        {
            // wgpu accepts a CAMetalLayer directly; no UIView.layerClass override
            // is required, and the layer still composites with UIKit subviews.
            _metalLayer = new CAMetalLayer { ContentsScale = UIScreen.MainScreen.Scale };
            Layer.AddSublayer(_metalLayer);
        }
    }

    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        if (_metalLayer is null) return;
        var scale = UIScreen.MainScreen.Scale;
        _metalLayer.Frame = Bounds;
        _metalLayer.ContentsScale = scale;
        _metalLayer.DrawableSize = new CGSize(Math.Max(1, Bounds.Width * scale), Math.Max(1, Bounds.Height * scale));
        if (_presenter is not null)
            _presenter.Resize((int)_metalLayer.DrawableSize.Width, (int)_metalLayer.DrawableSize.Height);
        else
            TryCreatePresenter();
    }

    private void TryCreatePresenter()
    {
        if (_surfaceFactory is null || _presenter is not null || _gpuFailed || _closed || _metalLayer is null) return;
        var scale = UIScreen.MainScreen.Scale;
        var width = (int)Math.Max(1, Math.Round(Bounds.Width * scale));
        var height = (int)Math.Max(1, Math.Round(Bounds.Height * scale));
        try
        {
            _presenter = _surfaceFactory.Create(NativeWindowHandle.FromMetalLayer(_metalLayer.Handle), width, height);
            Console.WriteLine($"ios surface: {_presenter.Description}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Vello Metal surface unavailable on this device, using CoreGraphics fallback: {ex}");
            _gpuFailed = true;
        }
    }

    ThemeVariant ISystemThemeProvider.Variant =>
        (Window?.WindowScene?.TraitCollection ?? TraitCollection).UserInterfaceStyle == UIUserInterfaceStyle.Dark
            ? ThemeVariant.Dark : ThemeVariant.Light;

    internal void SetTheme(IHostTheme theme) => _theme.SetSource(theme);

    internal void SetActive(bool active)
    {
        if (_closed || active == (_clock != null)) return;
        using var dispatch = new SceneDispatch(_context);
        if (active)
        {
            _painter.ResetDamage();
            TryCreatePresenter();
            _clock = CADisplayLink.Create(UpdateFrame);
            _clock.PreferredFrameRateRange = CAFrameRateRange.Create(30, 60, 60);
            _clock.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
        }
        else
        {
            _clock!.Invalidate();
            _clock.Dispose();
            _clock = null;
            _lastTick = 0;
            EndTouch();
            _editor.Close();
        }
    }

    private void UpdateFrame()
    {
        if (_clock is null || Bounds.IsEmpty) return;
        using var dispatch = new SceneDispatch(_context);
        if (_context.Drain() > 0) _host.Content.InvalidateSubtree();

        var now = _clock.Timestamp;
        if (_lastTick > 0) _host.AdvanceAnimations(TimeSpan.FromSeconds(now - _lastTick));
        _lastTick = now;
        _editor.Synchronize(_host.Focus.Focused);

        var size = new Size(Bounds.Width, Bounds.Height);
        var shrank = size.Height < _host.AvailableSize.Height;
        _theme.Update(_painter, _host.Content);
        UpdateWindowAppearance(_theme.Current);
        _host.AvailableSize = size;
        _host.UpdateLayout();
        _host.Content.Arrange(new Rect(Point.Zero, size));
        if (shrank && _editor.IsFirstResponder && _host.Focus.Focused is TextBox editor)
            RevealEditor(editor);

        // CoreGraphics gets point coordinates because UIKit's CGContext applies
        // the scale itself. The Vello presenter renders into a device-pixel
        // CAMetalLayer, so its display list needs the DPI transform explicitly.
        var scale = UIScreen.MainScreen.Scale;
        var frame = _presenter is null
            ? _painter.BuildFrame(_host.Content, size)
            : _painter.BuildFrame(_host.Content, size, scale);
        if (frame.Damage.IsEmpty) return;
        if (_presenter is not null)
        {
            try
            {
                _presenter.Render(frame, UIScreen.MainScreen.Scale);
                return;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Vello Metal presentation failed, using CoreGraphics fallback: {ex}");
                _presenter.Dispose();
                _presenter = null;
                _gpuFailed = true;
            }
        }
        _frame = frame.List;
        SetNeedsDisplay();
    }

    private void UpdateWindowAppearance(ElementTheme theme)
    {
        if (_chromeTheme == theme || Window?.RootViewController is not { } controller) return;
        var surface = theme.Surface;
        controller.View!.BackgroundColor = UIColor.FromRGBA(surface.R, surface.G, surface.B, surface.A);
        controller.OverrideUserInterfaceStyle = theme.IsLight ? UIUserInterfaceStyle.Light : UIUserInterfaceStyle.Dark;
        controller.SetNeedsStatusBarAppearanceUpdate();
        _chromeTheme = theme;
    }

    // The keyboard may shorten the viewport after the tap has already focused the field.
    private static void RevealEditor(TextBox editor)
    {
        for (var parent = editor.Parent; parent != null; parent = parent.Parent)
        {
            if (parent is not ScrollViewer { ScrollableHeight: > 0 } viewer) continue;
            var y = viewer.PointFromRoot(Point.Zero).Y - editor.PointFromRoot(Point.Zero).Y - viewer.Padding;
            var bottom = y + editor.FinalRect.Height;
            if (y < 0) viewer.ScrollToVerticalOffset(viewer.VerticalOffset + y);
            else if (bottom > viewer.ViewportHeight)
                viewer.ScrollToVerticalOffset(viewer.VerticalOffset + bottom - viewer.ViewportHeight);
            break;
        }
    }

    public override void Draw(CGRect rect)
    {
        if (_frame != null && UIGraphics.GetCurrentContext() is { } context)
            CoreGraphicsRenderer.Draw(context, _frame);
    }

    public override void TouchesBegan(NSSet touches, UIEvent? evt)
    {
        if (_clock is null || _touch != null || touches.AnyObject is not UITouch touch) return;
        using var dispatch = new SceneDispatch(_context);
        _touch = touch;
        _down = Location(touch);
        _host.PointerPress(_down);
    }

    public override void TouchesMoved(NSSet touches, UIEvent? evt)
    {
        if (_touch is null || !touches.Contains(_touch)) return;
        using var dispatch = new SceneDispatch(_context);
        var point = Location(_touch);
        var dx = point.X - _down.X;
        var dy = point.Y - _down.Y;
        if (_scroll == null && Math.Max(Math.Abs(dx), Math.Abs(dy)) >= 8)
        {
            _horizontal = Math.Abs(dx) > Math.Abs(dy);
            _scroll = FindScrollTarget(_horizontal);
            if (_scroll != null)
            {
                _initialOffset = _horizontal ? _scroll.HorizontalOffset : _scroll.VerticalOffset;
                _host.Input.CancelPointerCapture();
            }
        }

        if (_scroll == null) _host.PointerMove(point);
        else if (_scroll.IsAttached && _scroll.IsEffectiveEnabled)
        {
            if (_horizontal) _scroll.ScrollToHorizontalOffset(_initialOffset - dx);
            else _scroll.ScrollToVerticalOffset(_initialOffset - dy);
        }
    }

    private ScrollViewer? FindScrollTarget(bool horizontal)
    {
        for (var node = _host.Input.Captured; node != null; node = node.Parent)
        {
            if (node is Slider slider && (slider.Orientation == Orientation.Horizontal) == horizontal) break;
            if (node is ScrollViewer viewer)
            {
                if (viewer.TryGetScrollBar(viewer.PointFromRoot(_down), out _, out _)) break;
                if ((horizontal ? viewer.ScrollableWidth : viewer.ScrollableHeight) > 0) return viewer;
            }
            if (node is Popup) break;
        }
        return null;
    }

    public override void TouchesEnded(NSSet touches, UIEvent? evt)
    {
        if (_touch is null || !touches.Contains(_touch)) return;
        using var dispatch = new SceneDispatch(_context);
        try
        {
            if (_scroll != null) return;
            var point = Location(_touch);
            _host.PointerRelease(point);
            if (_host.Focus.Focused is TextBox { IsReadOnly: false, IsEffectiveEnabled: true } box)
            {
                for (var hit = _host.HitTest(point); hit != null; hit = hit.Parent)
                {
                    if (hit != box) continue;
                    _editor.Open(box);
                    return;
                }
            }
            _editor.Close();
        }
        finally { EndTouch(); }
    }

    public override void TouchesCancelled(NSSet touches, UIEvent? evt)
    {
        using var dispatch = new SceneDispatch(_context);
        if (_touch != null && touches.Contains(_touch)) EndTouch();
    }

    private Point Location(UITouch touch)
    {
        var point = touch.LocationInView(this);
        return new Point(point.X, point.Y);
    }

    private void EndTouch()
    {
        if (_touch is null) return;
        _touch = null;
        _scroll = null;
        _host.Input.CancelPointerCapture();
        _host.Input.PointerLeave();
    }

    internal void Close()
    {
        if (_closed) return;
        using var dispatch = new SceneDispatch(_context);
        SetActive(false);
        _closed = true;
        _frame = null;
        _presenter?.Dispose();
        _presenter = null;
        _metalLayer?.RemoveFromSuperLayer();
        _metalLayer?.Dispose();
        _metalLayer = null;
        try { _host.Dispose(); }
        finally
        {
            _editor.RemoveFromSuperview();
            _editor.Dispose();
        }
    }
}
