using BubuUI;
using BubuUI.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace Gallery;

/// <summary>Fluent gallery application; platform entries supply services and launch options.</summary>
public sealed class GalleryApp : Application
{
    public override void OnFrameworkInitializationCompleted()
    {
        // 样式模块由各 .bui 的 @styles 显式引入；所有平台共用注册表。
        var styles = Styling.Provider as StyleRegistry ?? new StyleRegistry();
        Styling.Provider = styles;

        if (Services.GetService<IActivityApplicationLifetime>() is { } activities)
        {
            activities.MainViewFactory = () => new FluentGalleryPage { ApplyTheme = SetTheme };
            return;
        }

        var options = Services.GetRequiredService<GalleryLaunchOptions>();

        var window = new MainWindow
        {
            W = options.Width,
            H = options.Height,
            InitialTheme = options.Theme,
            ApplyTheme = SetTheme,
        };
        window.EnsureInitialized();

        // CLI 帧循环/调试旋钮：在平台创建窗口之前设置。
        window.MaxFramesPerSecond = options.MaxFps;
        window.AlwaysRender = options.AlwaysRender;
        window.MaxTicks = options.Frames;

#if DEBUG
        RuntimeInspector.Attach(window, this);
#endif

        MainWindow = window;
    }
}
