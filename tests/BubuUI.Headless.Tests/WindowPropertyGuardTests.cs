using System;
using System.Threading;
using BubuUI;
using Xunit;

namespace BubuUI.Headless.Tests;

public class WindowPropertyGuardTests
{
    private static readonly Action<Window>[] Writes =
    [
        w => w.Title = "changed", w => w.Width = 10, w => w.Height = 10,
        w => w.Theme = null, w => w.MaxFramesPerSecond = 30,
        w => w.AlwaysRender = true, w => w.AlwaysShowFocusVisuals = true,
        w => w.CloseOnEscape = false, w => w.IdleSleepMilliseconds = 10, w => w.MaxTicks = 5
    ];

    [Fact]
    public void DisposedWindow_RejectsPropertyWrites()
    {
        var window = new Window();
        window.Dispose();
        foreach (var write in Writes)
            Assert.Throws<ObjectDisposedException>(() => write(window));
    }

#if DEBUG
    [Fact]
    public void AttachedWindow_RejectsBackgroundPropertyWrites()
    {
        using var window = new Window { Content = new BubuUI.Controls.StackPanel() };
        using var scope = UiSynchronizationContext.Install(window.Content);
        foreach (var write in Writes)
        {
            Exception? error = null;
            var worker = new Thread(() => { try { write(window); } catch (Exception e) { error = e; } });
            worker.Start();
            worker.Join();
            Assert.IsType<UiThreadViolationException>(error);
        }
    }
#endif
}

