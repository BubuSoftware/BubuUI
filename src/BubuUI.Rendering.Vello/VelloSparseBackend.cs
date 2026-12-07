using BubuUI.Rendering;
using Vello;

namespace BubuUI.Rendering.Vello;

/// <summary>
/// CPU render backend backed by vello-csharp's vello_cpu rasterizer.
/// The name is kept for API compatibility; it uses the current vello_cpu
/// pipeline (previously vello_sparse).
/// </summary>
public sealed class VelloSparseBackend : IRenderBackend
{
    private readonly bool _validateDisplayList;
    private readonly VelloSceneRenderer _renderer = new();
    private RenderContext? _context;
    private Pixmap? _pixmap;
    private int _width;
    private int _height;

    public VelloSparseBackend(bool validateDisplayList = false) => _validateDisplayList = validateDisplayList;

    public string Name => "Vello Sparse (CPU)";

    public RenderCapabilities Capabilities => RenderCapabilities.All;

    public void Render(DisplayList list, RenderTarget target)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(target);
        if (_validateDisplayList)
        {
            var errors = list.Validate();
            if (errors.Count > 0)
                throw new InvalidOperationException("invalid display list: " + string.Join("; ", errors));
        }

        if (_context is null || _width != target.Width || _height != target.Height)
        {
            _context?.Dispose();
            _pixmap?.Dispose();
            _pixmap = new Pixmap(target.Width, target.Height);
            _context = new RenderContext(target.Width, target.Height);
            _width = target.Width;
            _height = target.Height;
        }

        _renderer.Render(list, _context, target.Size);
        _context.RenderWith(_pixmap!, new RasterizerSettings
        {
            TargetInit = TargetInit.Clear,
            ClearColor = new VelloColor(0, 0, 0, 0),
        });

        // vello_cpu pixmaps are premultiplied RGBA, matching BubuUI RenderTarget.
        var pixels = _pixmap!.CopyPixels();
        for (var y = 0; y < target.Height; y++)
            Buffer.BlockCopy(pixels, y * target.Width * 4, target.Pixels, y * target.Stride, target.Width * 4);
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
