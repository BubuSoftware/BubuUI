namespace BubuUI.Rendering.SimdSkia;

/// <summary>
/// CPU backend that preserves the legacy sparse rasterizer's premultiplied RGBA output.
/// Kept for popup/shadow composition paths that rely on that buffer contract.
/// </summary>
public sealed class SimdSkiaSparseBackend : IRenderBackend
{
    private readonly SimdSkiaBackendOptions _options;
    private readonly SimdSkiaSceneRenderer _renderer = new(premultiplied: true);
    private bool _disposed;

    public SimdSkiaSparseBackend(SimdSkiaBackendOptions? options = null)
        => _options = options ?? new SimdSkiaBackendOptions();

    public string Name => "SimdSkia Sparse (CPU)";

    public RenderCapabilities Capabilities => RenderCapabilities.All;

    public void Render(DisplayList list, RenderTarget target)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_options.ValidateDisplayList)
        {
            var errors = list.Validate();
            if (errors.Count > 0)
                throw new InvalidOperationException("Invalid display list: " + string.Join("; ", errors));
        }
        _renderer.Render(list, target);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _renderer.Dispose();
    }
}
