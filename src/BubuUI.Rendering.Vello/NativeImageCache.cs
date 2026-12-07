using BubuUI.Rendering;
using Vello;

namespace BubuUI.Rendering.Vello;

/// <summary>Bounds native image copies and the managed pixel buffers retained by their keys.</summary>
internal sealed class NativeImageCache(int maxEntries = 128, long maxBytes = 64 * 1024 * 1024) : IDisposable
{
    private readonly Dictionary<ImageHandle, LinkedListNode<Entry>> _entries = new(ReferenceEqualityComparer.Instance);
    private readonly LinkedList<Entry> _recent = new();
    internal int Count => _entries.Count;
    internal long Bytes { get; private set; }
    private sealed record Entry(ImageHandle Handle, ImageBrush Image, long Bytes);

    internal readonly struct Lease(ImageBrush image, bool owned) : IDisposable
    {
        internal ImageBrush Image => image;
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

        // Straight RGBA -> premultiplied pixmap expected by vello_cpu.
        var pixmap = new Pixmap(handle.Width, handle.Height);
        var premul = new byte[handle.Width * handle.Height * 4];
        var src = handle.Pixels.Span;
        for (var i = 0; i < premul.Length; i += 4)
        {
            var a = src[i + 3];
            premul[i] = (byte)(src[i] * a / 255);
            premul[i + 1] = (byte)(src[i + 1] * a / 255);
            premul[i + 2] = (byte)(src[i + 2] * a / 255);
            premul[i + 3] = a;
        }
        pixmap.WriteData(premul);
        var image = ImageBrush.FromPixmap(pixmap);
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
