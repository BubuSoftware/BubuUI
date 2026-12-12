namespace BubuUI.Rendering.SimdSkia;

/// <summary>On-screen CPU presenter backed by SimdSkia rasterization and a native blit.</summary>
public sealed class SimdSkiaSurfaceBackend : ISurfacePresenter
{
    private readonly SimdSkiaSurfaceOptions _options;
    private readonly SimdSkiaSceneRenderer _renderer = new();
    private IBitmapPresenter? _presenter;
    private RenderTarget _target;
    private bool _hasFrame;
    private bool _disposed;

    private SimdSkiaSurfaceBackend(NativeWindowHandle window, int width, int height, SimdSkiaSurfaceOptions options)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        _options = options;
        Window = window;
        _target = new RenderTarget(width, height);
        _presenter = CreateNativePresenter(window, width, height);
    }

    public NativeWindowHandle Window { get; }
    public string Name => "SimdSkia (Surface)";
    public string Description => $"SimdSkia CPU raster / native blit ({Window.Kind}), {_options.PreferVsync switch { true => "vsync", false => "unlocked" }}";
    public RenderCapabilities Capabilities => RenderCapabilities.All;
    public int Width => _target.Width;
    public int Height => _target.Height;
    public bool IsVsync => _options.PreferVsync;
    public bool SupportsTransparency => Window.Kind is NativeWindowKind.Xlib or NativeWindowKind.Wayland or NativeWindowKind.AppKit;
    public long PresentedFrames { get; private set; }
    public int LastRasterizedPixels => Width * Height;

    public static SimdSkiaSurfaceBackend Create(NativeWindowHandle window, int width, int height,
        SimdSkiaSurfaceOptions? options = null)
        => new(window, width, height, options ?? new SimdSkiaSurfaceOptions());

    public void Resize(int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (Width == width && Height == height) return;
        _target = new RenderTarget(width, height);
        _presenter?.Resize(width, height);
        _hasFrame = false;
    }

    public void Render(DisplayList list)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Array.Clear(_target.Pixels);
        _renderer.Render(list, _target);
        Present();
    }

    public void Render(PaintedFrame frame, double scale = 1)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_hasFrame && frame.Damage.IsEmpty) return;
        Render(frame.List);
    }

    private void Present()
    {
        if (_presenter is null) throw new ObjectDisposedException(nameof(SimdSkiaSurfaceBackend));
        _presenter.Present(_target.Pixels, Width, Height);
        PresentedFrames++;
        _hasFrame = true;
    }

    private static IBitmapPresenter CreateNativePresenter(NativeWindowHandle window, int width, int height)
        => window.Kind switch
        {
            NativeWindowKind.Win32 => new Win32GdiPresenter(window.Handle),
            NativeWindowKind.Xlib or NativeWindowKind.Wayland or NativeWindowKind.AppKit
                => new SdlTexturePresenter(window.Owner != 0 ? window.Owner : window.Handle, width, height),
            _ => throw new PlatformNotSupportedException($"SimdSkia cannot present to {window.Kind} windows."),
        };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _presenter?.Dispose();
        _presenter = null;
        _renderer.Dispose();
    }
}
