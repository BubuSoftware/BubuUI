using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Xunit;

namespace BubuUI.Platform.Windows.Tests;

[SupportedOSPlatform("windows")]
public class CallbackFailureTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InputException_ReturnsThroughNativeBoundaryThenRethrows(bool wait)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var window = new Win32Window("callback test", 200, 150, quitOnDestroy: false);
        window.PumpMessages();
        var error = new InvalidOperationException("input failure");
        window.PointerMoved += (_, _) => throw error;
        window.PostPointerMove(new Point(5, 5));
        var actual = Assert.Throws<InvalidOperationException>(() =>
        {
            if (wait) { while (window.WaitForMessage()) { } }
            else window.PumpMessages();
        });
        Assert.Same(error, actual);
        Assert.Contains(nameof(InputException_ReturnsThroughNativeBoundaryThenRethrows), actual.StackTrace);
        window.PumpMessages(); // Failure was consumed, not left on this UI thread.
    }

    [Fact]
    public void SynchronousCallbackFailure_IsObservedByAnotherWindowsPump()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var owner = new Win32Window("owner", 200, 150, quitOnDestroy: false);
        using var child = new Win32Window("child", 100, 100, quitOnDestroy: false);
        owner.PumpMessages();
        var error = new InvalidOperationException("focus failure");
        child.FocusLost += (_, _) => throw error;
        SendMessageW(child.Handle, 0x0008 /* WM_KILLFOCUS */, 0, 0);
        Assert.Same(error, Assert.Throws<InvalidOperationException>(() => owner.PumpMessages()));
        owner.PumpMessages();
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageW(nint hwnd, uint message, nint wParam, nint lParam);
}
