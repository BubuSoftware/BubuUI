using BubuUI;
using BubuUI.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace BubuUI.Rendering.Vello;

/// <summary>
/// AppBuilder 扩展（D101）：注册 Vello 上屏表面工厂。
/// <code>
/// AppBuilder.Configure&lt;App&gt;().UseWindows().UseVello().Start(args);
/// </code>
/// </summary>
public static class VelloAppBuilderExtensions
{
    /// <summary>使用 Vello 渲染后端上屏（GPU 优先；<c>new VelloSurfaceOptions { PreferVsync = false }</c> 可调表面行为）。</summary>
    public static AppBuilder UseVello(this AppBuilder builder, VelloSurfaceOptions? options = null)
    {
        if (builder is null) throw new ArgumentNullException(nameof(builder));
        return builder.UseSetup(new VelloSurfaceSetup(options ?? new VelloSurfaceOptions()));
    }

    private sealed class VelloSurfaceSetup(VelloSurfaceOptions options) : IPlatformSetup
    {
        public void RegisterServices(IServiceCollection services)
            => services.AddSingleton<ISurfaceFactory>(_ => new VelloSurfaceFactory(options));
    }

    private sealed class VelloSurfaceFactory(VelloSurfaceOptions options) : ISurfaceFactory, IDisposable
    {
        private bool _disposed;

        public ISurfacePresenter Create(nint handle, int width, int height)
        {
            var window = OperatingSystem.IsWindows() ? NativeWindowHandle.FromWin32(handle)
                : OperatingSystem.IsAndroid() ? NativeWindowHandle.FromAndroid(handle)
                : OperatingSystem.IsMacOS() ? NativeWindowHandle.FromAppKit(handle)
                : OperatingSystem.IsIOS() ? NativeWindowHandle.FromUIKit(handle)
                : NativeWindowHandle.FromWin32(handle);
            return Create(window, width, height);
        }

        public ISurfacePresenter Create(NativeWindowHandle window, int width, int height)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return VelloSurfaceBackend.Create(window, width, height, options);
        }

        public void Dispose() => _disposed = true;
    }
}
