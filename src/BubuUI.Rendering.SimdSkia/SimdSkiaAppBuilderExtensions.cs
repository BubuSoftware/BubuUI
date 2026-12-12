using BubuUI;
using BubuUI.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace BubuUI.Rendering.SimdSkia;

/// <summary>AppBuilder extension that registers the SimdSkia surface factory.</summary>
public static class SimdSkiaAppBuilderExtensions
{
    public static AppBuilder UseSimdSkia(this AppBuilder builder, SimdSkiaSurfaceOptions? options = null)
    {
        if (builder is null) throw new ArgumentNullException(nameof(builder));
        return builder.UseSetup(new SimdSkiaSurfaceSetup(options ?? new SimdSkiaSurfaceOptions()));
    }

    private sealed class SimdSkiaSurfaceSetup(SimdSkiaSurfaceOptions options) : IPlatformSetup
    {
        public void RegisterServices(IServiceCollection services)
            => services.AddSingleton<ISurfaceFactory>(_ => new SimdSkiaSurfaceFactory(options));
    }

    private sealed class SimdSkiaSurfaceFactory(SimdSkiaSurfaceOptions options) : ISurfaceFactory, IDisposable
    {
        private readonly object _gate = new();
        private readonly List<SimdSkiaSurfaceBackend> _surfaces = [];
        private bool _disposed;

        public ISurfacePresenter Create(nint handle, int width, int height)
            => Create(NativeWindowHandle.FromWin32(handle), width, height);

        public ISurfacePresenter Create(NativeWindowHandle window, int width, int height)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                var surface = SimdSkiaSurfaceBackend.Create(window, width, height, options);
                _surfaces.Add(surface);
                return surface;
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                foreach (var surface in _surfaces) surface.Dispose();
                _surfaces.Clear();
            }
        }
    }
}
