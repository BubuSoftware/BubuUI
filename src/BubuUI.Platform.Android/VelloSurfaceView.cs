using System.Diagnostics;
using System.Runtime.InteropServices;
using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Views;
using BubuUI.Rendering;

namespace BubuUI.Platform.Android;

/// <summary>
/// Presents Vello frames directly into an Android <see cref="SurfaceView"/> via
/// a native ANativeWindow*. The surface is created by the compositor, so no
/// CPU readback or Bitmap upload is involved. If the device has no usable
/// wgpu adapter, no presenter is installed and the host falls back to its
/// CPU/Canvas path.
/// </summary>
internal sealed class VelloSurfaceView : SurfaceView, ISurfaceHolderCallback
{
    [DllImport("libandroid.so", EntryPoint = "ANativeWindow_fromSurface")]
    private static extern nint ANativeWindowFromSurface(nint env, nint surface);

    [DllImport("libandroid.so", EntryPoint = "ANativeWindow_release")]
    private static extern void ANativeWindowRelease(nint window);

    private readonly ISurfaceFactory _factory;
    private ISurfacePresenter? _presenter;
    private nint _nativeWindow;

    public VelloSurfaceView(Context context, ISurfaceFactory factory) : base(context)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        Holder!.AddCallback(this);
    }

    /// <summary>True while a presenter owns a live ANativeWindow.</summary>
    public bool IsReady => _presenter is not null;

    /// <summary>Backend description for diagnostics; null before the surface is ready.</summary>
    public string? Description => _presenter?.Description;

    /// <summary>
    /// Present one frame. A failing presenter is disposed so later frames use
    /// the host's CPU fallback instead of repeating the same error.
    /// </summary>
    public bool Render(PaintedFrame frame)
    {
        var presenter = _presenter;
        if (presenter is null) return false;
        try
        {
            presenter.Render(frame);
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Vello surface presentation failed, falling back to CPU: {ex}");
            Disable();
            return false;
        }
    }

    /// <summary>Release the presenter without waiting for surfaceDestroyed.</summary>
    public void Disable()
    {
        _presenter?.Dispose();
        _presenter = null;
        if (_nativeWindow != 0)
        {
            ANativeWindowRelease(_nativeWindow);
            _nativeWindow = 0;
        }
    }

    public void SurfaceCreated(ISurfaceHolder holder)
    {
        var surface = holder.Surface;
        if (surface is null || !surface.IsValid || surface.Handle == 0) return;

        // ANativeWindow_fromSurface increments the native window refcount; the
        // matching ANativeWindow_release happens in Disable/SurfaceDestroyed.
        var window = ANativeWindowFromSurface(JNIEnv.Handle, surface.Handle);
        if (window == 0)
        {
            Debug.WriteLine("ANativeWindow_fromSurface returned null; using CPU fallback.");
            return;
        }
        _nativeWindow = window;
        TryCreatePresenter();
    }

    public void SurfaceChanged(ISurfaceHolder holder, Format format, int width, int height)
    {
        if (_presenter is not null)
        {
            _presenter.Resize(width, height);
            return;
        }
        // surfaceCreated can arrive before the view has been measured.
        TryCreatePresenter();
    }

    private void TryCreatePresenter()
    {
        if (_nativeWindow == 0 || Width <= 0 || Height <= 0) return;
        try
        {
            _presenter = _factory.Create(NativeWindowHandle.FromAndroid(_nativeWindow), Width, Height);
            Debug.WriteLine(_presenter.Description);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Vello GPU surface unavailable on this device, using CPU fallback: {ex}");
            Disable();
        }
    }

    public void SurfaceDestroyed(ISurfaceHolder holder) => Disable();

    protected override void Dispose(bool disposing)
    {
        if (disposing) Disable();
        base.Dispose(disposing);
    }
}
