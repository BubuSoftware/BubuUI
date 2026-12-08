using BubuUI.Rendering;
using Vello;

namespace BubuUI.Rendering.Vello;

/// <summary>
/// Headless GPU offscreen backend backed by vello-csharp: translates a
/// DisplayList into a GpuScene and reads back premultiplied RGBA8 pixels.
/// Used by tests and offscreen comparisons; window presentation goes through
/// <see cref="VelloSurfaceBackend"/>.
/// </summary>
public sealed class VelloGpuBackend : IRenderBackend
{
    private readonly VelloSceneRenderer _renderer = new();

    public string Name => "Vello (GPU scene, headless)";

    public RenderCapabilities Capabilities => RenderCapabilities.All;

    public void Render(DisplayList list, RenderTarget target)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(target);

        try
        {
            using var scene = new GpuScene(target.Width, target.Height);
            _renderer.Render(list, scene, target.Size);
            var pixels = scene.RenderToRgba();
            Buffer.BlockCopy(pixels, 0, target.Pixels, 0, Math.Min(pixels.Length, target.Pixels.Length));
        }
        catch (NotSupportedException)
        {
            // vello_gpu has no image-brush path in the headless scene target.
            // Fall back to the CPU backend so callers still get a valid frame.
            using var fallback = new VelloCpuBackend();
            fallback.Render(list, target);
        }
    }

    public void Dispose() => _renderer.Dispose();
}
