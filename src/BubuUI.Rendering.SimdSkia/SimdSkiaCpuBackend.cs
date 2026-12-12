namespace BubuUI.Rendering.SimdSkia;

/// <summary>Deterministic offscreen backend used for PNG output and pixel tests.</summary>
public sealed class SimdSkiaCpuBackend : IRenderBackend
{
    private readonly SimdSkiaBackendOptions _options;
    private readonly SimdSkiaSceneRenderer _renderer = new();
    private bool _disposed;

    public SimdSkiaCpuBackend(SimdSkiaBackendOptions? options = null)
        => _options = options ?? new SimdSkiaBackendOptions();

    public string Name => "SimdSkia (CPU)";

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
