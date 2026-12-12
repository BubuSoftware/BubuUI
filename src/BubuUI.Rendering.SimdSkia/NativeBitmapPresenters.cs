using System.Reflection;
using System.Runtime.InteropServices;

namespace BubuUI.Rendering.SimdSkia;

/// <summary>Minimal platform blit used by the CPU surface presenter.</summary>
internal interface IBitmapPresenter : IDisposable
{
    void Resize(int width, int height);
    void Present(byte[] rgba, int width, int height);
}

internal sealed class Win32GdiPresenter : IBitmapPresenter
{
    private const uint SrcCopy = 0x00CC0020;

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ColorsUsed;
        public uint ColorsImportant;
    }

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hWnd, nint hDC);

    [DllImport("gdi32.dll")]
    private static extern int StretchDIBits(nint hdc, int xDest, int yDest, int destWidth, int destHeight,
        int xSrc, int ySrc, int srcWidth, int srcHeight, nint bits, ref BitmapInfoHeader info,
        uint usage, uint rop);

    private readonly nint _hwnd;
    private byte[] _bgra = [];

    internal Win32GdiPresenter(nint hwnd)
    {
        if (hwnd == 0) throw new ArgumentException("Win32 surface requires an HWND.", nameof(hwnd));
        _hwnd = hwnd;
    }

    public void Resize(int width, int height) => _bgra = new byte[width * height * 4];

    public void Present(byte[] rgba, int width, int height)
    {
        if (_bgra.Length != rgba.Length) Resize(width, height);
        for (int i = 0, j = 0; i < rgba.Length; i += 4, j += 4)
        {
            _bgra[i] = rgba[i + 2];
            _bgra[i + 1] = rgba[i + 1];
            _bgra[i + 2] = rgba[i];
            _bgra[i + 3] = rgba[i + 3];
        }

        var info = new BitmapInfoHeader
        {
            Size = 40,
            Width = width,
            Height = -height, // top-down DIB
            Planes = 1,
            BitCount = 32,
            Compression = 0,
            SizeImage = (uint)(width * height * 4),
        };
        var pinned = GCHandle.Alloc(_bgra, GCHandleType.Pinned);
        try
        {
            var hdc = GetDC(_hwnd);
            if (hdc == 0) throw new InvalidOperationException("GetDC failed for the surface window.");
            try
            {
                if (StretchDIBits(hdc, 0, 0, width, height, 0, 0, width, height,
                        pinned.AddrOfPinnedObject(), ref info, 0, SrcCopy) == 0)
                    throw new InvalidOperationException("StretchDIBits failed to present the frame.");
            }
            finally { ReleaseDC(_hwnd, hdc); }
        }
        finally { pinned.Free(); }
    }

    public void Dispose() { }
}

internal static class SdlPresenterNative
{
    private const string Library = "BubuUI.SimdSkia.SDL3";
    internal const uint PixelFormatRgba8888 = 0x16462004; // SDL_PIXELFORMAT_RGBA8888
    private const int TextureAccessStreaming = 1;

    static SdlPresenterNative()
        => NativeLibrary.SetDllImportResolver(typeof(SdlPresenterNative).Assembly, ResolveLibrary);

    private static nint ResolveLibrary(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != Library) return 0;
        string[] candidates = OperatingSystem.IsMacOS()
            ? [
                Path.Combine(AppContext.BaseDirectory, "libSDL3.dylib"),
                Path.Combine(AppContext.BaseDirectory, "libSDL3.0.dylib"),
                "/opt/homebrew/lib/libSDL3.dylib",
                "/usr/local/lib/libSDL3.dylib",
                "libSDL3.dylib",
            ]
            : ["libSDL3.so.0", "libSDL3.so"];
        foreach (var candidate in candidates)
            if (NativeLibrary.TryLoad(candidate, assembly, searchPath, out var library)) return library;
        return 0;
    }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern nint SDL_CreateRenderer(nint window, nint name);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SDL_DestroyRenderer(nint renderer);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern nint SDL_CreateTexture(nint renderer, uint format, int access, int width, int height);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SDL_DestroyTexture(nint texture);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool SDL_UpdateTexture(nint texture, nint rect, nint pixels, int pitch);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool SDL_RenderClear(nint renderer);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool SDL_RenderCopy(nint renderer, nint texture, nint srcrect, nint dstrect);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool SDL_RenderPresent(nint renderer);

    internal static nint CreateTexture(nint renderer, int width, int height)
        => SDL_CreateTexture(renderer, PixelFormatRgba8888, TextureAccessStreaming, width, height);
}

internal sealed class SdlTexturePresenter : IBitmapPresenter
{
    private readonly nint _window;
    private nint _renderer;
    private nint _texture;
    private int _width, _height;
    private bool _disposed;

    internal SdlTexturePresenter(nint window, int width, int height)
    {
        if (window == 0) throw new ArgumentException("SDL surface requires an SDL_Window handle.", nameof(window));
        _window = window;
        _renderer = SdlPresenterNative.SDL_CreateRenderer(window, 0);
        if (_renderer == 0) throw new PlatformNotSupportedException("SDL could not create a renderer for the window.");
        Resize(width, height);
    }

    public void Resize(int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_width == width && _height == height && _texture != 0) return;
        if (_texture != 0) SdlPresenterNative.SDL_DestroyTexture(_texture);
        _texture = SdlPresenterNative.CreateTexture(_renderer, width, height);
        if (_texture == 0) throw new InvalidOperationException("SDL could not create the frame texture.");
        _width = width;
        _height = height;
    }

    public void Present(byte[] rgba, int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Resize(width, height);
        var pinned = GCHandle.Alloc(rgba, GCHandleType.Pinned);
        try
        {
            if (!SdlPresenterNative.SDL_UpdateTexture(_texture, 0, pinned.AddrOfPinnedObject(), width * 4))
                throw new InvalidOperationException("SDL could not update the frame texture.");
            if (!SdlPresenterNative.SDL_RenderClear(_renderer) ||
                !SdlPresenterNative.SDL_RenderCopy(_renderer, _texture, 0, 0) ||
                !SdlPresenterNative.SDL_RenderPresent(_renderer))
                throw new InvalidOperationException("SDL could not present the frame.");
        }
        finally { pinned.Free(); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_texture != 0) SdlPresenterNative.SDL_DestroyTexture(_texture);
        if (_renderer != 0) SdlPresenterNative.SDL_DestroyRenderer(_renderer);
        _texture = 0;
        _renderer = 0;
    }
}
