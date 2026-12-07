using BubuUI.Rendering;
using Vello;

namespace BubuUI.Rendering.Vello;

/// <summary>Per-frame timing breakdown in milliseconds.</summary>
public readonly record struct SurfaceFrameTimings(
    double AcquireMilliseconds,
    double RenderMilliseconds,
    double PresentMilliseconds);

public sealed class VelloSurfaceOptions
{
    /// <summary>
    /// Kept for API compatibility. The vello-csharp backend always rasterizes
    /// on CPU and presents through a wgpu surface.
    /// </summary>
    public bool UseSoftwareRasterizer { get; init; }

    public AntialiasingMode Antialiasing { get; init; } = AntialiasingMode.Area;

    /// <summary>Preferred wgpu backend (informational; wgpu auto-selects).</summary>
    public WgpuBackend? PreferredBackend { get; init; } = OperatingSystem.IsWindows()
        ? WgpuBackend.Dx12
        : OperatingSystem.IsMacOS() ? WgpuBackend.Metal : WgpuBackend.Vulkan;

    public bool PreferVsync { get; init; } = true;

    public bool PreferNonSrgbFormat { get; init; } = true;

    public bool ValidateDisplayList { get; init; }
}

/// <summary>
/// Vello surface presenter backed by vello-csharp: full CPU drawing API,
/// rasterized per frame and presented through a wgpu surface.
/// </summary>
public sealed class VelloSurfaceBackend : ISurfacePresenter
{
    private readonly VelloSurfaceOptions _options;
    private readonly VelloSceneRenderer _sceneRenderer = new();
    private CpuSurfaceRenderer? _renderer;
    private bool _hasFrame;
    private bool _disposed;

    private VelloSurfaceBackend(VelloSurfaceOptions options) => _options = options;

    public string Name => "Vello (CPU raster, GPU surface)";

    public string Description => $"backend: {Name}, surface={Width}x{Height} px";

    public RenderCapabilities Capabilities => RenderCapabilities.All;

    public int Width { get; private set; }
    public int Height { get; private set; }

    public WgpuBackend? BackendType => _options.PreferredBackend;

    public WgpuTextureFormat Format => WgpuTextureFormat.Rgba8Unorm;

    public PresentMode PresentMode => _options.PreferVsync ? PresentMode.Fifo : PresentMode.Immediate;

    public bool IsVsync => _options.PreferVsync;

    public string Diagnostics => $"present={PresentMode}, surface={Width}x{Height}";

    public long PresentedFrames { get; private set; }

    public SurfaceFrameTimings LastTimings { get; private set; }

    /// <summary>Pixel area updated by the last frame; zero when damage was empty.</summary>
    public long LastRasterizedPixels { get; private set; }

    public static VelloSurfaceBackend Create(nint hwnd, int width, int height, VelloSurfaceOptions? options = null)
        => Create(NativeWindowHandle.FromWin32(hwnd), width, height, options);

    public static VelloSurfaceBackend Create(NativeWindowHandle window, int width, int height, VelloSurfaceOptions? options = null)
    {
        if (window.Kind == NativeWindowKind.Unknown || window.Handle == 0)
            throw new ArgumentException("A valid native window handle is required.", nameof(window));
        var supported = window.Kind switch
        {
            NativeWindowKind.Win32 => OperatingSystem.IsWindows(),
            NativeWindowKind.AppKit => OperatingSystem.IsMacOS(),
            NativeWindowKind.Xlib or NativeWindowKind.Wayland => OperatingSystem.IsLinux(),
            _ => false,
        };
        if (!supported)
            throw new PlatformNotSupportedException($"Cannot create a {window.Kind} surface on this operating system.");
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));

        var backend = new VelloSurfaceBackend(options ?? new VelloSurfaceOptions());
        try
        {
            var platform = window.Kind switch
            {
                NativeWindowKind.Win32 => global::Vello.Windowing.NativeWindowPlatform.Win32,
                _ => global::Vello.Windowing.NativeWindowPlatform.Unknown,
            };
            var handle = new global::Vello.Windowing.NativeWindowHandle(platform, window.Handle, window.Display);
            backend._renderer = new CpuSurfaceRenderer(handle, width, height);
            backend.Width = width;
            backend.Height = height;
            return backend;
        }
        catch
        {
            backend.Dispose();
            throw;
        }
    }

    public void Resize(int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        if (width == Width && height == Height) return;
        _renderer?.Resize(width, height);
        Width = width;
        Height = height;
        _hasFrame = false;
    }

    public void Render(DisplayList list)
    {
        var damage = new FrameDamage(); damage.AddFull();
        Render(new PaintedFrame(list, damage));
    }

    public void Render(PaintedFrame frame, double scale = 1)
    {
        var renderer = _renderer ?? throw new ObjectDisposedException(nameof(VelloSurfaceBackend));
        var list = frame.List ?? throw new ArgumentNullException(nameof(frame));

        if (_options.ValidateDisplayList)
        {
            var errors = list.Validate();
            if (errors.Count > 0)
                throw new InvalidOperationException("invalid display list: " + string.Join("; ", errors));
        }

        // The CPU path always rasterizes into its retained pixmap. Resolve damage
        // so an empty-damage frame can reuse the previously presented pixels.
        var region = GpuDamageRegion.Resolve(frame.Damage, Width, Height, scale, _hasFrame);
        LastRasterizedPixels = region.Area;
        if (region.Area > 0)
        {
            _sceneRenderer.Render(list, renderer.Context, new Size(Width, Height));
            renderer.Present();
            _hasFrame = true;
        }
        PresentedFrames++;
        LastTimings = new SurfaceFrameTimings(0, 0, 0);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _sceneRenderer.Dispose();
        _renderer?.Dispose();
        _renderer = null;
    }
}
