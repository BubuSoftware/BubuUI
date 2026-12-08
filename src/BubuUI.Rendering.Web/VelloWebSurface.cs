#pragma warning disable CA1416 // This presenter is only constructed in a browser runtime.
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace BubuUI.Rendering.Web;

/// <summary>
/// Browser surface presenter. Uses the vello_webgpu WASM bridge, which renders
/// a Vello GPU scene into a WebGPU canvas through wgpu's browser backend.
/// The host page must install <c>globalThis.velloWeb</c> (see vello-web.js).
/// </summary>
public sealed partial class VelloWebSurface : ISurfacePresenter
{
    [JSImport("init", "./vello-web.js")]
    private static partial Task JsInit(string canvasId);

    [JSImport("resize", "./vello-web.js")]
    [SupportedOSPlatform("browser")]
    private static partial void JsResize(int width, int height);

    [JSImport("render", "./vello-web.js")]
    [SupportedOSPlatform("browser")]
    private static partial void JsRender(byte[] encoded);

    private WebSceneEncoder _encoder = new();
    private bool _disposed;

    private VelloWebSurface(string canvasId, int width, int height)
    {
        CanvasId = canvasId;
        Width = width;
        Height = height;
    }

    public string CanvasId { get; }
    public int Width { get; private set; }
    public int Height { get; private set; }

    public string Name => "Vello (GPU scene, WebGPU canvas)";
    public string Description => $"backend: {Name}, canvas=#{CanvasId}, surface={Width}x{Height}";
    public RenderCapabilities Capabilities => RenderCapabilities.All;
    public bool IsVsync => true;

    public static async Task<VelloWebSurface> CreateAsync(string canvasId, int width, int height)
    {
        if (!OperatingSystem.IsBrowser())
            throw new PlatformNotSupportedException("VelloWebSurface is only available in the browser.");
        ArgumentException.ThrowIfNullOrEmpty(canvasId);
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        await JsInit(canvasId);
        JsResize(width, height);
        return new VelloWebSurface(canvasId, width, height);
    }

    public void Resize(int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (width <= 0 || height <= 0 || (width == Width && height == Height)) return;
        JsResize(width, height);
        // The native renderer recreates its Scene on resize, dropping uploaded
        // font/image resources. Start a fresh encoder so the next frame resends them.
        _encoder = new WebSceneEncoder();
        Width = width;
        Height = height;
    }

    public void Render(DisplayList list)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_encoder.TryEncode(list, out var encoded))
            throw new NotSupportedException("This frame contains commands not supported by the WebGPU bridge v2 protocol.");
        JsRender(encoded);
    }

    public void Dispose() => _disposed = true;
}
