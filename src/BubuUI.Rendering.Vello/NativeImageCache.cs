using BubuUI.Rendering;
using VelloSharp;

namespace BubuUI.Rendering.Vello;

/// <summary>Bounds native image copies and the managed pixel buffers retained by their keys.</summary>
internal sealed class NativeImageCache(int maxEntries = 128, long maxBytes = 64 * 1024 * 1024) : IDisposable
{
    private readonly Dictionary<ImageHandle, LinkedListNode<Entry>> _entries = new(ReferenceEqualityComparer.Instance);
    private readonly LinkedList<Entry> _recent = new();
    internal int Count => _entries.Count;
    internal long Bytes { get; private set; }
    private sealed record Entry(ImageHandle Handle, Image Image, long Bytes);

    // Drawing copies the native image reference into the scene. An oversized image is
    // owned only by this lease until drawing finishes, rather than entering the cache.
    internal readonly struct Lease(Image image, bool owned) : IDisposable
    {
        internal Image Image => image;
        public void Dispose() { if (owned) image.Dispose(); }
    }

    internal Lease Acquire(ImageHandle handle)
    {
        if (_entries.TryGetValue(handle, out var cached))
        {
            _recent.Remove(cached);
            _recent.AddFirst(cached);
            return new Lease(cached.Value.Image, false);
        }

        // Include oversized source buffers as well as the native decoded pixel storage.
        var bytes = Math.Max(handle.Pixels.Length, (long)handle.Width * handle.Height * 4);
        var cacheable = maxEntries > 0 && bytes <= maxBytes;
        if (cacheable)
        {
            while (_recent.Last is { } oldest && (Count >= maxEntries || Bytes + bytes > maxBytes))
            {
                _recent.RemoveLast();
                _entries.Remove(oldest.Value.Handle);
                Bytes -= oldest.Value.Bytes;
                oldest.Value.Image.Dispose();
            }
        }
        var image = Image.FromPixels(handle.Pixels.Span, handle.Width, handle.Height,
            RenderFormat.Rgba8, ImageAlphaMode.Straight, handle.Stride);
        if (!cacheable) return new Lease(image, true);
        _entries.Add(handle, _recent.AddFirst(new Entry(handle, image, bytes)));
        Bytes += bytes;
        return new Lease(image, false);
    }

    public void Dispose()
    {
        foreach (var entry in _recent) entry.Image.Dispose();
        _recent.Clear();
        _entries.Clear();
        Bytes = 0;
    }
}
