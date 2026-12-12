using System.Runtime.InteropServices;
using SkiaSharp;

namespace BubuUI.Rendering.SimdSkia;

/// <summary>Bounds managed pixel buffers and SimdSkia bitmaps retained by image handle.</summary>
internal sealed class SimdSkiaImageCache(int maxEntries = 128, long maxBytes = 64 * 1024 * 1024) : IDisposable
{
    private readonly Dictionary<ImageHandle, LinkedListNode<Entry>> _entries = new(ReferenceEqualityComparer.Instance);
    private readonly LinkedList<Entry> _recent = new();

    internal int Count => _entries.Count;
    internal long Bytes { get; private set; }

    internal sealed class Entry : IDisposable
    {
        private readonly byte[] _pixels;
        private readonly GCHandle _pinned;

        internal Entry(ImageHandle handle, byte[] pixels, GCHandle pinned, SKBitmap bitmap, long bytes)
        {
            Handle = handle;
            _pixels = pixels;
            _pinned = pinned;
            Bitmap = bitmap;
            Bytes = bytes;
        }

        internal ImageHandle Handle { get; }
        internal SKBitmap Bitmap { get; }
        internal long Bytes { get; }

        public void Dispose()
        {
            Bitmap.Dispose();
            if (_pinned.IsAllocated) _pinned.Free();
            GC.KeepAlive(_pixels);
        }
    }

    internal readonly struct Lease(SKBitmap bitmap, Entry? owned) : IDisposable
    {
        internal SKBitmap Bitmap { get; } = bitmap;
        public void Dispose() => owned?.Dispose();
    }

    internal Lease Acquire(ImageHandle handle)
    {
        if (_entries.TryGetValue(handle, out var cached))
        {
            _recent.Remove(cached);
            _recent.AddFirst(cached);
            return new Lease(cached.Value.Bitmap, null);
        }

        var bytes = Math.Max(handle.Pixels.Length, (long)handle.Width * handle.Height * 4);
        var cacheable = maxEntries > 0 && bytes <= maxBytes;
        if (cacheable)
        {
            while (_recent.Last is { } oldest && (Count >= maxEntries || Bytes + bytes > maxBytes))
            {
                _recent.RemoveLast();
                _entries.Remove(oldest.Value.Handle);
                Bytes -= oldest.Value.Bytes;
                oldest.Value.Dispose();
            }
        }

        var entry = CreateEntry(handle, bytes);
        if (!cacheable) return new Lease(entry.Bitmap, entry);
        _entries.Add(handle, _recent.AddFirst(entry));
        Bytes += bytes;
        return new Lease(entry.Bitmap, null);
    }

    private static Entry CreateEntry(ImageHandle handle, long bytes)
    {
        var pixels = handle.Pixels.ToArray();
        var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        var info = new SKImageInfo(handle.Width, handle.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var bitmap = new SKBitmap();
        if (!bitmap.InstallPixels(info, pinned.AddrOfPinnedObject(), handle.Stride))
        {
            bitmap.Dispose();
            pinned.Free();
            GC.KeepAlive(pixels);
            throw new InvalidOperationException("SimdSkia could not wrap an image handle.");
        }
        return new Entry(handle, pixels, pinned, bitmap, bytes);
    }

    public void Dispose()
    {
        foreach (var entry in _recent) entry.Dispose();
        _recent.Clear();
        _entries.Clear();
        Bytes = 0;
    }
}
