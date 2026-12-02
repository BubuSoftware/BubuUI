using BubuUI.Controls;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BubuUI.WindowLifetime.Tests;

[Collection("ApplicationWindowLifetime")]
public class RuntimeInspectorTests
{
    [Fact]
    public void F12OpensIndependentNonModalWindowWithoutChangingContentOrLayout()
    {
        using var f = new Fixture();
        var original = f.Owner.Content;
        var bounds = original!.FinalRect;
        f.Lifetime.Inside = (window, host) =>
        {
            Assert.True(f.Inspector.IsOpen);
            Assert.Same(original, original.InspectionTarget);
            Assert.Same(window, f.Inspector.DebugWindow);
            Assert.NotSame(original, window.Content);
            Assert.Same(original, f.Owner.Content);
            Assert.Equal(bounds, original.FinalRect);
            Assert.True(original.IsEnabled);
            Assert.False(f.Lifetime.Modal);
            f.Root.Input.KeyPress(Key.F12, isRepeat: true);
            Assert.False(host.IsClosed);
            using var tools = new HeadlessRoot(window);
            tools.KeyPress(Key.F12);
            Assert.True(host.IsClosed);
        };
        f.Root.KeyPress(Key.F12);
        Assert.False(f.Inspector.IsOpen);
        Assert.Null(original.InspectionTarget);
        Assert.Null(f.Inspector.DebugWindow);
        Assert.False(original.IsDisposed);
        f.Root.KeyPress(Key.F12);
        Assert.Equal(2, f.Lifetime.OpenCount);
    }

    [Fact]
    public void PickingAcrossWindowsDoesNotActivateTargetAndPropertiesAreEditable()
    {
        using var f = new Fixture();
        var button = (Button)f.Owner.Content!;
        var clicks = 0;
        button.AddHandler(Button.ClickEvent, _ => clicks++);
        f.Lifetime.Inside = (window, _) =>
        {
            var view = window.Content!;
            view.Descendants().OfType<Button>().Single(b => b.Label.StartsWith("Pick element")).Click();
            f.Root.PointerPress(new Point(10, 10));
            f.Root.PointerRelease(new Point(10, 10));
            Assert.Same(button, f.Inspector.SelectedElement);
            Assert.Same(button, button.InspectionTarget);
            Assert.Equal(0, clicks);
            var width = view.Descendants().OfType<TextBox>().Single(b => b.Part == "Width");
            width.Text = "invalid";
            width.RaiseEvent(new KeyEventArgs(Element.KeyDownEvent, Key.Enter));
            Assert.Equal(120, button.Width);
            width.Text = "240";
            width.RaiseEvent(new KeyEventArgs(Element.KeyDownEvent, Key.Enter));
            Assert.Equal(240, button.Width);
            view.Descendants().OfType<Button>().Single(b => b.Part == "Width.Reset").Click();
            Assert.True(double.IsNaN(button.Width));
            var alignment = view.Descendants().OfType<ComboBox>().Single(b => b.Part == "HorizontalAlignment");
            alignment.SelectedItem = "Right";
            Assert.Equal(HorizontalAlignment.Right, button.HorizontalAlignment);
            view.Descendants().OfType<Button>().Single(b => b.Part == "HorizontalAlignment.Reset").Click();
            Assert.Equal(HorizontalAlignment.Stretch, button.HorizontalAlignment);
            Assert.Equal("Stretch", alignment.SelectedItem);
            f.Root.KeyPress(Key.F12);
        };
        f.Inspector.Open();
    }

    [Fact]
    public void ReplacementContentRebindsShortcutAndRefreshesSelection()
    {
        using var f = new Fixture();
        var old = f.Owner.Content!;
        var replacement = new Button { Label = "New root" };
        f.Lifetime.Inside = (_, host) =>
        {
            f.Owner.Content = replacement;
            Assert.Same(replacement, f.Inspector.SelectedElement);
            old.RaiseEvent(new KeyEventArgs(Element.PreviewKeyDownEvent, Key.F12));
            Assert.False(host.IsClosed);
            f.Root.KeyPress(Key.F12);
            Assert.True(host.IsClosed);
        };
        f.Inspector.Open();
        old.Dispose();
        Assert.Same(replacement, f.Owner.Content);
    }

