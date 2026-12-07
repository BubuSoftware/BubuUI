using BubuUI.Rendering;
using Vello;

namespace BubuUI.Rendering.Vello;

public sealed class VelloBackendOptions
{
    /// <summary>Use the CPU rasterizer (kept for API compatibility; always CPU here).</summary>
    public bool UseCpu { get; init; } = true;

    public AntialiasingMode Antialiasing { get; init; } = AntialiasingMode.Area;

    /// <summary>Validate display list stack pairing before rendering (debug/tests).</summary>
    public bool ValidateDisplayList { get; init; }
}

/// <summary>
/// Vello CPU offscreen backend backed by vello-csharp: writes <see cref="RenderTarget"/>
/// with deterministic output for CI and PNG export.
/// </summary>
public sealed class VelloCpuBackend : IRenderBackend
{
    private readonly VelloBackendOptions _options;
    private readonly VelloSceneRenderer _renderer = new();
    private RenderContext? _context;
    private Pixmap? _pixmap;
    private int _width;
    private int _height;

    public VelloCpuBackend() : this(new VelloBackendOptions()) { }

    public VelloCpuBackend(VelloBackendOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public string Name => "Vello (CPU)";

    public RenderCapabilities Capabilities => RenderCapabilities.All;

    public void Render(DisplayList list, RenderTarget target)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(target);

        if (_options.ValidateDisplayList)
        {
            var errors = list.Validate();
            if (errors.Count > 0)
                throw new InvalidOperationException("invalid display list: " + string.Join("; ", errors));
        }

        EnsureSize(target.Width, target.Height);

        // Record the display list, then rasterize into the pixmap with a
        // transparent clear (matches VelloSharp RenderParams(0,0,0,0)).
        _renderer.Render(list, _context!, target.Size);
        _context!.RenderWith(_pixmap!, new RasterizerSettings
        {
            TargetInit = TargetInit.Clear,
            ClearColor = new VelloColor(0, 0, 0, 0),
        });

        // vello_cpu pixmaps are premultiplied RGBA, which is the convention
        // BubuUI's RenderTarget and software compositor expect.
        var pixels = _pixmap!.CopyPixels();
        for (var y = 0; y < target.Height; y++)
            Buffer.BlockCopy(pixels, y * target.Width * 4, target.Pixels, y * target.Stride, target.Width * 4);
    }

    private void EnsureSize(int width, int height)
    {
        if (_context is not null && _width == width && _height == height) return;
        _context?.Dispose();
        _pixmap?.Dispose();
        _pixmap = new Pixmap(width, height);
        _context = new RenderContext(width, height);
        _width = width;
        _height = height;
    }

    public void Dispose()
    {
        _renderer.Dispose();
        _context?.Dispose();
        _pixmap?.Dispose();
        _context = null;
        _pixmap = null;
    }
}
