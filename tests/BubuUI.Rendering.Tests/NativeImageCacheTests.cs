using BubuUI;
using BubuUI.Rendering;
using BubuUI.Rendering.Vello;
using Xunit;

namespace BubuUI.Rendering.Tests;

public class NativeImageCacheTests
{
    [Fact]
    public void Cache_EvictsLeastRecentAndHonorsByteBudget()
    {
        using var cache = new NativeImageCache(2, 8);
        var a = ImageHandle.Solid(1, 1, new Color(255, 0, 0));
        var b = ImageHandle.Solid(1, 1, new Color(0, 255, 0));
        var c = ImageHandle.Solid(1, 1, new Color(0, 0, 255));
        using var first = cache.Acquire(a);
        using var second = cache.Acquire(b);
        using var hit = cache.Acquire(a);
        Assert.Same(first.Image, hit.Image);
        using var third = cache.Acquire(c);
        Assert.Equal(2, cache.Count);
        Assert.Equal(8, cache.Bytes);
        using var retained = cache.Acquire(a);
        Assert.Same(first.Image, retained.Image);
        using var reloaded = cache.Acquire(b);
        Assert.NotSame(second.Image, reloaded.Image);
        using var large = cache.Acquire(ImageHandle.Solid(3, 1, new Color(255, 255, 255)));
        Assert.Equal(2, cache.Count);
        Assert.Equal(8, cache.Bytes);
        cache.Dispose();
        Assert.Equal(0, cache.Bytes);
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void ByteLimit_EvictsBeforeEntryLimit()
    {
        using var cache = new NativeImageCache(128, 8);
        for (var i = 0; i < 100; i++)
        {
            using var lease = cache.Acquire(ImageHandle.Solid(2, 1, new Color(255, 0, 0)));
            Assert.Equal(1, cache.Count);
            Assert.Equal(8, cache.Bytes);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImagesAlreadyDrawn_SurviveCacheEviction(bool sparse)
    {
        using IRenderBackend backend = sparse ? new VelloSparseBackend() : new VelloCpuBackend(new VelloBackendOptions { UseCpu = true });
        var list = new DisplayList(new Size(260, 2));
        for (var i = 0; i < 130; i++)
            list.Add(new DrawImage(ImageHandle.Solid(1, 1, new Color((byte)i, 80, 160)), new Rect(i * 2, 0, 2, 2)));
        var target = new RenderTarget(260, 2);
        backend.Render(list, target);
        for (var i = 0; i < 130; i++)
            Render.AssertColor(new Color((byte)i, 80, 160), target.GetPixel(i * 2, 0));
    }
}