    [Fact]
    public void DisposalClosesInspectorAndUnhooksShortcut()
    {
        using var f = new Fixture();
        f.Lifetime.Inside = (_, host) =>
        {
            f.Inspector.Dispose();
            Assert.True(host.IsClosed);
            f.Root.KeyPress(Key.F12);
            Assert.Equal(1, f.Lifetime.OpenCount);
        };
        f.Inspector.Open();
        Assert.False(f.Owner.Content!.IsDisposed);
        Assert.Throws<ObjectDisposedException>(f.Inspector.Open);
    }

    [Fact]
    public void EscapeCancelsPropertyEditBeforeClosingTheWindow()
    {
        using var f = new Fixture();
        f.Lifetime.Inside = (window, host) =>
        {
            Assert.False(window.CloseOnEscape);
            var field = window.Content!.Descendants().OfType<TextBox>().Single(b => b.Part == "Width");
            field.Text = "999";
            field.RaiseEvent(new KeyEventArgs(Element.KeyDownEvent, Key.Escape));
            Assert.Equal("120", field.Text);
            Assert.False(host.IsClosed);
            window.Content.RaiseEvent(new KeyEventArgs(Element.KeyDownEvent, Key.Escape));
            Assert.True(host.IsClosed);
        };
        f.Inspector.Open();
    }

    [Fact]
    public void NativeCloseAndOpeningFailureAllowReopening()
    {
        using var f = new Fixture();
        Window? first = null;
        f.Lifetime.Inside = (window, host) => { first = window; host.IsClosed = true; };
        f.Inspector.Open();
        Assert.True(first!.IsDisposed);
        f.Lifetime.Inside = (_, _) => throw new InvalidOperationException("surface failure");
        Assert.Throws<InvalidOperationException>(f.Inspector.Open);
        Assert.False(f.Inspector.IsOpen);
        f.Lifetime.Inside = (_, _) => f.Inspector.Close();
        f.Inspector.Open();
        Assert.Equal(3, f.Lifetime.OpenCount);
    }

    private sealed class Fixture : IDisposable
    {
        public TestLifetime Lifetime { get; } = new();
        public Window Owner { get; } = new() { Content = new Button { Label = "Application", Width = 120, Height = 40 } };
        public HeadlessRoot Root { get; }
        public RuntimeInspector Inspector { get; }
        private readonly ServiceProvider _services;
        private readonly IDisposable _session;
        public Fixture()
        {
            _services = new ServiceCollection().AddSingleton<IWindowLifetime>(Lifetime).BuildServiceProvider();
            var app = new TestApp { Services = _services };
            Inspector = RuntimeInspector.Attach(Owner, app);
            Assert.Same(Inspector, RuntimeInspector.Attach(Owner, app));
            _session = app.AttachWindow(Owner, new TestHost(), () => { }, new MemoryClipboard(), false);
            Root = new HeadlessRoot(Owner);
            Root.UpdateLayout();
        }
        public void Dispose() { Root.Dispose(); Owner.Dispose(); _session.Dispose(); _services.Dispose(); }
    }
    private sealed class TestApp : Application { }
    private sealed class TestHost : IWindowHost
    {
        public bool IsClosed { get; set; }
        public void SetTheme(IHostTheme theme) { }
    }
    private sealed class TestLifetime : IWindowLifetime
    {
        public Action<Window, TestHost> Inside = (_, _) => { };
        public bool Modal;
        public int OpenCount;
        public int RunWindow(Application app, Window window, bool modal = false)
        {
            Modal = modal;
            OpenCount++;
            var host = new TestHost();
            using var session = app.AttachWindow(window, host, () => host.IsClosed = true, new MemoryClipboard(), modal);
            try { Inside(window, host); }
            finally { window.Dispose(); }
            return 0;
        }
    }
}
